namespace DeveloperControlCenter.Domain;

public enum JiraAuthenticationMode
{
    PersonalApiTokenBasic,
    ScopedUserApiTokenBasic,
    ScopedServiceAccountBearer
}

public enum JiraConnectionState
{
    NotTested,
    Connected,
    InvalidCredentials,
    InsufficientPermissions,
    Offline,
    RedirectBlocked,
    RateLimited,
    Error
}

public sealed class JiraInstance
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public required string Name { get; set; }
    public required string SiteUrl { get; set; }
    public JiraAuthenticationMode AuthenticationMode { get; set; }
    public string? CloudId { get; set; }
    public string? AccountEmail { get; set; }
    public string? JiraAccountId { get; set; }
    public string? JiraDisplayName { get; set; }
    public JiraConnectionState State { get; set; } = JiraConnectionState.NotTested;
    public string? LastError { get; set; }
    public DateTimeOffset? LastTestedAtUtc { get; set; }
    public DateTimeOffset? LastSuccessfulSyncAtUtc { get; set; }
    public DateTimeOffset? LastFullSyncAtUtc { get; set; }
    public DateTimeOffset? NextSyncAtUtc { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public ICollection<JiraProject> Projects { get; set; } = new List<JiraProject>();
    public ICollection<JiraIssue> Issues { get; set; } = new List<JiraIssue>();
}

public sealed class JiraProject
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid JiraInstanceId { get; set; }
    public JiraInstance? JiraInstance { get; set; }
    public required string ExternalProjectId { get; set; }
    public required string ProjectKey { get; set; }
    public required string Name { get; set; }
    public DateTimeOffset SyncedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public ICollection<ProjectJiraProject> LocalProjectLinks { get; set; } = new List<ProjectJiraProject>();
}

public sealed class JiraIssue
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid JiraInstanceId { get; set; }
    public JiraInstance? JiraInstance { get; set; }
    public Guid? JiraProjectId { get; set; }
    public JiraProject? JiraProject { get; set; }
    public required string ExternalIssueId { get; set; }
    public required string IssueKey { get; set; }
    public required string Summary { get; set; }
    public string? DescriptionText { get; set; }
    public string? StatusName { get; set; }
    public string? IssueTypeName { get; set; }
    public string? AssigneeAccountId { get; set; }
    public string? AssigneeDisplayName { get; set; }
    public string? ReporterAccountId { get; set; }
    public string? ReporterDisplayName { get; set; }
    public DateTimeOffset? CreatedAtUtc { get; set; }
    public DateTimeOffset? JiraUpdatedAtUtc { get; set; }
    public DateTimeOffset SyncedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? LastObservedAtUtc { get; set; }
    public bool IsStale { get; set; }
    public bool IsAssignedToCurrentUser { get; set; }
    public bool IsReportedByCurrentUser { get; set; }
    public ICollection<ProjectJiraIssue> ProjectLinks { get; set; } = new List<ProjectJiraIssue>();
    public ICollection<RepositoryJiraIssue> RepositoryLinks { get; set; } = new List<RepositoryJiraIssue>();
    public ICollection<WorkSessionJiraIssue> WorkSessionLinks { get; set; } = new List<WorkSessionJiraIssue>();
}

public sealed class ProjectJiraProject
{
    public Guid ProjectId { get; set; }
    public Project? Project { get; set; }
    public Guid JiraProjectId { get; set; }
    public JiraProject? JiraProject { get; set; }
}

public sealed class ProjectJiraIssue
{
    public Guid ProjectId { get; set; }
    public Project? Project { get; set; }
    public Guid JiraIssueId { get; set; }
    public JiraIssue? JiraIssue { get; set; }
    public DateTimeOffset LinkedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class RepositoryJiraIssue
{
    public Guid RepositoryId { get; set; }
    public Repository? Repository { get; set; }
    public Guid JiraIssueId { get; set; }
    public JiraIssue? JiraIssue { get; set; }
    public DateTimeOffset LinkedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public sealed class WorkSessionJiraIssue
{
    public Guid WorkSessionId { get; set; }
    public WorkSession? WorkSession { get; set; }
    public Guid JiraIssueId { get; set; }
    public JiraIssue? JiraIssue { get; set; }
    public DateTimeOffset LinkedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}
