using DeveloperControlCenter.Application.Inventory;
using DeveloperControlCenter.Domain;
using DeveloperControlCenter.Infrastructure.Inventory;
using DeveloperControlCenter.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DeveloperControlCenter.Api;

public static class InventoryEndpoints
{
    public static IEndpointRouteBuilder MapInventoryEndpoints(this IEndpointRouteBuilder routes)
    {
        var projects = routes.MapGroup("/api/projects").WithTags("Projects");
        projects.MapGet("/", async (string? search, ControlCenterDbContext database, CancellationToken token) =>
        {
            var query = database.Projects.AsNoTracking().AsQueryable();
            if (!string.IsNullOrWhiteSpace(search)) query = query.Where(project => project.Name.Contains(search));
            var result = await query.OrderBy(project => project.Name)
                .Select(project => new ProjectResponse(project.Id, project.Name, project.Description, project.CreatedAtUtc, project.Repositories.Count))
                .ToListAsync(token);
            return Results.Ok(result);
        });
        projects.MapPost("/", async (CreateProjectRequest request, ControlCenterDbContext database, CancellationToken token) =>
        {
            var name = request.Name.Trim();
            if (name.Length is 0 or > 160) return Results.ValidationProblem(new Dictionary<string, string[]> { ["name"] = ["El nombre debe contener entre 1 y 160 caracteres."] });
            if (request.Description?.Length > 2000) return Results.ValidationProblem(new Dictionary<string, string[]> { ["description"] = ["La descripción no puede exceder 2000 caracteres."] });
            var project = new Project { Name = name, Description = request.Description?.Trim() };
            database.Projects.Add(project);
            await database.SaveChangesAsync(token);
            return Results.Created($"/api/projects/{project.Id}", new ProjectResponse(project.Id, project.Name, project.Description, project.CreatedAtUtc, 0));
        });
        projects.MapPut("/{id:guid}", async (Guid id, UpdateProjectRequest request, ControlCenterDbContext database, CancellationToken token) =>
        {
            var project = await database.Projects.FindAsync([id], token);
            if (project is null) return Results.NotFound();
            var name = request.Name.Trim();
            if (name.Length is 0 or > 160) return Results.ValidationProblem(new Dictionary<string, string[]> { ["name"] = ["El nombre debe contener entre 1 y 160 caracteres."] });
            if (request.Description?.Length > 2000) return Results.ValidationProblem(new Dictionary<string, string[]> { ["description"] = ["La descripción no puede exceder 2000 caracteres."] });
            project.Name = name;
            project.Description = request.Description?.Trim();
            project.UpdatedAtUtc = DateTimeOffset.UtcNow;
            await database.SaveChangesAsync(token);
            return Results.NoContent();
        });
        projects.MapDelete("/{id:guid}", async (Guid id, ControlCenterDbContext database, CancellationToken token) =>
        {
            var project = await database.Projects.FindAsync([id], token);
            if (project is null) return Results.NotFound();
            database.Projects.Remove(project);
            await database.SaveChangesAsync(token);
            return Results.NoContent();
        });

        var roots = routes.MapGroup("/api/scan-roots").WithTags("Scan roots");
        roots.MapGet("/", async (ControlCenterDbContext database, CancellationToken token) =>
            Results.Ok(await database.ScanRoots.AsNoTracking().OrderBy(root => root.Name).Select(root => new ScanRootResponse(root.Id, root.Name, root.Path, root.MaxDepth, root.MaxDirectories, root.FollowLinks, root.IsAccessible, root.LastScannedAtUtc, root.LastError)).ToListAsync(token)));
        roots.MapPost("/", async (CreateScanRootRequest request, ControlCenterDbContext database, CancellationToken token) =>
        {
            if (string.IsNullOrWhiteSpace(request.Path) || !Path.IsPathFullyQualified(request.Path)) return Results.ValidationProblem(new Dictionary<string, string[]> { ["path"] = ["La ruta debe ser absoluta y completa."] });
            if (IsNetworkPath(request.Path)) return Results.ValidationProblem(new Dictionary<string, string[]> { ["path"] = ["Las rutas de red quedan fuera del inventario local."] });
            if (!ScanLimits.IsValidDepth(request.MaxDepth)) return Results.ValidationProblem(new Dictionary<string, string[]> { ["maxDepth"] = [$"La profundidad debe estar entre {ScanLimits.MinDepth} y {ScanLimits.MaxDepth}."] });
            if (!ScanLimits.IsValidDirectoryLimit(request.MaxDirectories)) return Results.ValidationProblem(new Dictionary<string, string[]> { ["maxDirectories"] = [$"El límite debe estar entre {ScanLimits.MinDirectories} y {ScanLimits.MaxDirectories} carpetas."] });
            string path;
            try
            {
                path = Normalize(request.Path);
            }
            catch (Exception exception) when (exception is ArgumentException or NotSupportedException or PathTooLongException)
            {
                return Results.ValidationProblem(new Dictionary<string, string[]> { ["path"] = ["La ruta no es válida."] });
            }
            if (path.Length > 2048) return Results.ValidationProblem(new Dictionary<string, string[]> { ["path"] = ["La ruta excede 2048 caracteres."] });
            if (await database.ScanRoots.AnyAsync(root => root.Path == path, token)) return Results.Conflict(new { message = "La carpeta ya está configurada." });
            var root = new ScanRoot { Path = path, Name = Path.GetFileName(path) is { Length: > 0 } name ? name : path, MaxDepth = request.MaxDepth, MaxDirectories = request.MaxDirectories, FollowLinks = request.FollowLinks };
            database.ScanRoots.Add(root);
            await database.SaveChangesAsync(token);
            return Results.Created($"/api/scan-roots/{root.Id}", new ScanRootResponse(root.Id, root.Name, root.Path, root.MaxDepth, root.MaxDirectories, root.FollowLinks, root.IsAccessible, root.LastScannedAtUtc, root.LastError));
        });
        roots.MapPut("/{id:guid}", async (Guid id, UpdateScanRootRequest request, ControlCenterDbContext database, RepositoryScanCoordinator scans, CancellationToken token) =>
        {
            if (!ScanLimits.IsValidDepth(request.MaxDepth)) return Results.ValidationProblem(new Dictionary<string, string[]> { ["maxDepth"] = [$"La profundidad debe estar entre {ScanLimits.MinDepth} y {ScanLimits.MaxDepth}."] });
            if (!ScanLimits.IsValidDirectoryLimit(request.MaxDirectories)) return Results.ValidationProblem(new Dictionary<string, string[]> { ["maxDirectories"] = [$"El límite debe estar entre {ScanLimits.MinDirectories} y {ScanLimits.MaxDirectories} carpetas."] });
            var root = await database.ScanRoots.FindAsync([id], token);
            if (root is null) return Results.NotFound();
            if (scans.IsActiveForRoot(id)) return Results.Conflict(new { message = "No se puede cambiar la configuración mientras se escanea esta raíz." });
            root.MaxDepth = request.MaxDepth;
            root.MaxDirectories = request.MaxDirectories;
            root.FollowLinks = request.FollowLinks;
            await database.SaveChangesAsync(token);
            return Results.NoContent();
        });
        roots.MapDelete("/{id:guid}", async (Guid id, ControlCenterDbContext database, RepositoryScanCoordinator scans, CancellationToken token) =>
        {
            var root = await database.ScanRoots.FindAsync([id], token);
            if (root is null) return Results.NotFound();
            if (scans.IsActiveForRoot(id)) return Results.Conflict(new { message = "Cancela o espera a que termine el escaneo antes de borrar esta raíz." });
            database.ScanRoots.Remove(root);
            await database.SaveChangesAsync(token);
            return Results.NoContent();
        });
        roots.MapPost("/{id:guid}/scans", async (Guid id, ControlCenterDbContext database, RepositoryScanCoordinator scans, CancellationToken token) =>
        {
            if (!await database.ScanRoots.AnyAsync(root => root.Id == id, token)) return Results.NotFound();
            var scan = scans.Start(id);
            return Results.Accepted($"/api/scans/{scan.Id}", scan);
        });

        var repositories = routes.MapGroup("/api/repositories").WithTags("Repositories");
        repositories.MapGet("/", async (string? search, Guid? projectId, string? technology, string? status, ControlCenterDbContext database, CancellationToken token) =>
        {
            var query = database.Repositories.AsNoTracking().Include(repository => repository.Project).Include(repository => repository.Technologies).Include(repository => repository.Remotes).AsQueryable();
            if (!string.IsNullOrWhiteSpace(search)) query = query.Where(repository => repository.Path.Contains(search) || (repository.RemoteUrl != null && repository.RemoteUrl.Contains(search)) || repository.Remotes.Any(remote => remote.Url.Contains(search)) || (repository.Project != null && repository.Project.Name.Contains(search)));
            if (projectId.HasValue) query = query.Where(repository => repository.ProjectId == projectId);
            if (!string.IsNullOrWhiteSpace(technology)) query = query.Where(repository => repository.Technologies.Any(item => item.Name == technology));
            if (Enum.TryParse<RepositoryStatus>(status, true, out var parsedStatus)) query = query.Where(repository => repository.Status == parsedStatus);
            var results = await query.OrderBy(repository => repository.Path).Select(repository => ToResponse(repository)).ToListAsync(token);
            return Results.Ok(results);
        });
        repositories.MapPut("/{id:guid}/project", async (Guid id, AssignRepositoryRequest request, ControlCenterDbContext database, CancellationToken token) =>
        {
            var repository = await database.Repositories.FindAsync([id], token);
            if (repository is null) return Results.NotFound();
            if (request.ProjectId is Guid projectId && !await database.Projects.AnyAsync(project => project.Id == projectId, token)) return Results.ValidationProblem(new Dictionary<string, string[]> { ["projectId"] = ["El proyecto no existe."] });
            repository.ProjectId = request.ProjectId;
            await database.SaveChangesAsync(token);
            return Results.NoContent();
        });
        repositories.MapPost("/{id:guid}/open", async (Guid id, string? target, ControlCenterDbContext database, IRepositoryFolderOpener opener, CancellationToken token) =>
        {
            if (!TryParseOpenTarget(target, out var openTarget))
                return Results.BadRequest(new { message = "Destino no soportado. Usa explorer, vscode o terminal." });

            var repository = await database.Repositories.AsNoTracking().SingleOrDefaultAsync(item => item.Id == id, token);
            if (repository is null) return Results.NotFound();
            if (!repository.IsAccessible || !Directory.Exists(repository.Path)) return Results.Conflict(new { message = "La carpeta del repositorio no está disponible." });
            var rootsForRepository = await database.ScanRoots.AsNoTracking().ToListAsync(token);
            if (!rootsForRepository.Any(root => root.IsAccessible && Directory.Exists(root.Path) && IsAuthorizedPath(root.Path, repository.Path)))
                return Results.Json(new { message = "La carpeta del repositorio no pertenece a ninguna carpeta de escaneo autorizada. Agrégala en Carpetas de escaneo para poder abrirla." }, statusCode: StatusCodes.Status403Forbidden);
            try
            {
                await opener.OpenAsync(repository.Path, openTarget, token);
            }
            catch (InvalidOperationException ex)
            {
                return Results.Conflict(new { message = ex.Message });
            }
            return Results.NoContent();
        });

        var scans = routes.MapGroup("/api/scans").WithTags("Scans");
        scans.MapGet("/{id:guid}", (Guid id, RepositoryScanCoordinator coordinator) => coordinator.Get(id) is { } scan ? Results.Ok(scan) : Results.NotFound());
        scans.MapDelete("/{id:guid}", (Guid id, RepositoryScanCoordinator coordinator) => coordinator.Cancel(id) ? Results.Accepted(value: new { status = "cancel-requested" }) : Results.Conflict(new { message = "El escaneo no existe o ya terminó." }));
        return routes;
    }

