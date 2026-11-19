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
    public DateTimeOffset? RemoteUpdatedAtUtc { get; set; }
    public DateTimeOffset SyncedAtUtc { get; set; }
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
