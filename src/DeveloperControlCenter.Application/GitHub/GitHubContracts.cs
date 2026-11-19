using DeveloperControlCenter.Domain;

namespace DeveloperControlCenter.Application.GitHub;

public sealed record GitHubInstallationInput(string Name, long AppId, long InstallationId, string PrivateKeyPem);
public sealed record GitHubInstallationView(Guid Id, string Name, long AppId, long InstallationId, string? AccountLogin, GitHubConnectionState State, string? LastError, DateTimeOffset? LastTestedAtUtc, DateTimeOffset? LastSuccessfulSyncAtUtc, DateTimeOffset? RateLimitResetAtUtc, int RepositoryCount);
public sealed record GitHubRepositoryView(long GitHubId, string OwnerLogin, string Name, string FullName, bool IsPrivate, string? DefaultBranch, DateTimeOffset SyncedAtUtc, bool IsStale, IReadOnlyList<Guid> LocalRepositoryIds, IReadOnlyList<GitHubItemView> Items);
public sealed record GitHubItemView(GitHubItemKind Kind, string ExternalKey, string? Title, string? State, string? Sha, string? Branch, string? Url, DateTimeOffset? UpdatedAtUtc, bool IsStale);
public sealed record GitHubSyncResult(Guid InstallationId, int Repositories, int Items, DateTimeOffset CompletedAtUtc, bool IsStale, string? Message);
public sealed record GitHubRepositoryFilter(string? Search, Guid? LocalRepositoryId, GitHubItemKind? Kind, bool IncludeStale = true);
public sealed record GitHubJiraLinkRequest(Guid JiraIssueId, GitHubAssociationState State);

public interface IGitHubApplicationService
{
    Task<IReadOnlyList<GitHubInstallationView>> GetInstallationsAsync(CancellationToken cancellationToken);
    Task<GitHubInstallationView> SaveInstallationAsync(GitHubInstallationInput input, CancellationToken cancellationToken);
    Task DeleteInstallationAsync(Guid id, CancellationToken cancellationToken);
    Task<GitHubInstallationView> TestInstallationAsync(Guid id, CancellationToken cancellationToken);
    Task<GitHubSyncResult> SynchronizeAsync(Guid id, CancellationToken cancellationToken);
    Task<IReadOnlyList<GitHubRepositoryView>> GetRepositoriesAsync(GitHubRepositoryFilter filter, CancellationToken cancellationToken);
    Task LinkRepositoryAsync(Guid localRepositoryId, long gitHubRepositoryId, bool remove, CancellationToken cancellationToken);
    Task<IReadOnlyList<GitHubJiraAssociation>> GetJiraAssociationsAsync(long gitHubRepositoryId, CancellationToken cancellationToken);
    Task SetJiraAssociationAsync(long gitHubRepositoryId, GitHubJiraLinkRequest request, CancellationToken cancellationToken);
}

public interface IGitHubPrivateKeyStore
{
    Task StoreAsync(Guid installationId, string privateKeyPem, CancellationToken cancellationToken);
    Task<string?> ReadAsync(Guid installationId, CancellationToken cancellationToken);
    Task DeleteAsync(Guid installationId, CancellationToken cancellationToken);
}

public interface IGitHubRemoteClientFactory
{
    IGitHubRemoteClient Create(long appId, long installationId, string privateKeyPem);
    void Invalidate(long appId, long installationId) { }
}

public interface IGitHubRemoteClient
{
    Task<IReadOnlyList<RemoteGitHubRepository>> GetInstallationRepositoriesAsync(CancellationToken cancellationToken);
    Task<IReadOnlyList<RemoteGitHubItem>> GetRepositoryItemsAsync(string owner, string repository, CancellationToken cancellationToken);
}

public sealed record RemoteGitHubRepository(long Id, string Owner, string Name, string FullName, bool IsPrivate, string? DefaultBranch, DateTimeOffset? UpdatedAtUtc);
public sealed record RemoteGitHubItem(GitHubItemKind Kind, string Key, string? Title, string? State, string? Sha, string? Branch, string? Url, DateTimeOffset? UpdatedAtUtc);

public sealed class GitHubRemoteException(GitHubConnectionState state, string publicMessage, DateTimeOffset? resetAt = null, Exception? innerException = null) : Exception(publicMessage, innerException)
{
    public GitHubConnectionState State { get; } = state;
    public string PublicMessage { get; } = publicMessage;
    public DateTimeOffset? ResetAtUtc { get; } = resetAt;
}
