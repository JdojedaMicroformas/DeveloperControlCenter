using DeveloperControlCenter.Application.GitHub;
using DeveloperControlCenter.Domain;
using Microsoft.AspNetCore.Http;

namespace DeveloperControlCenter.Api;

public static class GitHubEndpoints
{
    public static IEndpointRouteBuilder MapGitHubEndpoints(this IEndpointRouteBuilder routes)
    {
        var github = routes.MapGroup("/api/github").WithTags("GitHub read-only");
        github.MapPost("/installations/{id:guid}/sync-jobs/{mode}", (Guid id, string mode, GitHubRecoveryRequest? request, GitHubSyncJobQueue queue) =>
        {
            var normalized = mode switch { "full" => "Full", "discover" => "Discovery", "monitored" => "Monitored", "selected" => "Selected", "retry-selected" => "RetrySelected", "retry-stale" => "RetryStale", _ => null };
            if (normalized is null) return Results.BadRequest(new { message = "Modo de sincronización no válido." });
            var ids = request?.GitHubRepositoryIds ?? [];
            if (normalized is "Selected" or "RetrySelected" && (ids.Count is 0 or > 300 || ids.Any(value => value <= 0))) return Results.BadRequest(new { message = "Selecciona entre 1 y 300 repositorios válidos." });
            try
            {
                var job = queue.Enqueue(new GitHubSyncJobRequest(id, normalized, ids));
                return Results.Accepted($"/api/github/sync-jobs/{job.JobId}", job);
            }
            catch (GitHubSyncConflictException ex) { return Results.Conflict(new { message = ex.Message }); }
            catch (GitHubSyncQueueFullException ex) { return Results.Problem(ex.Message, statusCode: StatusCodes.Status503ServiceUnavailable); }
        });
        github.MapPost("/installations/{id:guid}/projects/{projectId:guid}/sync-jobs", (Guid id, Guid projectId, GitHubSyncJobQueue queue) =>
        {
            try
            {
                var job = queue.Enqueue(new GitHubSyncJobRequest(id, "Project", ProjectId: projectId));
                return Results.Accepted($"/api/github/sync-jobs/{job.JobId}", job);
            }
            catch (GitHubSyncConflictException ex) { return Results.Conflict(new { message = ex.Message }); }
            catch (GitHubSyncQueueFullException ex) { return Results.Problem(ex.Message, statusCode: StatusCodes.Status503ServiceUnavailable); }
        });
        github.MapGet("/sync-jobs/{jobId:guid}", async (Guid jobId, GitHubSyncJobQueue queue, IGitHubApplicationService service, CancellationToken ct) =>
        {
            if (!queue.TryGet(jobId, out var job) || job is null) return Results.NotFound();
            var run = await FindJobRunAsync(job, service, ct);
            return Results.Ok(new { job, progress = run });
        });
        github.MapGet("/installations/{id:guid}/sync-jobs/active", async (Guid id, GitHubSyncJobQueue queue, IGitHubApplicationService service, CancellationToken ct) =>
        {
            var job = queue.GetActive(id);
            if (job is null) return Results.NoContent();
            var run = await FindJobRunAsync(job, service, ct);
            return Results.Ok(new { job, progress = run });
        });
        github.MapPost("/sync-jobs/{jobId:guid}/cancel", (Guid jobId, GitHubSyncJobQueue queue) => queue.Cancel(jobId) ? Results.NoContent() : Results.Conflict(new { message = "La ejecución ya terminó o no existe." }));
        github.MapGet("/installations", async (IGitHubApplicationService service, CancellationToken ct) => Results.Ok(await service.GetInstallationsAsync(ct)));
        github.MapPost("/installations", async (GitHubInstallationInput input, IGitHubApplicationService service, CancellationToken ct) =>
        {
            try { return Results.Created("/api/github/installations", await service.SaveInstallationAsync(input, ct)); }
            catch (ArgumentException ex) { return Results.BadRequest(new { message = ex.Message }); }
            catch (PlatformNotSupportedException ex) { return Results.Problem(ex.Message, statusCode: 501); }
        });
        github.MapDelete("/installations/{id:guid}", async (Guid id, IGitHubApplicationService service, CancellationToken ct) =>
        {
            try { await service.DeleteInstallationAsync(id, ct); return Results.NoContent(); }
            catch (KeyNotFoundException) { return Results.NotFound(); }
            catch (PlatformNotSupportedException ex) { return Results.Problem(ex.Message, statusCode: 501); }
        });
        github.MapPost("/installations/{id:guid}/test", async (Guid id, IGitHubApplicationService service, CancellationToken ct) =>
        {
            try { return Results.Ok(await service.TestInstallationAsync(id, ct)); }
            catch (KeyNotFoundException) { return Results.NotFound(); }
            catch (GitHubRemoteException ex) { return Error(ex); }
            catch (PlatformNotSupportedException ex) { return Results.Problem(ex.Message, statusCode: 501); }
        });
        github.MapPost("/installations/{id:guid}/sync", async (Guid id, IGitHubApplicationService service, CancellationToken ct) =>
        {
            try { return Results.Ok(await service.SynchronizeAsync(id, ct)); }
            catch (KeyNotFoundException) { return Results.NotFound(); }
            catch (GitHubSyncConflictException ex) { return Results.Conflict(new { message = ex.Message }); }
            catch (GitHubRateLimitActiveException ex) { return Results.Problem(ex.Message, statusCode: 429, extensions: new Dictionary<string, object?> { ["resetAtUtc"] = ex.ResetAtUtc }); }
            catch (GitHubRemoteException ex) { return Error(ex); }
        });
        github.MapPost("/installations/{id:guid}/discover", async (Guid id, IGitHubApplicationService service, CancellationToken ct) =>
        {
            try { return Results.Ok(await service.DiscoverRepositoriesAsync(id, ct)); }
            catch (KeyNotFoundException) { return Results.NotFound(); }
            catch (GitHubSyncConflictException ex) { return Results.Conflict(new { message = ex.Message }); }
            catch (GitHubRemoteException ex) { return Error(ex); }
        });
        github.MapGet("/installations/{id:guid}/repository-catalog", async (Guid id, string? search, bool? isPrivate, bool? isMonitored, Guid? projectId, bool? isStale, bool? isArchived, bool? isAvailable, int? page, int? pageSize, IGitHubApplicationService service, CancellationToken ct) =>
        {
            var catalog = await service.GetRepositoryCatalogAsync(new GitHubRepositoryCatalogFilter(id, search, isPrivate, isMonitored, projectId, isStale, isArchived, isAvailable, page ?? 1, pageSize ?? 50), ct);
            return catalog is null ? Results.NotFound() : Results.Ok(catalog);
        });
        github.MapPut("/installations/{id:guid}/repositories/monitoring", async (Guid id, GitHubRepositoryMonitoringRequest request, IGitHubApplicationService service, CancellationToken ct) =>
        {
            try { await service.SetRepositoryMonitoringAsync(id, request.GitHubRepositoryIds, request.IsMonitored, ct); return Results.NoContent(); }
            catch (ArgumentException ex) { return Results.BadRequest(new { message = ex.Message }); }
            catch (KeyNotFoundException) { return Results.NotFound(); }
        });
        github.MapPut("/installations/{id:guid}/repositories/{githubRepositoryId:long}/monitoring", async (Guid id, long githubRepositoryId, GitHubRepositoryMonitoringInput request, IGitHubApplicationService service, CancellationToken ct) =>
        {
            try { await service.SetRepositoryMonitoringAsync(id, [githubRepositoryId], request.IsMonitored, ct); return Results.NoContent(); }
            catch (ArgumentException ex) { return Results.BadRequest(new { message = ex.Message }); }
            catch (KeyNotFoundException) { return Results.NotFound(); }
        });
        github.MapPost("/installations/{id:guid}/sync-monitored", async (Guid id, IGitHubApplicationService service, CancellationToken ct) =>
        {
            try { return Results.Ok(await service.SynchronizeMonitoredAsync(id, ct)); }
            catch (KeyNotFoundException) { return Results.NotFound(); }
            catch (ArgumentException ex) { return Results.BadRequest(new { message = ex.Message }); }
            catch (GitHubSyncConflictException ex) { return Results.Conflict(new { message = ex.Message }); }
            catch (GitHubRateLimitActiveException ex) { return Results.Problem(ex.Message, statusCode: 429, extensions: new Dictionary<string, object?> { ["resetAtUtc"] = ex.ResetAtUtc }); }
            catch (GitHubRemoteException ex) { return Error(ex); }
        });
        github.MapPost("/installations/{id:guid}/sync-selected", async (Guid id, GitHubRecoveryRequest request, IGitHubApplicationService service, CancellationToken ct) =>
        {
            try { return Results.Ok(await service.SynchronizeSelectedAsync(id, request.GitHubRepositoryIds, ct)); }
            catch (KeyNotFoundException) { return Results.NotFound(); }
            catch (ArgumentException ex) { return Results.BadRequest(new { message = ex.Message }); }
            catch (GitHubSyncConflictException ex) { return Results.Conflict(new { message = ex.Message }); }
            catch (GitHubRateLimitActiveException ex) { return Results.Problem(ex.Message, statusCode: 429, extensions: new Dictionary<string, object?> { ["resetAtUtc"] = ex.ResetAtUtc }); }
            catch (GitHubRemoteException ex) { return Error(ex); }
        });
        github.MapPost("/installations/{id:guid}/projects/{projectId:guid}/sync", async (Guid id, Guid projectId, IGitHubApplicationService service, CancellationToken ct) =>
        {
            try { return Results.Ok(await service.SynchronizeProjectAsync(id, projectId, ct)); }
            catch (KeyNotFoundException) { return Results.NotFound(); }
            catch (ArgumentException ex) { return Results.BadRequest(new { message = ex.Message }); }
            catch (GitHubSyncConflictException ex) { return Results.Conflict(new { message = ex.Message }); }
            catch (GitHubRateLimitActiveException ex) { return Results.Problem(ex.Message, statusCode: 429, extensions: new Dictionary<string, object?> { ["resetAtUtc"] = ex.ResetAtUtc }); }
            catch (GitHubRemoteException ex) { return Error(ex); }
        });
        github.MapGet("/projects/{projectId:guid}/repositories/{githubRepositoryId:long}/local-repositories", async (Guid projectId, long githubRepositoryId, IGitHubApplicationService service, CancellationToken ct) =>
        {
            try { return Results.Ok(await service.GetProjectRepositoriesAsync(projectId, githubRepositoryId, ct)); }
            catch (KeyNotFoundException) { return Results.NotFound(); }
        });
        github.MapPut("/installations/{id:guid}/repositories/{githubRepositoryId:long}/local-links/{localRepositoryId:guid}", async (Guid id, long githubRepositoryId, Guid localRepositoryId, bool remove, IGitHubApplicationService service, CancellationToken ct) =>
        {
            try { await service.LinkRepositoryForInstallationAsync(id, localRepositoryId, githubRepositoryId, remove, ct); return Results.NoContent(); }
            catch (KeyNotFoundException ex) { return Results.NotFound(new { message = ex.Message }); }
        });
        github.MapPost("/installations/{id:guid}/repositories/{githubRepositoryId:long}/retry", async (Guid id, long githubRepositoryId, IGitHubApplicationService service, CancellationToken ct) =>
        {
            try { return Results.Ok(await service.RetryRepositoryAsync(id, githubRepositoryId, ct)); }
            catch (KeyNotFoundException) { return Results.NotFound(); }
            catch (ArgumentException ex) { return Results.BadRequest(new { message = ex.Message }); }
            catch (GitHubSyncConflictException ex) { return Results.Conflict(new { message = ex.Message }); }
            catch (GitHubRateLimitActiveException ex) { return Results.Problem(ex.Message, statusCode: 429, extensions: new Dictionary<string, object?> { ["resetAtUtc"] = ex.ResetAtUtc }); }
            catch (GitHubRemoteException ex) { return Error(ex); }
        });
        github.MapPost("/installations/{id:guid}/repositories/retry", async (Guid id, GitHubRecoveryRequest request, IGitHubApplicationService service, CancellationToken ct) =>
        {
            try { return Results.Ok(await service.RetryRepositoriesAsync(id, request.GitHubRepositoryIds, ct)); }
            catch (KeyNotFoundException) { return Results.NotFound(); }
            catch (ArgumentException ex) { return Results.BadRequest(new { message = ex.Message }); }
            catch (GitHubSyncConflictException ex) { return Results.Conflict(new { message = ex.Message }); }
            catch (GitHubRateLimitActiveException ex) { return Results.Problem(ex.Message, statusCode: 429, extensions: new Dictionary<string, object?> { ["resetAtUtc"] = ex.ResetAtUtc }); }
            catch (GitHubRemoteException ex) { return Error(ex); }
        });
        github.MapPost("/installations/{id:guid}/retry-stale", async (Guid id, IGitHubApplicationService service, CancellationToken ct) =>
        {
            try { return Results.Ok(await service.RetryStaleRepositoriesAsync(id, ct)); }
            catch (KeyNotFoundException) { return Results.NotFound(); }
            catch (ArgumentException ex) { return Results.BadRequest(new { message = ex.Message }); }
            catch (GitHubSyncConflictException ex) { return Results.Conflict(new { message = ex.Message }); }
            catch (GitHubRateLimitActiveException ex) { return Results.Problem(ex.Message, statusCode: 429, extensions: new Dictionary<string, object?> { ["resetAtUtc"] = ex.ResetAtUtc }); }
            catch (GitHubRemoteException ex) { return Error(ex); }
        });
        github.MapGet("/installations/{id:guid}/sync-status", async (Guid id, IGitHubApplicationService service, CancellationToken ct) =>
        {
            var status = await service.GetSyncStatusAsync(id, ct);
            return status is null ? Results.NotFound() : Results.Ok(status);
        });
        github.MapGet("/installations/{id:guid}/sync-runs", async (Guid id, int? page, int? pageSize, IGitHubApplicationService service, CancellationToken ct) =>
            Results.Ok(await service.GetSyncRunsAsync(id, page ?? 1, pageSize ?? 20, ct)));
        github.MapGet("/installations/{id:guid}/sync-diagnostics/summary", async (Guid id, IGitHubApplicationService service, CancellationToken ct) =>
        {
            var summary = await service.GetSyncDiagnosticsSummaryAsync(id, ct);
            return summary is null ? Results.NotFound() : Results.Ok(summary);
        });
        github.MapGet("/sync-runs/{runId:guid}", async (Guid runId, IGitHubApplicationService service, CancellationToken ct) =>
        {
            var run = await service.GetSyncRunAsync(runId, ct);
            return run is null ? Results.NotFound() : Results.Ok(run);
        });
        github.MapGet("/sync-runs/{runId:guid}/operations", async (Guid runId, int? page, int? pageSize, string? category, IGitHubApplicationService service, CancellationToken ct) =>
        {
            var operations = await service.GetSyncRunOperationsAsync(runId, page ?? 1, pageSize ?? 50, category, ct);
            return operations is null ? Results.NotFound() : Results.Ok(operations);
        });
        github.MapGet("/repositories", async (string? search, Guid? localRepositoryId, GitHubItemKind? kind, Guid? installationId, long? githubRepositoryId, IGitHubApplicationService service, CancellationToken ct, bool includeStale = true) =>
            Results.Ok(await service.GetRepositoriesAsync(new GitHubRepositoryFilter(search, localRepositoryId, kind, includeStale, installationId, githubRepositoryId), ct)));
        github.MapPut("/repositories/{githubId:long}/local-links/{localRepositoryId:guid}", async (long githubId, Guid localRepositoryId, bool remove, IGitHubApplicationService service, CancellationToken ct) =>
        {
            try { await service.LinkRepositoryAsync(localRepositoryId, githubId, remove, ct); return Results.NoContent(); }
            catch (KeyNotFoundException ex) { return Results.NotFound(new { message = ex.Message }); }
        });
        github.MapGet("/repositories/{githubId:long}/jira-associations", async (long githubId, IGitHubApplicationService service, CancellationToken ct) => Results.Ok(await service.GetJiraAssociationsAsync(githubId, ct)));
        github.MapPut("/repositories/{githubId:long}/jira-associations", async (long githubId, GitHubJiraLinkRequest request, IGitHubApplicationService service, CancellationToken ct) =>
        {
            try { await service.SetJiraAssociationAsync(githubId, request, ct); return Results.NoContent(); }
            catch (KeyNotFoundException ex) { return Results.NotFound(new { message = ex.Message }); }
        });
        return routes;
    }

    private static IResult Error(GitHubRemoteException ex) => Results.Problem(ex.PublicMessage, statusCode: ex.State switch
    {
        GitHubConnectionState.InvalidCredentials => StatusCodes.Status401Unauthorized,
        GitHubConnectionState.InsufficientPermissions => StatusCodes.Status403Forbidden,
        GitHubConnectionState.RateLimited => StatusCodes.Status429TooManyRequests,
        GitHubConnectionState.Offline => StatusCodes.Status503ServiceUnavailable,
        _ => StatusCodes.Status502BadGateway
    });

    private static async Task<GitHubSyncRunView?> FindJobRunAsync(GitHubSyncJobView job, IGitHubApplicationService service, CancellationToken ct)
    {
        if (job.RunId is Guid runId) return await service.GetSyncRunAsync(runId, ct);
        if (job.StartedAtUtc is null) return null;
        var latest = await service.GetSyncRunsAsync(job.InstallationId, 1, 3, ct);
        return latest.FirstOrDefault(run => run.StartedAtUtc >= job.RequestedAtUtc.AddSeconds(-2));
    }
}
