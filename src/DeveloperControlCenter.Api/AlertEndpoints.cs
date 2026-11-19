using DeveloperControlCenter.Application.Alerts;
using DeveloperControlCenter.Domain;

namespace DeveloperControlCenter.Api;

public static class AlertEndpoints
{
    public static IEndpointRouteBuilder MapAlertEndpoints(this IEndpointRouteBuilder routes)
    {
        routes.MapGet("/api/dashboard/projects", async (IAlertApplicationService service, CancellationToken ct) =>
            Results.Ok(await service.GetProjectSummariesAsync(ct)));
        routes.MapGet("/api/dashboard/projects/{projectId:guid}", async (Guid projectId, IAlertApplicationService service, CancellationToken ct) =>
            await service.GetProjectDashboardAsync(projectId, ct) is { } value ? Results.Ok(value) : Results.NotFound());

        var alerts = routes.MapGroup("/api/alerts").WithTags("Local alerts");
        alerts.MapGet("/", async (Guid? projectId, AlertState? state, AlertSeverity? severity, string? ruleCode,
            AlertSourceKind? sourceKind, DateTimeOffset? fromUtc, DateTimeOffset? toUtc, int? page, int? pageSize,
            IAlertApplicationService service, CancellationToken ct) =>
        {
            if (state is { } stateValue && !Enum.IsDefined(stateValue) ||
                severity is { } severityValue && !Enum.IsDefined(severityValue) ||
                sourceKind is { } sourceValue && !Enum.IsDefined(sourceValue) ||
                page is < 1 || pageSize is < 1 or > 100 ||
                fromUtc is { } from && toUtc is { } to && from > to)
                return Results.BadRequest(new { message = "Invalid alert filters or pagination values." });
            return Results.Ok(await service.GetAlertsAsync(new AlertFilter(projectId, state, severity, ruleCode, sourceKind, fromUtc, toUtc,
                page ?? 1, pageSize ?? 50), ct));
        });
        alerts.MapGet("/{id:guid}", async (Guid id, IAlertApplicationService service, CancellationToken ct) =>
            await service.GetAlertAsync(id, ct) is { } value ? Results.Ok(value) : Results.NotFound());
        alerts.MapPost("/{id:guid}/acknowledgement", (Guid id, AcknowledgeAlertInput input, IAlertApplicationService service, CancellationToken ct) =>
            Execute(async () => Results.Ok(await service.AcknowledgeAsync(id, input, ct))));
        alerts.MapPost("/{id:guid}/suppression", (Guid id, SuppressAlertInput input, IAlertApplicationService service, CancellationToken ct) =>
            Execute(async () => Results.Ok(await service.SuppressAsync(id, input, ct))));
        alerts.MapPost("/{id:guid}/resolution", (Guid id, ResolveAlertInput input, IAlertApplicationService service, CancellationToken ct) =>
            Execute(async () => Results.Ok(await service.ResolveAsync(id, input, ct))));
        alerts.MapPost("/evaluate", (bool? fullReconciliation, IAlertApplicationService service, CancellationToken ct) =>
            Execute(async () => Results.Ok(await service.EvaluateAsync(fullReconciliation ?? false, ct))));
        alerts.MapGet("/evaluation/latest", async (IAlertApplicationService service, CancellationToken ct) =>
            await service.GetLatestEvaluationAsync(ct) is { } run ? Results.Ok(run) : Results.NotFound());

        routes.MapGet("/api/alert-rules", async (Guid? projectId, IAlertApplicationService service, CancellationToken ct) =>
            Results.Ok(await service.GetRulesAsync(projectId, ct)));
        routes.MapPut("/api/alert-rules/{code}", (string code, UpdateAlertRuleInput input, IAlertApplicationService service, CancellationToken ct) =>
            Execute(async () => Results.Ok(await service.UpdateRuleAsync(code, input, ct))));
        routes.MapPut("/api/projects/{projectId:guid}/alert-rules/{code}", (Guid projectId, string code,
            ProjectAlertRuleOverrideInput input, IAlertApplicationService service, CancellationToken ct) =>
            Execute(async () => { await service.SetProjectOverrideAsync(projectId, code, input, ct); return Results.NoContent(); }));

        routes.MapGet("/api/alert-rollout-policies", async (Guid? projectId, Guid? releaseId, IAlertApplicationService service, CancellationToken ct) =>
            Results.Ok(await service.GetRolloutPoliciesAsync(projectId, releaseId, ct)));
        routes.MapPost("/api/alert-rollout-policies", (AlertRolloutPolicyInput input, IAlertApplicationService service, CancellationToken ct) =>
            Execute(async () => Results.Created("/api/alert-rollout-policies", await service.SaveRolloutPolicyAsync(input, ct))));
        routes.MapPut("/api/alert-rollout-policies", (AlertRolloutPolicyInput input, IAlertApplicationService service, CancellationToken ct) =>
            Execute(async () => Results.Ok(await service.SaveRolloutPolicyAsync(input, ct))));
        routes.MapDelete("/api/alert-rollout-policies/{id:guid}", (Guid id, string actor, string reason, string idempotencyKey,
            IAlertApplicationService service, CancellationToken ct) =>
            Execute(async () => { await service.DeleteRolloutPolicyAsync(id, actor, reason, idempotencyKey, ct); return Results.NoContent(); }));
        return routes;
    }

    private static async Task<IResult> Execute(Func<Task<IResult>> action)
    {
        try { return await action(); }
        catch (KeyNotFoundException ex) { return Results.NotFound(new { message = ex.Message }); }
        catch (AlertConflictException ex) { return Results.Conflict(new { message = ex.Message }); }
        catch (AlertValidationException ex) { return Results.BadRequest(new { message = ex.Message }); }
    }
}
