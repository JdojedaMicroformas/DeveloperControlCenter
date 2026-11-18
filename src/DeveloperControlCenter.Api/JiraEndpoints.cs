using DeveloperControlCenter.Application.Jira;
using Microsoft.AspNetCore.Http;

namespace DeveloperControlCenter.Api;

public static class JiraEndpoints
{
    public static IEndpointRouteBuilder MapJiraEndpoints(this IEndpointRouteBuilder routes)
    {
        var jira = routes.MapGroup("/api/jira").WithTags("Jira Cloud read-only");
        jira.MapGet("/connections", async (IJiraApplicationService service, CancellationToken ct) => Results.Ok(await service.GetConnectionsAsync(ct)));
        jira.MapPost("/connections", async (JiraConnectionInput input, IJiraApplicationService service, CancellationToken ct) =>
        {
            try { var view = await service.SaveConnectionAsync(input, ct); return Results.Created($"/api/jira/connections/{view.Id}", view); }
            catch (ArgumentException ex) { return Results.BadRequest(new { message = ex.Message }); }
            catch (PlatformNotSupportedException ex) { return Results.Problem(ex.Message, statusCode: 501); }
        });
        jira.MapDelete("/connections/{id:guid}", async (Guid id, IJiraApplicationService service, CancellationToken ct) =>
        {
            try { await service.DeleteConnectionAsync(id, ct); return Results.NoContent(); }
            catch (KeyNotFoundException) { return Results.NotFound(); }
            catch (PlatformNotSupportedException ex) { return Results.Problem(ex.Message, statusCode: 501); }
        });
        jira.MapPost("/connections/{id:guid}/test", async (Guid id, IJiraApplicationService service, CancellationToken ct) =>
        {
            try { return Results.Ok(await service.TestConnectionAsync(id, ct)); }
            catch (KeyNotFoundException) { return Results.NotFound(); }
            catch (PlatformNotSupportedException ex) { return Results.Problem(ex.Message, statusCode: 501); }
        });
        jira.MapPost("/connections/{id:guid}/sync", async (Guid id, bool full, IJiraApplicationService service, CancellationToken ct) =>
        {
            try { return Results.Ok(await service.SynchronizeAsync(id, full, ct)); }
            catch (KeyNotFoundException) { return Results.NotFound(); }
            catch (ArgumentException ex) { return Results.BadRequest(new { message = ex.Message }); }
            catch (PlatformNotSupportedException ex) { return Results.Problem(ex.Message, statusCode: 501); }
        });
        jira.MapGet("/projects", async (Guid? projectId, IJiraApplicationService service, CancellationToken ct) => Results.Ok(await service.GetProjectsAsync(projectId, ct)));
        jira.MapPut("/project-links", async (ProjectLinkRequest request, IJiraApplicationService service, CancellationToken ct) =>
        {
            try { return Results.Ok(await service.LinkProjectAsync(request.ProjectId, request.JiraProjectId, request.Remove, ct)); }
            catch (KeyNotFoundException) { return Results.NotFound(); }
        });
        jira.MapGet("/issues", async (Guid? jiraInstanceId, Guid? projectId, Guid? repositoryId, Guid? workSessionId, string? search, string? status, bool includeStale, IJiraApplicationService service, CancellationToken ct) =>
            Results.Ok(await service.GetIssuesAsync(new JiraIssueFilter(jiraInstanceId, projectId, repositoryId, workSessionId, search, status, includeStale), ct)));
        jira.MapGet("/issues/{id:guid}", async (Guid id, IJiraApplicationService service, CancellationToken ct) => await service.GetIssueAsync(id, ct) is { } issue ? Results.Ok(issue) : Results.NotFound());
        jira.MapPost("/connections/{instanceId:guid}/issues/{issueKey}/cache", async (Guid instanceId, string issueKey, IJiraApplicationService service, CancellationToken ct) =>
        {
            try { return Results.Ok(await service.ImportIssueAsync(instanceId, issueKey, ct)); }
            catch (ArgumentException ex) { return Results.BadRequest(new { message = ex.Message }); }
            catch (KeyNotFoundException) { return Results.NotFound(); }
            catch (JiraRemoteException ex) { return JiraError(ex); }
        });
        jira.MapPut("/issues/{id:guid}/links", async (Guid id, JiraIssueAssociation association, IJiraApplicationService service, CancellationToken ct) =>
        {
            try { return Results.Ok(await service.LinkIssueAsync(id, association, ct)); }
            catch (ArgumentException ex) { return Results.BadRequest(new { message = ex.Message }); }
            catch (KeyNotFoundException) { return Results.NotFound(); }
        });
        return routes;
    }

    private static IResult JiraError(JiraRemoteException ex) => Results.Problem(ex.PublicMessage, statusCode: ex.State switch
    {
        DeveloperControlCenter.Domain.JiraConnectionState.InvalidCredentials => StatusCodes.Status401Unauthorized,
        DeveloperControlCenter.Domain.JiraConnectionState.InsufficientPermissions => StatusCodes.Status403Forbidden,
        DeveloperControlCenter.Domain.JiraConnectionState.RateLimited => StatusCodes.Status429TooManyRequests,
        DeveloperControlCenter.Domain.JiraConnectionState.RedirectBlocked => StatusCodes.Status502BadGateway,
        _ => StatusCodes.Status503ServiceUnavailable
    });
}

public sealed record ProjectLinkRequest(Guid ProjectId, Guid JiraProjectId, bool Remove = false);
