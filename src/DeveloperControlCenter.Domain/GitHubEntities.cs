namespace DeveloperControlCenter.Domain;

public sealed class RepositoryRemote
{
    public Guid RepositoryId { get; set; }
    public Repository? Repository { get; set; }
    public required string Name { get; set; }
    public required string Url { get; set; }
    public bool IsFetch { get; set; } = true;
    public bool IsPush { get; set; }
}

public enum GitHubConnectionState { NotTested, Connected, InvalidCredentials, InsufficientPermissions, Offline, RateLimited, Error }
public enum GitHubAssociationState { Suggested, Confirmed, Dismissed }
public enum GitHubSyncRunState { Running, Succeeded, PartialSuccess, Failed, Cancelled, Interrupted }
public enum GitHubSyncJobState { Queued, Running, CancelRequested, Succeeded, PartialSuccess, Failed, Cancelled, Interrupted }
public enum GitHubSyncRunMode { Full, SelectedRepositories, StaleRepositories, Discovery, Monitored, Project }
public enum GitHubSyncErrorCategory { AuthenticationFailed, PermissionDenied, PrimaryRateLimit, SecondaryRateLimit, NotFoundOrInaccessible, EmptyRepository, ValidationError, RemoteServiceError, NetworkError, Timeout, Cancelled, PersistenceError, Unknown }

public sealed class GitHubInstallation
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public required string Name { get; set; }
    public long AppId { get; set; }
    public long InstallationId { get; set; }
    public string? AccountLogin { get; set; }
    public GitHubConnectionState State { get; set; }
    public string? LastError { get; set; }
    public DateTimeOffset? LastTestedAtUtc { get; set; }
    public DateTimeOffset? LastSuccessfulSyncAtUtc { get; set; }
    public DateTimeOffset? LastFullSyncAtUtc { get; set; }
    public DateTimeOffset? RateLimitResetAtUtc { get; set; }
    public ICollection<GitHubRepository> Repositories { get; set; } = new List<GitHubRepository>();
}

public sealed class GitHubRepository
{
    public long GitHubId { get; set; }
    public Guid InstallationId { get; set; }
    public GitHubInstallation? Installation { get; set; }
    public required string OwnerLogin { get; set; }
    public required string Name { get; set; }
    public required string FullName { get; set; }
    public string? DefaultBranch { get; set; }
    public bool IsPrivate { get; set; }
    public bool IsArchived { get; set; }
    public bool IsAvailableInInstallation { get; set; } = true;
    public bool IsMonitored { get; set; }
    public string? HtmlUrl { get; set; }
    public DateTimeOffset? RemoteCreatedAtUtc { get; set; }
    public DateTimeOffset? RemoteUpdatedAtUtc { get; set; }
    public DateTimeOffset? RemotePushedAtUtc { get; set; }
    public DateTimeOffset? LastDiscoveredAtUtc { get; set; }
    public DateTimeOffset SyncedAtUtc { get; set; }
    public DateTimeOffset? LastSuccessfulSyncAtUtc { get; set; }
    public DateTimeOffset? LastErrorAtUtc { get; set; }
    public string? LastError { get; set; }
    public ICollection<RepositoryGitHubLink> LocalLinks { get; set; } = new List<RepositoryGitHubLink>();
    public ICollection<GitHubItem> Items { get; set; } = new List<GitHubItem>();
}

public sealed class RepositoryGitHubLink
{
    public Guid RepositoryId { get; set; }
    public Repository? Repository { get; set; }
    public long GitHubRepositoryId { get; set; }
    public GitHubRepository? GitHubRepository { get; set; }
    public bool IsManuallyConfirmed { get; set; }
    public DateTimeOffset LinkedAtUtc { get; set; }
}

public enum GitHubItemKind { Branch, Commit, PullRequest, Review, CommitStatus, CheckRun, WorkflowRun }

public sealed class GitHubItem
{
    public long Id { get; set; }
    public long GitHubRepositoryId { get; set; }
    public GitHubRepository? GitHubRepository { get; set; }
    public GitHubItemKind Kind { get; set; }
    public required string ExternalKey { get; set; }
    public string? Title { get; set; }
    public string? State { get; set; }
    public string? Sha { get; set; }
    public string? Branch { get; set; }
    public string? Url { get; set; }
    public DateTimeOffset? RemoteUpdatedAtUtc { get; set; }
    public DateTimeOffset SyncedAtUtc { get; set; }
    public bool IsStale { get; set; }
}

