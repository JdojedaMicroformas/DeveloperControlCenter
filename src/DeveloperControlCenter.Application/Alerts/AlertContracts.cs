using DeveloperControlCenter.Domain;

namespace DeveloperControlCenter.Application.Alerts;

public sealed record AlertRuleDefinition(string Code, string Name, string Description, int DefaultThresholdMinutes,
    int DefaultGracePeriodMinutes, AlertSeverity DefaultSeverity, string ParametersJson = "{}");
public sealed record AlertRuleView(Guid Id, string Code, string Name, string Description, bool IsEnabled, int Revision,
    AlertSeverity Severity, int ThresholdMinutes, int GracePeriodMinutes, string ParametersJson);
public sealed record UpdateAlertRuleInput(bool IsEnabled, AlertSeverity Severity, int ThresholdMinutes,
    int GracePeriodMinutes, string ParametersJson, string ChangedBy, string IdempotencyKey);
public sealed record ProjectAlertRuleOverrideInput(bool? IsEnabled, AlertSeverity? Severity, int? ThresholdMinutes,
    int? GracePeriodMinutes);
public sealed record AlertRolloutPolicyInput(Guid ReleaseId, Guid EnvironmentId, DateTimeOffset TargetAtUtc,
    int GracePeriodMinutes, IReadOnlyCollection<Guid> RequiredReleaseComponentIds,
    Guid? CompareAgainstEnvironmentId, bool RequireArtifactEquality, bool IsActive, string? Notes);
public sealed record AlertRolloutPolicyView(Guid Id, Guid ReleaseId, Guid EnvironmentId, string EnvironmentName,
    DateTimeOffset TargetAtUtc, int GracePeriodMinutes, IReadOnlyCollection<Guid> RequiredReleaseComponentIds,
    Guid? CompareAgainstEnvironmentId, string? CompareAgainstEnvironmentName, bool RequireArtifactEquality, bool IsActive, string? Notes);
public sealed record AlertFilter(Guid? ProjectId, AlertState? State, AlertSeverity? Severity, string? RuleCode,
    AlertSourceKind? SourceKind, DateTimeOffset? FromUtc, DateTimeOffset? ToUtc, int Page = 1, int PageSize = 50);
public sealed record AlertEventView(Guid Id, AlertEventKind Kind, string Actor, string? Reason, DateTimeOffset OccurredAtUtc);
public sealed record AlertView(Guid Id, Guid? ProjectId, string RuleCode, string RuleName, string SourceKey,
    string ScopeKey, AlertSourceKind SourceKind, AlertState State, AlertSeverity Severity, string Title,
    string Description, DateTimeOffset FirstDetectedAtUtc, DateTimeOffset LastDetectedAtUtc,
    DateTimeOffset? AcknowledgedAtUtc, string? AcknowledgedBy, DateTimeOffset? ResolvedAtUtc,
    bool IsSuppressed, DateTimeOffset? SuppressionExpiresAtUtc, IReadOnlyCollection<AlertEventView> Events);
public sealed record AlertPage(IReadOnlyCollection<AlertView> Items, int Page, int PageSize, int TotalCount);
public sealed record AcknowledgeAlertInput(string Actor, string? Note, string IdempotencyKey);
public sealed record SuppressAlertInput(string Actor, string Reason, DateTimeOffset? ExpiresAtUtc, string IdempotencyKey);
public sealed record ResolveAlertInput(string Actor, string Reason, string IdempotencyKey);
public sealed record AlertEvaluationResult(Guid RunId, AlertEvaluationStatus Status, bool IsFullReconciliation,
    DateTimeOffset StartedAtUtc, DateTimeOffset? CompletedAtUtc, int TriggeredCount, int ClearedCount,
    int UnknownCount, int NotApplicableCount, string? SafeError);

public sealed record AlertProjectSummary(Guid ProjectId, string ProjectName, int ActiveAlerts, int CriticalAlerts,
    int OpenJiraIssues, int StalledJiraIssues, int OpenPullRequests, int FailedCiChecks, int OpenWorkSessions,
    int RecentCheckpoints, int ActiveReleases, int PendingDeployments, int FailedDeployments,
    int PendingSqlScripts, int FailedSqlScripts, DateTimeOffset? LastEvaluatedAtUtc,
    IReadOnlyCollection<AlertSourceCoverageView> Coverage);
