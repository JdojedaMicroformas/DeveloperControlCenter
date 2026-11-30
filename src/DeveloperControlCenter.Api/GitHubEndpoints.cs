using DeveloperControlCenter.Application.GitHub;
using DeveloperControlCenter.Domain;
using Microsoft.AspNetCore.Http;

namespace DeveloperControlCenter.Api;

public static class GitHubEndpoints
{
    public static IEndpointRouteBuilder MapGitHubEndpoints(this IEndpointRouteBuilder routes)
    {
        var github = routes.MapGroup("/api/github").WithTags("GitHub read-only");
        github.MapPost("/installations/{id:guid}/sync-jobs/{mode}", async (Guid id, string mode, GitHubRecoveryRequest? request, GitHubSyncJobQueue queue, HttpRequest httpRequest, CancellationToken ct) =>
        {
            var normalized = mode switch { "full" => "Full", "discover" => "Discovery", "monitored" => "Monitored", "selected" => "Selected", "retry-selected" => "RetrySelected", "retry-stale" => "RetryStale", _ => null };
            if (normalized is null) return Results.BadRequest(new { message = "Modo de sincronización no válido." });
            var ids = request?.GitHubRepositoryIds ?? [];
            if (normalized is "Selected" or "RetrySelected" && (ids.Count is 0 or > 300 || ids.Any(value => value <= 0))) return Results.BadRequest(new { message = "Selecciona entre 1 y 300 repositorios válidos." });
            return await EnqueueJobAsync(queue, new GitHubSyncJobRequest(id, normalized, ids), httpRequest, ct);
        });
        github.MapPost("/installations/{id:guid}/projects/{projectId:guid}/sync-jobs", async (Guid id, Guid projectId, GitHubSyncJobQueue queue, HttpRequest httpRequest, CancellationToken ct) =>
        {
            return await EnqueueJobAsync(queue, new GitHubSyncJobRequest(id, "Project", ProjectId: projectId), httpRequest, ct);
        });
        github.MapGet("/sync-jobs/{jobId:guid}", async (Guid jobId, GitHubSyncJobQueue queue, IGitHubApplicationService service, CancellationToken ct) =>
        {
            var job = await queue.GetAsync(jobId, ct);
            if (job is null) return Results.NotFound();
            var run = await FindJobRunAsync(job, service, ct);
            return Results.Ok(new { job, progress = run });
        });
        github.MapGet("/installations/{id:guid}/sync-jobs/active", async (Guid id, GitHubSyncJobQueue queue, IGitHubApplicationService service, CancellationToken ct) =>
        {
            var job = await queue.GetActiveAsync(id, ct);
            if (job is null) return Results.NoContent();
            var run = await FindJobRunAsync(job, service, ct);
            return Results.Ok(new { job, progress = run });
        });
        github.MapGet("/installations/{id:guid}/sync-jobs/latest", async (Guid id, GitHubSyncJobQueue queue, IGitHubApplicationService service, CancellationToken ct) =>
        {
            var job = await queue.GetLatestAsync(id, ct);
            if (job is null) return Results.NoContent();
            return Results.Ok(new { job, progress = await FindJobRunAsync(job, service, ct) });
        });
        github.MapPost("/sync-jobs/{jobId:guid}/cancel", async (Guid jobId, GitHubSyncJobQueue queue, CancellationToken ct) =>
        {
            try
            {
                return await queue.CancelAsync(jobId, ct) ? Results.NoContent() : Results.Conflict(new { message = "La ejecución ya terminó o no existe." });
            }
            catch (GitHubSyncStatePersistenceException)
            {
                return Results.Problem("No se pudo confirmar la cancelación en el almacenamiento local.", statusCode: StatusCodes.Status503ServiceUnavailable);
            }
        });
        github.MapPost("/sync-jobs/{jobId:guid}/retry", async (Guid jobId, GitHubSyncJobQueue queue, HttpRequest httpRequest, CancellationToken ct) =>
        {
            try
            {
                var job = await queue.RetryAsync(jobId, IdempotencyKey(httpRequest), ct);
                return Results.Accepted($"/api/github/sync-jobs/{job.JobId}", job);
            }
            catch (KeyNotFoundException) { return Results.NotFound(); }
            catch (GitHubSyncConflictException ex) { return Results.Conflict(new { message = ex.Message }); }
            catch (GitHubSyncQueueFullException ex) { return Results.Problem(ex.Message, statusCode: StatusCodes.Status503ServiceUnavailable); }
            catch (ArgumentException ex) { return Results.BadRequest(new { message = ex.Message }); }
        });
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
        github.MapPost("/installations/{id:guid}/sync", async (Guid id, GitHubSyncJobQueue queue, IGitHubApplicationService service, HttpRequest request, CancellationToken ct) =>
            await ExecuteLegacyJobAsync(queue, service, new GitHubSyncJobRequest(id, "Full"), request, ct));
        github.MapPost("/installations/{id:guid}/discover", async (Guid id, GitHubSyncJobQueue queue, IGitHubApplicationService service, HttpRequest request, CancellationToken ct) =>
            await ExecuteLegacyJobAsync(queue, service, new GitHubSyncJobRequest(id, "Discovery"), request, ct));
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
        github.MapPost("/installations/{id:guid}/sync-monitored", async (Guid id, GitHubSyncJobQueue queue, IGitHubApplicationService service, HttpRequest request, CancellationToken ct) =>
            await ExecuteLegacyJobAsync(queue, service, new GitHubSyncJobRequest(id, "Monitored"), request, ct));
        github.MapPost("/installations/{id:guid}/sync-selected", async (Guid id, GitHubRecoveryRequest input, GitHubSyncJobQueue queue, IGitHubApplicationService service, HttpRequest request, CancellationToken ct) =>
            input.GitHubRepositoryIds.Count is 0 or > 300 || input.GitHubRepositoryIds.Any(value => value <= 0)
                ? Results.BadRequest(new { message = "Selecciona entre 1 y 300 repositorios válidos." })
                : await ExecuteLegacyJobAsync(queue, service, new GitHubSyncJobRequest(id, "Selected", input.GitHubRepositoryIds), request, ct));
        github.MapPost("/installations/{id:guid}/projects/{projectId:guid}/sync", async (Guid id, Guid projectId, GitHubSyncJobQueue queue, IGitHubApplicationService service, HttpRequest request, CancellationToken ct) =>
            await ExecuteLegacyJobAsync(queue, service, new GitHubSyncJobRequest(id, "Project", ProjectId: projectId), request, ct));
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
        github.MapPost("/installations/{id:guid}/repositories/{githubRepositoryId:long}/retry", async (Guid id, long githubRepositoryId, GitHubSyncJobQueue queue, IGitHubApplicationService service, HttpRequest request, CancellationToken ct) =>
            await ExecuteLegacyJobAsync(queue, service, new GitHubSyncJobRequest(id, "RetrySingle", [githubRepositoryId]), request, ct));
        github.MapPost("/installations/{id:guid}/repositories/retry", async (Guid id, GitHubRecoveryRequest input, GitHubSyncJobQueue queue, IGitHubApplicationService service, HttpRequest request, CancellationToken ct) =>
            await ExecuteLegacyJobAsync(queue, service, new GitHubSyncJobRequest(id, "RetrySelected", input.GitHubRepositoryIds), request, ct));
        github.MapPost("/installations/{id:guid}/retry-stale", async (Guid id, GitHubSyncJobQueue queue, IGitHubApplicationService service, HttpRequest request, CancellationToken ct) =>
            await ExecuteLegacyJobAsync(queue, service, new GitHubSyncJobRequest(id, "RetryStale"), request, ct));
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
        return latest.FirstOrDefault(run => run.StartedAtUtc >= job.StartedAtUtc.Value);
    }