    private static bool TryParseOpenTarget(string? rawTarget, out RepositoryOpenTarget target)
    {
        if (string.IsNullOrWhiteSpace(rawTarget) || rawTarget.Equals("explorer", StringComparison.OrdinalIgnoreCase))
        {
            target = RepositoryOpenTarget.Explorer;
            return true;
        }
        if (rawTarget.Equals("vscode", StringComparison.OrdinalIgnoreCase))
        {
            target = RepositoryOpenTarget.VsCode;
            return true;
        }
        if (rawTarget.Equals("terminal", StringComparison.OrdinalIgnoreCase))
        {
            target = RepositoryOpenTarget.Terminal;
            return true;
        }
        target = default;
        return false;
    }

    private static RepositoryResponse ToResponse(Repository repository) => new(
        repository.Id, repository.ProjectId, repository.Project?.Name, repository.Path, repository.RemoteUrl,
        repository.CurrentBranch, repository.LastCommitSha, repository.LastCommitMessage, repository.LastCommitAtUtc,
        repository.Status.ToString(), repository.Kind.ToString(), repository.IsAccessible, repository.LastScannedAtUtc,
        repository.Technologies.Select(item => item.Name).OrderBy(item => item).ToArray(),
        repository.Remotes.Select(remote => new RepositoryRemoteResponse(remote.Name, remote.Url, remote.IsFetch, remote.IsPush)).ToArray());

