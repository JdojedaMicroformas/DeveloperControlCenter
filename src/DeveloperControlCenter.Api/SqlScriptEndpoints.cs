using DeveloperControlCenter.Application.SqlScripts;

namespace DeveloperControlCenter.Api;

public static class SqlScriptEndpoints
{
    public static IEndpointRouteBuilder MapSqlScriptEndpoints(this IEndpointRouteBuilder routes)
    {
        var catalog = routes.MapGroup("/api/sql-scripts").WithTags("SQL script catalog");
        catalog.MapGet("/", (Guid? projectId, Guid? componentId, Guid? repositoryId, string? search, ISqlScriptApplicationService service, CancellationToken ct) =>
            Execute(async () => Results.Ok(await service.SearchAsync(projectId, componentId, repositoryId, search, ct))));
        catalog.MapPost("/", (RegisterSqlScriptInput input, ISqlScriptApplicationService service, CancellationToken ct) =>
            Execute(async () => Results.Created($"/api/sql-scripts", await service.RegisterAsync(input, ct))));
        catalog.MapGet("/{id:guid}", async (Guid id, ISqlScriptApplicationService service, CancellationToken ct) =>
            await service.GetAsync(id, ct) is { } script ? Results.Ok(script) : Results.NotFound());
        catalog.MapGet("/{id:guid}/revisions", (Guid id, ISqlScriptApplicationService service, CancellationToken ct) =>
            Execute(async () => Results.Ok(await service.GetRevisionsAsync(id, ct))));
        catalog.MapPost("/{id:guid}/scan", (Guid id, ISqlScriptApplicationService service, CancellationToken ct) =>
            Execute(async () => Results.Ok(await service.ScanAsync(id, ct))));

        var releases = routes.MapGroup("/api/deployments/releases/{releaseId:guid}/sql-scripts").WithTags("SQL script releases");
        releases.MapGet("/", (Guid releaseId, ISqlScriptApplicationService service, CancellationToken ct) =>
            Execute(async () => Results.Ok(await service.GetReleaseScriptsAsync(releaseId, ct))));
        releases.MapPost("/", (Guid releaseId, IncludeReleaseSqlScriptInput input, ISqlScriptApplicationService service, CancellationToken ct) =>
            Execute(async () => Results.Created($"/api/deployments/releases/{releaseId}/sql-scripts", await service.IncludeInReleaseAsync(releaseId, input, ct))));
        releases.MapPost("/{releaseSqlScriptId:guid}/dependencies", (Guid releaseId, Guid releaseSqlScriptId, AddSqlScriptDependencyInput input, ISqlScriptApplicationService service, CancellationToken ct) =>
            Execute(async () => Results.Created($"/api/deployments/releases/{releaseId}/sql-scripts/{releaseSqlScriptId}/dependencies",
                await service.AddDependencyAsync(releaseId, releaseSqlScriptId, input, ct))));

        var executions = routes.MapGroup("/api/sql-script-executions").WithTags("SQL script declarations");
        executions.MapGet("/", (Guid? projectId, Guid? repositoryId, Guid? environmentId, ISqlScriptApplicationService service, CancellationToken ct) =>
            Execute(async () => Results.Ok(await service.GetHistoryAsync(projectId, repositoryId, environmentId, ct))));
        executions.MapPost("/", (CreateSqlScriptExecutionInput input, ISqlScriptApplicationService service, CancellationToken ct) =>
            Execute(async () => Results.Created("/api/sql-script-executions", await service.CreateExecutionAsync(input, ct))));
        executions.MapPost("/{id:guid}/events", (Guid id, AddSqlScriptExecutionEventInput input, ISqlScriptApplicationService service, CancellationToken ct) =>
            Execute(async () => Results.Created($"/api/sql-script-executions/{id}/events", await service.AddExecutionEventAsync(id, input, ct))));
        executions.MapPost("/{id:guid}/evidence", (Guid id, AddSqlScriptEvidenceInput input, ISqlScriptApplicationService service, CancellationToken ct) =>
            Execute(async () => Results.Created($"/api/sql-script-executions/{id}/evidence", await service.AddEvidenceAsync(id, input, ct))));

        routes.MapGet("/api/sql-scripts/environment-status", (Guid releaseId, Guid environmentId, ISqlScriptApplicationService service, CancellationToken ct) =>
            Execute(async () => Results.Ok(await service.GetEnvironmentStatusAsync(releaseId, environmentId, ct))))
            .WithTags("SQL script declarations");
        return routes;
    }

    private static async Task<IResult> Execute(Func<Task<IResult>> action)
    {
        try { return await action(); }
        catch (SqlScriptConflictException ex) { return Results.Conflict(new { message = ex.Message }); }
        catch (SqlScriptValidationException ex) { return Results.BadRequest(new { message = ex.Message }); }
        catch (SqlScriptSourceReadException ex) { return Results.UnprocessableEntity(new { state = ex.State.ToString(), message = ex.Message }); }
    }
}
