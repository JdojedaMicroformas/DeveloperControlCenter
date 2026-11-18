using DeveloperControlCenter.Application.WorkMemory;
using DeveloperControlCenter.Domain;
using DeveloperControlCenter.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using System.Text;

namespace DeveloperControlCenter.Api;

public static class WorkSessionEndpoints
{
    public static IEndpointRouteBuilder MapWorkSessionEndpoints(this IEndpointRouteBuilder routes)
    {
        var api = routes.MapGroup("/api/work-sessions").WithTags("Codex work memory");
        api.MapGet("/", async (Guid? projectId, Guid? repositoryId, DateTimeOffset? fromUtc, DateTimeOffset? toUtc, string? status, string? search, ControlCenterDbContext db, CancellationToken ct) =>
        {
            var q = db.WorkSessions.AsNoTracking().AsQueryable();
            if (projectId is not null) q = q.Where(s => s.ProjectId == projectId);
            if (repositoryId is not null) q = q.Where(s => s.Repositories.Any(r => r.RepositoryId == repositoryId));
            if (fromUtc is not null) q = q.Where(s => s.StartedAtUtc >= fromUtc);
            if (toUtc is not null) q = q.Where(s => s.StartedAtUtc <= toUtc);
            if (Enum.TryParse<WorkSessionStatus>(status, true, out var parsed)) q = q.Where(s => s.Status == parsed);
            if (!string.IsNullOrWhiteSpace(search)) q = q.Where(s => s.Title.Contains(search) || s.ProjectNameSnapshot.Contains(search) || s.Checkpoints.Any(c => c.Revisions.Any(r => r.Title.Contains(search) || r.Summary.Contains(search) || r.ContentMarkdown.Contains(search))));
            var items = await q.Select(s => new { s.Id, s.ProjectId, s.ProjectNameSnapshot, s.Title, Status = s.Status.ToString(), s.StartedAtUtc, s.UpdatedAtUtc, s.EndedAtUtc, RepositoryCount = s.Repositories.Count, CheckpointCount = s.Checkpoints.Count }).ToListAsync(ct);
            items = items.OrderByDescending(s => s.UpdatedAtUtc).ToList();
            return Results.Ok(items);
        });
        api.MapPost("/", async (CreateSessionRequest request, ControlCenterDbContext db, CancellationToken ct) =>
        {
            if (request.Title is null || request.Title.Trim().Length is < 1 or > 160 || CheckpointContract.IsSecretLike(request.Title) || request.IdempotencyKey is null || request.IdempotencyKey.Length is < 1 or > 100 || request.RepositoryIds is null || request.RepositoryIds.Count > 50 || request.RepositoryIds.Distinct().Count() != request.RepositoryIds.Count) return Results.BadRequest(new { message = "Invalid session title, repositories, or idempotency key; titles must not contain secrets." });
            var existing = await db.WorkSessions.AsNoTracking().SingleOrDefaultAsync(s => s.CreationKey == request.IdempotencyKey, ct);
            var creationHash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(System.Text.Json.JsonSerializer.Serialize(new { request.ProjectId, title = request.Title.Trim(), repositoryIds = request.RepositoryIds.OrderBy(x => x).ToArray() })));
            var payloadHash = Convert.ToHexString(creationHash);
            if (existing is not null) return existing.CreationPayloadHash == payloadHash ? Results.Ok(new { existing.Id, existing.Title, Status = existing.Status.ToString() }) : Results.Conflict(new { message = "Idempotency key was already used with different content." });
            var project = await db.Projects.AsNoTracking().SingleOrDefaultAsync(p => p.Id == request.ProjectId, ct);
            if (project is null) return Results.BadRequest(new { message = "Project does not exist." });
            var repos = await db.Repositories.Where(r => request.RepositoryIds.Contains(r.Id) && r.ProjectId == request.ProjectId).Select(r => r.Id).ToListAsync(ct);
            if (repos.Count != request.RepositoryIds.Count) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var session = new WorkSession { ProjectId = project.Id, ProjectNameSnapshot = CheckpointContract.SanitizeSingleLine(project.Name), Title = CheckpointContract.SanitizeSingleLine(request.Title.Trim()), CreationKey = request.IdempotencyKey, CreationPayloadHash = payloadHash };
            foreach (var repositoryId in repos) session.Repositories.Add(new WorkSessionRepository { RepositoryId = repositoryId });
            db.WorkSessions.Add(session); await db.SaveChangesAsync(ct);
            return Results.Created($"/api/work-sessions/{session.Id}", new { session.Id, session.Title, Status = session.Status.ToString() });
        });
        api.MapGet("/{id:guid}", async (Guid id, ControlCenterDbContext db, CancellationToken ct) =>
        {
            var session = await db.WorkSessions.AsNoTracking().Include(s => s.Repositories).ThenInclude(r => r.Repository).Include(s => s.Checkpoints).ThenInclude(c => c.Revisions).ThenInclude(r => r.Decisions).Include(s => s.Checkpoints).ThenInclude(c => c.Revisions).ThenInclude(r => r.PendingItems).Include(s => s.Checkpoints).ThenInclude(c => c.Revisions).ThenInclude(r => r.Evidence).SingleOrDefaultAsync(s => s.Id == id, ct);
            return session is null ? Results.NotFound() : Results.Ok(ToResponse(session));
        });
        api.MapPost("/{id:guid}/close", (Guid id, ControlCenterDbContext db, CancellationToken ct) => Transition(id, WorkSessionStatus.Closed, db, ct));
        api.MapPost("/{id:guid}/abandon", (Guid id, ControlCenterDbContext db, CancellationToken ct) => Transition(id, WorkSessionStatus.Abandoned, db, ct));
        api.MapPost("/{id:guid}/resume", async (Guid id, ControlCenterDbContext db, CancellationToken ct) =>
        {
            var s = await db.WorkSessions.FindAsync([id], ct); if (s is null) return Results.NotFound();
            if (s.Status == WorkSessionStatus.Open) return Results.NoContent();
            s.Status = WorkSessionStatus.Open; s.EndedAtUtc = null; s.UpdatedAtUtc = DateTimeOffset.UtcNow; await db.SaveChangesAsync(ct); return Results.NoContent();
        });
        api.MapPost("/{id:guid}/checkpoints", async (Guid id, CheckpointRequest request, ControlCenterDbContext db, CancellationToken ct) => await SaveCheckpoint(id, null, request, db, ct));
        api.MapPost("/{id:guid}/checkpoints/{checkpointId:guid}/revisions", async (Guid id, Guid checkpointId, CheckpointRequest request, ControlCenterDbContext db, CancellationToken ct) => await SaveCheckpoint(id, checkpointId, request, db, ct));
        api.MapGet("/{id:guid}/checkpoints/latest", async (Guid id, ControlCenterDbContext db, CancellationToken ct) =>
        {
            var latest = await db.Checkpoints.Where(c => c.WorkSessionId == id).OrderByDescending(c => c.Sequence).Select(c => new { c.Id, c.Sequence, Revision = c.Revisions.OrderByDescending(r => r.Revision).Select(r => new { r.Revision, r.FormatVersion, r.Title, r.Summary, r.ContentMarkdown, r.CreatedAtUtc, r.Decisions, r.PendingItems, r.Evidence }).FirstOrDefault() }).FirstOrDefaultAsync(ct);
            return latest is null ? Results.NotFound() : Results.Ok(latest);
        });
        api.MapGet("/{id:guid}/context.md", async (Guid id, ControlCenterDbContext db, CancellationToken ct) =>
        {
            var session = await db.WorkSessions.AsNoTracking().Include(s => s.Repositories).ThenInclude(r => r.Repository).Include(s => s.Checkpoints).ThenInclude(c => c.Revisions).ThenInclude(r => r.Decisions).Include(s => s.Checkpoints).ThenInclude(c => c.Revisions).ThenInclude(r => r.PendingItems).Include(s => s.Checkpoints).ThenInclude(c => c.Revisions).ThenInclude(r => r.Evidence).SingleOrDefaultAsync(s => s.Id == id, ct);
            if (session is null) return Results.NotFound();
            var sb = new StringBuilder($"# {session.Title}\n\nProject: {session.ProjectNameSnapshot}\nStatus: {session.Status}\nStarted: {session.StartedAtUtc:O}\n\n## Repositories\n");
            foreach (var repo in session.Repositories) sb.AppendLine($"- {Path.GetFileName(repo.Repository?.Path ?? "repository")}");
            foreach (var cp in session.Checkpoints.OrderBy(x => x.Sequence))
            {
                var rev = cp.Revisions.OrderByDescending(x => x.Revision).FirstOrDefault(); if (rev is null) continue;
                sb.AppendLine($"\n## Checkpoint {cp.Sequence}: {rev.Title} (revision {rev.Revision})\n\n{rev.Summary}\n\n{rev.ContentMarkdown}");
                if (rev.Decisions.Count > 0) { sb.AppendLine("\n### Decisions"); foreach (var d in rev.Decisions) sb.AppendLine($"- **{d.Title}**: {d.Description}"); }
                if (rev.PendingItems.Count > 0) { sb.AppendLine("\n### Pending items"); foreach (var p in rev.PendingItems) sb.AppendLine($"- [{p.Status}] {p.Title}: {p.Description}"); }
                if (rev.Evidence.Count > 0) { sb.AppendLine("\n### Evidence"); foreach (var e in rev.Evidence) sb.AppendLine(e.Kind == WorkEvidenceKind.FileReference ? $"- {e.Label}: `{(e.RelativePath ?? "").Replace("`", "")}`" : $"- {e.Label}: {e.Value}"); }
            }
            return Results.Text(sb.ToString(), "text/markdown; charset=utf-8");
        });
        return routes;
    }

    private static async Task<IResult> Transition(Guid id, WorkSessionStatus status, ControlCenterDbContext db, CancellationToken ct)
    {
        var s = await db.WorkSessions.FindAsync([id], ct); if (s is null) return Results.NotFound();
        if (s.Status != WorkSessionStatus.Open) return Results.Conflict(new { message = "Only open sessions can be closed or abandoned." });
        s.Status = status; s.EndedAtUtc = DateTimeOffset.UtcNow; s.UpdatedAtUtc = DateTimeOffset.UtcNow; await db.SaveChangesAsync(ct); return Results.NoContent();
    }

    private static async Task<IResult> SaveCheckpoint(Guid id, Guid? checkpointId, CheckpointRequest request, ControlCenterDbContext db, CancellationToken ct)
    {
        try
        {
            if (request.IdempotencyKey is null || request.IdempotencyKey.Length is < 1 or > 100 || request.Content is null) return Results.BadRequest(new { message = "Idempotency key and checkpoint content are required." });
            var session = await db.WorkSessions.Include(s => s.Repositories).SingleOrDefaultAsync(s => s.Id == id, ct); if (session is null) return Results.NotFound();
            if (session.Status != WorkSessionStatus.Open) return Results.Conflict(new { message = "Only open sessions can be changed." });
            var sanitized = CheckpointContract.ValidateAndSanitize(request.Content);
            var hash = CheckpointContract.Hash(request.Content);
            Checkpoint checkpoint;
            if (checkpointId is null)
            {
                var found = await db.Checkpoints.Include(c => c.Revisions).SingleOrDefaultAsync(c => c.WorkSessionId == id && c.IdempotencyKey == request.IdempotencyKey, ct);
                if (found is not null) return found.Revisions.Any(r => r.PayloadHash == hash) ? Results.Ok(new { found.Id, Revision = found.Revisions.Max(r => r.Revision), Idempotent = true }) : Results.Conflict(new { message = "Idempotency key was already used with different content." });
                checkpoint = new Checkpoint { WorkSessionId = id, Sequence = (await db.Checkpoints.Where(c => c.WorkSessionId == id).Select(c => (int?)c.Sequence).MaxAsync(ct) ?? 0) + 1, IdempotencyKey = request.IdempotencyKey };
                db.Checkpoints.Add(checkpoint);
            }
            else
            {
                checkpoint = await db.Checkpoints.Include(c => c.Revisions).SingleOrDefaultAsync(c => c.Id == checkpointId && c.WorkSessionId == id, ct) ?? throw new KeyNotFoundException();
                if (checkpoint.Revisions.Any(r => r.PayloadHash == hash)) return Results.Ok(new { checkpoint.Id, Revision = checkpoint.Revisions.First(r => r.PayloadHash == hash).Revision, Idempotent = true });
            }
            var associatedIds = session.Repositories.Select(x => x.RepositoryId).ToHashSet();
            foreach (var ev in request.Content.Evidence)
            {
                if (!Enum.TryParse<WorkEvidenceKind>(ev.Kind, true, out var kind)) throw new ArgumentException("Invalid evidence kind.");
                if (kind == WorkEvidenceKind.FileReference && (ev.RepositoryId is null || !associatedIds.Contains(ev.RepositoryId.Value) || !CheckpointContract.IsSafeRelativePath(ev.RelativePath))) throw new UnauthorizedAccessException("File references must be relative to a repository associated with this session.");
                if (kind != WorkEvidenceKind.FileReference && ev.RepositoryId is not null && !associatedIds.Contains(ev.RepositoryId.Value)) throw new UnauthorizedAccessException("Evidence repository is not associated with this session.");
                if (kind == WorkEvidenceKind.Url && (!Uri.TryCreate(ev.Value, UriKind.Absolute, out var uri) || uri.Scheme is not ("https" or "http"))) throw new ArgumentException("Only HTTP and HTTPS evidence URLs are allowed.");
            }
            var rev = new CheckpointRevision { Checkpoint = checkpoint, Revision = checkpoint.Revisions.Count == 0 ? 1 : checkpoint.Revisions.Max(x => x.Revision) + 1, FormatVersion = request.Content.FormatVersion, Title = CheckpointContract.SanitizeSingleLine(request.Content.Title.Trim()), Summary = CheckpointContract.SanitizeText(request.Content.Summary), ContentMarkdown = sanitized, PayloadHash = hash };
            foreach (var d in request.Content.Decisions) rev.Decisions.Add(new WorkDecision { Title = CheckpointContract.SanitizeText(d.Title), Description = CheckpointContract.SanitizeText(d.Description), Rationale = d.Rationale is null ? null : CheckpointContract.SanitizeText(d.Rationale) });
            foreach (var p in request.Content.PendingItems)
            {
                if (!Enum.TryParse<PendingItemStatus>(p.Status, true, out var ps) || !Enum.TryParse<PendingItemPriority>(p.Priority, true, out var pp)) throw new ArgumentException("Invalid pending item status or priority.");
                rev.PendingItems.Add(new WorkPendingItem { Title = CheckpointContract.SanitizeText(p.Title), Description = CheckpointContract.SanitizeText(p.Description), Status = ps, Priority = pp });
            }
            foreach (var e in request.Content.Evidence)
            {
                Enum.TryParse<WorkEvidenceKind>(e.Kind, true, out var kind);
                rev.Evidence.Add(new WorkEvidence { Kind = kind, Label = CheckpointContract.SanitizeText(e.Label), RepositoryId = e.RepositoryId, RelativePath = e.RelativePath, Value = e.Value is null ? null : CheckpointContract.SanitizeText(e.Value) });
            }
            db.CheckpointRevisions.Add(rev); session.UpdatedAtUtc = DateTimeOffset.UtcNow; await db.SaveChangesAsync(ct);
            return Results.Created($"/api/work-sessions/{id}/checkpoints/{checkpoint.Id}/revisions/{rev.Revision}", new { checkpoint.Id, checkpoint.Sequence, rev.Revision, rev.FormatVersion });
        }
        catch (ArgumentException ex) { return Results.BadRequest(new { message = ex.Message }); }
        catch (UnauthorizedAccessException) { return Results.StatusCode(StatusCodes.Status403Forbidden); }
        catch (KeyNotFoundException) { return Results.NotFound(); }
    }

    private static object ToResponse(WorkSession s) => new { s.Id, s.ProjectId, s.ProjectNameSnapshot, s.Title, Status = s.Status.ToString(), s.StartedAtUtc, s.UpdatedAtUtc, s.EndedAtUtc, Repositories = s.Repositories.Select(x => new { x.RepositoryId, Path = x.Repository?.Path }), Checkpoints = s.Checkpoints.OrderBy(x => x.Sequence).Select(c => new { c.Id, c.Sequence, Revisions = c.Revisions.OrderBy(r => r.Revision).Select(r => new { r.Id, r.Revision, r.FormatVersion, r.Title, r.Summary, r.ContentMarkdown, r.CreatedAtUtc, Decisions = r.Decisions.Select(d => new { d.Title, d.Description, d.Rationale }), PendingItems = r.PendingItems.Select(p => new { p.Title, p.Description, Status = p.Status.ToString(), Priority = p.Priority.ToString() }), Evidence = r.Evidence.Select(e => new { e.Id, Kind = e.Kind.ToString(), e.Label, e.RepositoryId, e.RelativePath, e.Value }) }) }) };
}

public sealed record CreateSessionRequest(Guid ProjectId, string Title, IReadOnlyList<Guid> RepositoryIds, string IdempotencyKey);
public sealed record CheckpointRequest(string IdempotencyKey, CheckpointContent Content);