    private static string Normalize(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
    private static bool IsNetworkPath(string path) => path.StartsWith("\\\\", StringComparison.Ordinal) || path.StartsWith("//", StringComparison.Ordinal);
    private static bool IsWithin(string root, string candidate)
    {
        var normalizedRoot = Normalize(root);
        var normalizedCandidate = Normalize(candidate);
        var prefix = normalizedRoot.EndsWith(Path.DirectorySeparatorChar) ? normalizedRoot : normalizedRoot + Path.DirectorySeparatorChar;
        return string.Equals(normalizedRoot, normalizedCandidate, StringComparison.OrdinalIgnoreCase) || normalizedCandidate.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsAuthorizedPath(string root, string candidate)
    {
        if (!IsWithin(root, candidate)) return false;
        try
        {
            var rootPath = Normalize(root);
            var relativePath = Path.GetRelativePath(rootPath, Normalize(candidate));
            if ((File.GetAttributes(rootPath) & FileAttributes.ReparsePoint) != 0) return false;
            if (relativePath == ".") return true;
            var currentPath = rootPath;
            foreach (var segment in relativePath.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries))
            {
                currentPath = Path.Combine(currentPath, segment);
                if ((File.GetAttributes(currentPath) & FileAttributes.ReparsePoint) != 0) return false;
            }
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return false;
        }
    }
}

public sealed record CreateProjectRequest(string Name, string? Description);
public sealed record UpdateProjectRequest(string Name, string? Description);
public sealed record ProjectResponse(Guid Id, string Name, string? Description, DateTimeOffset CreatedAtUtc, int RepositoryCount);
public sealed record CreateScanRootRequest(string Path, int MaxDepth = 6, int MaxDirectories = 5000, bool FollowLinks = false);
public sealed record UpdateScanRootRequest(int MaxDepth, int MaxDirectories = 5000, bool FollowLinks = false);
public sealed record ScanRootResponse(Guid Id, string Name, string Path, int MaxDepth, int MaxDirectories, bool FollowLinks, bool IsAccessible, DateTimeOffset? LastScannedAtUtc, string? LastError);
public sealed record AssignRepositoryRequest(Guid? ProjectId);
public sealed record RepositoryRemoteResponse(string Name, string Url, bool IsFetch, bool IsPush);
public sealed record RepositoryResponse(Guid Id, Guid? ProjectId, string? ProjectName, string Path, string? RemoteUrl, string? CurrentBranch, string? LastCommitSha, string? LastCommitMessage, DateTimeOffset? LastCommitAtUtc, string Status, string Kind, bool IsAccessible, DateTimeOffset? LastScannedAtUtc, IReadOnlyList<string> Technologies, IReadOnlyList<RepositoryRemoteResponse> Remotes);