    private static string? IdempotencyKey(HttpRequest request) => request.Headers["Idempotency-Key"].FirstOrDefault();

    private static async Task<IResult> EnqueueJobAsync(GitHubSyncJobQueue queue, GitHubSyncJobRequest request, HttpRequest httpRequest, CancellationToken cancellationToken)
    {
        try
        {
            var job = await queue.EnqueueAsync(request, IdempotencyKey(httpRequest), cancellationToken);
            return Results.Accepted($"/api/github/sync-jobs/{job.JobId}", job);
        }
        catch (GitHubSyncConflictException ex) { return Results.Conflict(new { message = ex.Message }); }
        catch (GitHubSyncIdempotencyConflictException ex) { return Results.Conflict(new { message = ex.Message }); }
        catch (GitHubSyncQueueFullException ex) { return Results.Problem(ex.Message, statusCode: StatusCodes.Status503ServiceUnavailable); }
        catch (ArgumentException ex) { return Results.BadRequest(new { message = ex.Message }); }
        catch (KeyNotFoundException ex) { return Results.NotFound(new { message = ex.Message }); }
    }

    private static async Task<IResult> ExecuteLegacyJobAsync(GitHubSyncJobQueue queue, IGitHubApplicationService service,
        GitHubSyncJobRequest request, HttpRequest httpRequest, CancellationToken cancellationToken)
    {
        GitHubSyncJobView accepted;
        try { accepted = await queue.EnqueueAsync(request, IdempotencyKey(httpRequest), cancellationToken); }
        catch (GitHubSyncConflictException ex) { return Results.Conflict(new { message = ex.Message }); }
        catch (GitHubSyncIdempotencyConflictException ex) { return Results.Conflict(new { message = ex.Message }); }
        catch (GitHubSyncQueueFullException ex) { return Results.Problem(ex.Message, statusCode: StatusCodes.Status503ServiceUnavailable); }
        catch (ArgumentException ex) { return Results.BadRequest(new { message = ex.Message }); }
        catch (KeyNotFoundException ex) { return Results.NotFound(new { message = ex.Message }); }

        GitHubSyncJobView completed;
        try
        {
            while (true)
            {
                cancellationToken.ThrowIfCancellationRequested();
                completed = await queue.GetAsync(accepted.JobId, cancellationToken) ?? accepted;
                if (completed.State is "Succeeded" or "PartialSuccess" or "Failed" or "Cancelled" or "Interrupted") break;
                await Task.Delay(TimeSpan.FromMilliseconds(100), cancellationToken);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            try { await queue.CancelAsync(accepted.JobId, CancellationToken.None); }
            catch (GitHubSyncStatePersistenceException) { /* The caller already disconnected. */ }
            throw;
        }

        if (completed.FailureKind == "RateLimited")
            return Results.Problem(completed.Message, statusCode: StatusCodes.Status429TooManyRequests);
        var run = completed.RunId is Guid runId ? await service.GetSyncRunAsync(runId, CancellationToken.None) : null;
        if (run is null)
        {
            if (completed.Message == "La instalación o el alcance ya no está disponible.") return Results.NotFound();
            var installation = (await service.GetInstallationsAsync(CancellationToken.None)).SingleOrDefault(item => item.Id == request.InstallationId);
            if (installation is null) return Results.NotFound();
            if (installation.State is not GitHubConnectionState.Connected and not GitHubConnectionState.NotTested)
                return Error(new GitHubRemoteException(installation.State, installation.LastError ?? "No fue posible sincronizar la instalación.", installation.RateLimitResetAtUtc));
            if (completed.State == "Cancelled") return Results.Conflict(new { message = completed.Message });
            return Results.Problem(completed.Message ?? "La sincronización no produjo un resultado persistido.", statusCode: StatusCodes.Status502BadGateway);
        }
        if (completed.State == "Cancelled") return Results.Conflict(new { message = completed.Message });
        if (run.State == "Failed")
        {
            var installation = (await service.GetInstallationsAsync(CancellationToken.None)).SingleOrDefault(item => item.Id == request.InstallationId);
            if (installation is not null && installation.State is not GitHubConnectionState.Connected and not GitHubConnectionState.NotTested)
                return Error(new GitHubRemoteException(installation.State, installation.LastError ?? "No fue posible sincronizar la instalación.", installation.RateLimitResetAtUtc));
        }
        if (request.Mode == "Full")
            return Results.Ok(new GitHubSyncResult(run.InstallationId, run.RepositoriesDiscovered, run.ItemsProcessed,
                run.CompletedAtUtc ?? DateTimeOffset.UtcNow, run.RepositoriesFailed > 0, run.SafeMessage));
        if (request.Mode == "Discovery")
        {
            var catalog = await service.GetRepositoryCatalogAsync(new GitHubRepositoryCatalogFilter(request.InstallationId, Page: 1, PageSize: 1), CancellationToken.None);
            return Results.Ok(new GitHubDiscoveryResult(request.InstallationId, run.Id, run.State,
                catalog?.Summary.Available ?? run.RepositoriesSucceeded, catalog?.Summary.Unavailable ?? 0,
                run.CompletedAtUtc ?? DateTimeOffset.UtcNow, run.SafeMessage));
        }
        return Results.Ok(new GitHubRecoveryResult(run.InstallationId, run.Id, run.State, run.RepositoriesDiscovered,
            run.RepositoriesSucceeded, run.RepositoriesFailed, run.ItemsProcessed, run.RepositoriesFailed > 0,
            run.CompletedAtUtc ?? DateTimeOffset.UtcNow, run.SafeMessage));
    }
}
