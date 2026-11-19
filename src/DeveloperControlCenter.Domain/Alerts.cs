namespace DeveloperControlCenter.Domain;

public enum AlertSeverity { Low, Medium, High, Critical }
public enum AlertState { Active, Acknowledged, Resolved }
public enum AlertSourceKind { JiraIssue, GitHubPullRequest, GitHubCheck, WorkSession, Release, Deployment, SqlScript, Connector, EnvironmentComparison }
public enum AlertEvaluationOutcome { Triggered, Cleared, Unknown, NotApplicable }
public enum AlertEventKind { Triggered, Acknowledged, Unacknowledged, Resolved, Suppressed, SuppressionExpired, SuppressionCleared, Reconciled }
public enum AlertEvaluationStatus { Running, Completed, Failed, Cancelled }

public sealed class AlertRule
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public required string Code { get; set; }
    public required string Name { get; set; }
    public required string Description { get; set; }
    public bool IsEnabled { get; set; } = true;
    public int CurrentRevision { get; set; } = 1;
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public ICollection<AlertRuleRevision> Revisions { get; set; } = new List<AlertRuleRevision>();
}

public sealed class AlertRuleRevision
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid AlertRuleId { get; set; }
    public AlertRule? AlertRule { get; set; }
    public int Revision { get; set; }
    public AlertSeverity Severity { get; set; } = AlertSeverity.Medium;
    public int ThresholdMinutes { get; set; }
    public int GracePeriodMinutes { get; set; }
    public string ParametersJson { get; set; } = "{}";
    public required string ChangedBy { get; set; }
    public required string IdempotencyKey { get; set; }
    public required string PayloadHash { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class ProjectAlertRuleOverride
{
    public Guid ProjectId { get; set; }
    public Project? Project { get; set; }
    public Guid AlertRuleId { get; set; }
    public AlertRule? AlertRule { get; set; }
    public bool? IsEnabled { get; set; }
    public AlertSeverity? Severity { get; set; }
    public int? ThresholdMinutes { get; set; }
    public int? GracePeriodMinutes { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class AlertEvaluationRun
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public AlertEvaluationStatus Status { get; set; } = AlertEvaluationStatus.Running;
    public bool IsFullReconciliation { get; set; }
    public DateTimeOffset StartedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? CompletedAtUtc { get; set; }
    public int TriggeredCount { get; set; }
    public int ClearedCount { get; set; }
    public int UnknownCount { get; set; }
    public int NotApplicableCount { get; set; }
    public string? SafeError { get; set; }
    public ICollection<AlertEvaluationCursor> Cursors { get; set; } = new List<AlertEvaluationCursor>();
}

public sealed class AlertEvaluationCursor
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public required string SourceCode { get; set; }
    public required string ScopeKey { get; set; }
    public string? Watermark { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public Guid? LastSuccessfulRunId { get; set; }
    public AlertEvaluationRun? LastSuccessfulRun { get; set; }
}

public sealed class AlertConditionIdentity
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid AlertRuleId { get; set; }
    public AlertRule? AlertRule { get; set; }
    public Guid? ProjectId { get; set; }
    public Project? Project { get; set; }
    public AlertSourceKind SourceKind { get; set; }
    public required string SourceKey { get; set; }
    public required string ScopeKey { get; set; }
    public required string DeduplicationKey { get; set; }
    public bool IsSuppressedUntilClear { get; set; }
    public DateTimeOffset? SuppressionUntilUtc { get; set; }
    public DateTimeOffset? NextEvaluationAtUtc { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public ICollection<Alert> Episodes { get; set; } = new List<Alert>();
    public ICollection<AlertSuppression> Suppressions { get; set; } = new List<AlertSuppression>();
}

public sealed class Alert
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ConditionIdentityId { get; set; }
    public AlertConditionIdentity? ConditionIdentity { get; set; }
    public int Occurrence { get; set; } = 1;
    public AlertState State { get; set; } = AlertState.Active;
    public AlertSeverity Severity { get; set; }
    public int RuleRevision { get; set; }
    public required string Title { get; set; }
    public required string Description { get; set; }
    public DateTimeOffset FirstDetectedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset LastDetectedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? AcknowledgedAtUtc { get; set; }
    public string? AcknowledgedBy { get; set; }
    public DateTimeOffset? ResolvedAtUtc { get; set; }
    public string? ResolutionReason { get; set; }
    public ICollection<AlertEvent> Events { get; set; } = new List<AlertEvent>();
}

public sealed class AlertEvent
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid AlertId { get; set; }
    public Alert? Alert { get; set; }
    public AlertEventKind Kind { get; set; }
    public required string EventKey { get; set; }
    public required string PayloadHash { get; set; }
    public required string Actor { get; set; }
    public string? Reason { get; set; }
    public DateTimeOffset OccurredAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class AlertSuppression
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ConditionIdentityId { get; set; }
    public AlertConditionIdentity? ConditionIdentity { get; set; }
    public required string Reason { get; set; }
    public required string CreatedBy { get; set; }
    public required string IdempotencyKey { get; set; }
    public required string PayloadHash { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? ExpiresAtUtc { get; set; }
    public DateTimeOffset? EndedAtUtc { get; set; }
    public string? EndReason { get; set; }
}

public sealed class ReleaseRolloutPolicy
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ReleaseId { get; set; }
    public Release? Release { get; set; }
    public Guid EnvironmentId { get; set; }
    public EnvironmentConfiguration? Environment { get; set; }
    public DateTimeOffset TargetAtUtc { get; set; }
    public int GracePeriodMinutes { get; set; }
    public Guid? CompareAgainstEnvironmentId { get; set; }
    public EnvironmentConfiguration? CompareAgainstEnvironment { get; set; }
    public bool RequireArtifactEquality { get; set; }
    public bool IsActive { get; set; } = true;
    public string? Notes { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public ICollection<ReleaseRolloutComponent> RequiredComponents { get; set; } = new List<ReleaseRolloutComponent>();
}

public sealed class ReleaseRolloutComponent
{
    public Guid RolloutPolicyId { get; set; }
    public ReleaseRolloutPolicy? RolloutPolicy { get; set; }
    public Guid ReleaseComponentId { get; set; }
    public ReleaseComponent? ReleaseComponent { get; set; }
}
