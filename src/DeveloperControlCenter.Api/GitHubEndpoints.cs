using DeveloperControlCenter.Application.GitHub;
using DeveloperControlCenter.Domain;
using Microsoft.AspNetCore.Http;

namespace DeveloperControlCenter.Api;

public static class GitHubEndpoints
{
    public static IEndpointRouteBuilder MapGitHubEndpoints(this IEndpointRouteBuilder routes)
    {
        var github = routes.MapGroup("/api/github").WithTags("GitHub read-only");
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
        github.MapGet("/repositories", async (string? search, Guid? localRepositoryId, GitHubItemKind? kind, Guid? installationId, IGitHubApplicationService service, CancellationToken ct, bool includeStale = true) =>
            Results.Ok(await service.GetRepositoriesAsync(new GitHubRepositoryFilter(search, localRepositoryId, kind, includeStale, installationId), ct)));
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
}