public sealed class GitHubSyncRun
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid InstallationId { get; set; }
    public GitHubInstallation? Installation { get; set; }
    public required string CorrelationId { get; set; }
    public GitHubSyncRunMode Mode { get; set; } = GitHubSyncRunMode.Full;
    public string? TargetRepositoryIdsJson { get; set; }
    public Guid? ScopeProjectId { get; set; }
    public DateTimeOffset StartedAtUtc { get; set; }
    public DateTimeOffset? CompletedAtUtc { get; set; }
    public long? DurationMilliseconds { get; set; }
    public GitHubSyncRunState State { get; set; } = GitHubSyncRunState.Running;
    public int RepositoriesDiscovered { get; set; }
    public int RepositoriesPending { get; set; }
    public int RepositoriesInProgress { get; set; }
    public int RepositoriesSucceeded { get; set; }
    public int RepositoriesFailed { get; set; }
    public int RepositoriesSkipped { get; set; }
    public int RepositoriesCancelled { get; set; }
    public DateTimeOffset? LastProgressAtUtc { get; set; }
    public DateTimeOffset? RateLimitResetAtUtc { get; set; }
    public long? CurrentRepositoryId { get; set; }
    public string? CurrentOperation { get; set; }
    public int ItemsProcessed { get; set; }
    public int HttpRequestCount { get; set; }
    public string? SafeMessage { get; set; }
    public ICollection<GitHubSyncOperationResult> Operations { get; set; } = new List<GitHubSyncOperationResult>();
}

/// <summary>Durable admission record for a local GitHub synchronization request.</summary>
public sealed class GitHubSyncJob
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid InstallationId { get; set; }
    public required string Mode { get; set; }
    public required string ScopeJson { get; set; }
    public required string IdempotencyKey { get; set; }
    public required string PayloadHash { get; set; }
    public DateTimeOffset RequestedAtUtc { get; set; }
    public DateTimeOffset? StartedAtUtc { get; set; }
    public DateTimeOffset? CompletedAtUtc { get; set; }
    public DateTimeOffset? CancellationRequestedAtUtc { get; set; }
    public GitHubSyncJobState State { get; set; } = GitHubSyncJobState.Queued;
    public Guid? RunId { get; set; }
    public int RepositoriesDiscovered { get; set; }
    public int RepositoriesPending { get; set; }
    public int RepositoriesInProgress { get; set; }
    public int RepositoriesSucceeded { get; set; }
    public int RepositoriesFailed { get; set; }
    public int RepositoriesSkipped { get; set; }
    public int RepositoriesCancelled { get; set; }
    public int HttpRequestCount { get; set; }
    public int ItemsProcessed { get; set; }
    public DateTimeOffset? LastProgressAtUtc { get; set; }
    public DateTimeOffset? RateLimitResetAtUtc { get; set; }
    public long? CurrentRepositoryId { get; set; }
    public string? CurrentOperation { get; set; }
    public string? FailureKind { get; set; }
    public string? SafeMessage { get; set; }
}

public sealed class GitHubSyncOperationResult
{
    public long Id { get; set; }
    public Guid RunId { get; set; }
    public GitHubSyncRun? Run { get; set; }
    public long? GitHubRepositoryId { get; set; }
    public required string Operation { get; set; }
    public required string HttpMethod { get; set; }
    public int RequestCount { get; set; }
    public int RetryCount { get; set; }
    public long DurationMilliseconds { get; set; }
    public string Result { get; set; } = "Succeeded";
    public int? HttpStatusCode { get; set; }
    public GitHubSyncErrorCategory? ErrorCategory { get; set; }
    public string? SafeMessage { get; set; }
    public string? GitHubRequestId { get; set; }
    public long? RateLimitLimit { get; set; }
    public long? RateLimitRemaining { get; set; }
    public DateTimeOffset? RateLimitResetAtUtc { get; set; }
    public long? RateLimitUsed { get; set; }
    public string? RateLimitResource { get; set; }
    public int? RetryAfterSeconds { get; set; }
}

public sealed class GitHubJiraAssociation
{
    public long Id { get; set; }
    public Guid JiraIssueId { get; set; }
    public JiraIssue? JiraIssue { get; set; }
    public long GitHubRepositoryId { get; set; }
    public GitHubRepository? GitHubRepository { get; set; }
    public required string JiraKey { get; set; }
    public GitHubAssociationState State { get; set; }
    public required string Evidence { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
}