public sealed record AlertProjectDashboard(Guid ProjectId, string ProjectName, DateTimeOffset AsOfUtc,
    IReadOnlyCollection<AlertSourceCoverageView> Coverage, IReadOnlyCollection<AlertProjectSectionView> Sections,
    IReadOnlyCollection<AlertView> ActiveAlerts, AlertEvaluationResult? LatestEvaluation);
public sealed record AlertProjectSectionView(string Code, string Title, int ItemCount, int AlertCount,
    bool HasData, string? EmptyState, DateTimeOffset? LatestUpdatedAtUtc);
public sealed record AlertSourceCoverageView(string SourceCode, string State, DateTimeOffset? LastSuccessfulSyncAtUtc,
    DateTimeOffset? LastObservedAtUtc, string? SafeMessage);

public sealed record AlertConditionObservation(string RuleCode, Guid? ProjectId, AlertSourceKind SourceKind,
    string SourceKey, string ScopeKey, string Title, string Description, bool IsApplicable,
    bool HasCompleteData, string? ObservedState, DateTimeOffset? RelevantAtUtc, IReadOnlyCollection<string> TerminalStates,
    DateTimeOffset ObservedAtUtc, string? UnknownReason = null, int CandidateGraceMinutes = 0);
public sealed record AlertEvaluationSnapshot(DateTimeOffset CapturedAtUtc,
    IReadOnlyCollection<AlertConditionObservation> Conditions,
    IReadOnlyCollection<AlertSourceCoverageView> Coverage,
    IReadOnlyCollection<ProjectDashboardSnapshot> Projects,
    IReadOnlyCollection<AlertEvaluationCursorValue> Cursors);
public sealed record ProjectDashboardSnapshot(Guid ProjectId, string ProjectName, int OpenJiraIssues,
    int StalledJiraIssues, int OpenPullRequests, int FailedCiChecks, int OpenWorkSessions, int RecentCheckpoints,
    int ActiveReleases, int PendingDeployments, int FailedDeployments, int PendingSqlScripts, int FailedSqlScripts,
    IReadOnlyCollection<AlertSourceCoverageView> Coverage);
public sealed record AlertEvaluationCursorValue(string SourceCode, string ScopeKey, string? Watermark);

public interface IAlertApplicationService
{
    Task<IReadOnlyCollection<AlertProjectSummary>> GetProjectSummariesAsync(CancellationToken ct);
    Task<AlertProjectDashboard?> GetProjectDashboardAsync(Guid projectId, CancellationToken ct);
    Task<AlertPage> GetAlertsAsync(AlertFilter filter, CancellationToken ct);
    Task<AlertView?> GetAlertAsync(Guid id, CancellationToken ct);
    Task<IReadOnlyCollection<AlertRuleView>> GetRulesAsync(Guid? projectId, CancellationToken ct);
    Task<AlertRuleView> UpdateRuleAsync(string code, UpdateAlertRuleInput input, CancellationToken ct);
    Task SetProjectOverrideAsync(Guid projectId, string code, ProjectAlertRuleOverrideInput input, CancellationToken ct);
    Task<IReadOnlyCollection<AlertRolloutPolicyView>> GetRolloutPoliciesAsync(Guid? projectId, Guid? releaseId, CancellationToken ct);
    Task<AlertRolloutPolicyView> SaveRolloutPolicyAsync(AlertRolloutPolicyInput input, CancellationToken ct);
    Task DeleteRolloutPolicyAsync(Guid id, string actor, string reason, string idempotencyKey, CancellationToken ct);
    Task<AlertView> AcknowledgeAsync(Guid id, AcknowledgeAlertInput input, CancellationToken ct);
    Task<AlertView> SuppressAsync(Guid id, SuppressAlertInput input, CancellationToken ct);
    Task<AlertView> ResolveAsync(Guid id, ResolveAlertInput input, CancellationToken ct);
    Task<AlertEvaluationResult> EvaluateAsync(bool fullReconciliation, CancellationToken ct);
    Task<AlertEvaluationResult?> GetLatestEvaluationAsync(CancellationToken ct);
}

public sealed class AlertValidationException(string message) : Exception(message);
public sealed class AlertConflictException(string message) : Exception(message);
