using DeveloperControlCenter.Application.Deployments;
using DeveloperControlCenter.Domain;

namespace DeveloperControlCenter.Api;

public static class DeploymentEndpoints
{
    public static IEndpointRouteBuilder MapDeploymentEndpoints(this IEndpointRouteBuilder routes)
    {
        var api = routes.MapGroup("/api/deployments").WithTags("Deployments");
        api.MapGet("/environments", (Guid projectId, IDeploymentService service, CancellationToken ct) => Execute(async () => Results.Ok(await service.GetEnvironmentsAsync(projectId, ct))));
        api.MapPost("/environments", (EnvironmentInput input, IDeploymentService service, CancellationToken ct) => Execute(async () => Results.Ok(await service.SaveEnvironmentAsync(input, ct))));
        api.MapPut("/environments/{id:guid}/active", (Guid id, ActiveInput input, IDeploymentService service, CancellationToken ct) => Execute(async () => { await service.SetEnvironmentActiveAsync(id, input.Active, ct); return Results.NoContent(); }));
        api.MapGet("/components", (Guid projectId, IDeploymentService service, CancellationToken ct) => Execute(async () => Results.Ok(await service.GetComponentsAsync(projectId, ct))));
        api.MapPost("/components", (ComponentInput input, IDeploymentService service, CancellationToken ct) => Execute(async () => Results.Created("/api/deployments/components", await service.SaveComponentAsync(input, ct))));
        api.MapPut("/components/{id:guid}", (Guid id, ComponentInput input, IDeploymentService service, CancellationToken ct) => Execute(async () => Results.Ok(await service.UpdateComponentAsync(id, input, ct))));
        api.MapPut("/components/{id:guid}/repositories/{repositoryId:guid}", (Guid id, Guid repositoryId, IDeploymentService service, CancellationToken ct, bool remove = false) => Execute(async () => { await service.LinkRepositoryAsync(id, repositoryId, remove, ct); return Results.NoContent(); }));
        api.MapPut("/components/{id:guid}/active", (Guid id, ActiveInput input, IDeploymentService service, CancellationToken ct) => Execute(async () => { await service.SetComponentActiveAsync(id, input.Active, ct); return Results.NoContent(); }));
        api.MapGet("/releases", (Guid projectId, IDeploymentService service, CancellationToken ct) => Execute(async () => Results.Ok(await service.GetReleasesAsync(projectId, ct))));
        api.MapPost("/releases", (ReleaseInput input, IDeploymentService service, CancellationToken ct) => Execute(async () => Results.Created("/api/deployments/releases", await service.CreateReleaseAsync(input, ct))));
        api.MapPost("/releases/{id:guid}/components", (Guid id, ReleaseComponentInput input, IDeploymentService service, CancellationToken ct) => Execute(async () => Results.Created($"/api/deployments/releases/{id}/components", await service.AddReleaseComponentAsync(id, input, ct))));
        api.MapPut("/release-components/{id:guid}/links", (Guid id, ReleaseLinkHttpInput input, IDeploymentService service, CancellationToken ct) => Execute(async () => { await service.LinkReleaseComponentAsync(id, new ReleaseLinkInput(input.JiraIssueId ?? Guid.Empty, input.GitHubItemId), ct); return Results.NoContent(); }));
        api.MapGet("/link-options", (Guid projectId, IDeploymentService service, CancellationToken ct) => Execute(async () => Results.Ok(await service.GetLinkOptionsAsync(projectId, ct))));
        api.MapPut("/releases/{id:guid}/status", (Guid id, ReleaseStatusInput input, IDeploymentService service, CancellationToken ct) => Execute(async () => { await service.SetReleaseStatusAsync(id, input.Status, input.Actor, input.IdempotencyKey, ct); return Results.NoContent(); }));
        api.MapPost("/attempts", (DeploymentInput input, IDeploymentService service, CancellationToken ct) => Execute(async () => Results.Created($"/api/deployments/attempts", await service.CreateDeploymentAsync(input, ct))));
        api.MapPost("/attempts/{id:guid}/events", (Guid id, DeploymentEventInput input, IDeploymentService service, CancellationToken ct) => Execute(async () => Results.Created($"/api/deployments/attempts/{id}/events", await service.AddEventAsync(id, input, ct))));
        api.MapPost("/attempts/{id:guid}/evidence", (Guid id, DeploymentEvidenceInput input, IDeploymentService service, CancellationToken ct) => Execute(async () => Results.Created($"/api/deployments/attempts/{id}/evidence", await service.AddEvidenceAsync(id, input, ct))));
        api.MapPost("/attempts/{id:guid}/verifications", (Guid id, DeploymentVerificationInput input, IDeploymentService service, CancellationToken ct) => Execute(async () => Results.Created($"/api/deployments/attempts/{id}/verifications", await service.AddVerificationAsync(id, input, ct))));
        api.MapGet("/releases/{id:guid}/history", (Guid id, IDeploymentService service, CancellationToken ct) => Execute(async () => Results.Ok(await service.GetHistoryAsync(id, ct))));
        api.MapGet("/releases/{id:guid}/matrix", (Guid id, Guid[]? environmentIds, IDeploymentService service, CancellationToken ct) => Execute(async () => Results.Ok(await service.GetMatrixAsync(id, environmentIds, ct))));
        api.MapGet("/compare", (Guid leftEnvironmentId, Guid rightEnvironmentId, IDeploymentService service, CancellationToken ct) => Execute(async () => Results.Ok(await service.CompareAsync(leftEnvironmentId, rightEnvironmentId, ct))));
        return routes;
    }

    private static async Task<IResult> Execute(Func<Task<IResult>> work)
    {
        try { return await work(); }
        catch (KeyNotFoundException ex) { return Results.NotFound(new { message = ex.Message }); }
        catch (DeploymentConflictException ex) { return Results.Conflict(new { message = ex.Message }); }
        catch (DeploymentValidationException ex) { return Results.BadRequest(new { message = ex.Message }); }
    }
}

public sealed record ActiveInput(bool Active);
public sealed record ReleaseStatusInput(ReleaseStatus Status, string Actor, string IdempotencyKey);
public sealed record ReleaseLinkHttpInput(Guid? JiraIssueId, long? GitHubItemId);
