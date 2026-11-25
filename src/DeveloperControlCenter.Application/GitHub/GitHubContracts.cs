using DeveloperControlCenter.Domain;

namespace DeveloperControlCenter.Application.GitHub;

public sealed record GitHubInstallationInput(string Name, long AppId, long InstallationId, string PrivateKeyPem);
public sealed record GitHubInstallationView(Guid Id, string Name, long AppId, long InstallationId, string? AccountLogin, GitHubConnectionState State, string? LastError, DateTimeOffset? LastTestedAtUtc, DateTimeOffset? LastSuccessfulSyncAtUtc, DateTimeOffset? RateLimitResetAtUtc, int RepositoryCount);
public sealed record GitHubRepositoryView(long GitHubId, string OwnerLogin, string Name, string FullName, bool IsPrivate, string? DefaultBranch, DateTimeOffset SyncedAtUtc, DateTimeOffset? LastSuccessfulSyncAtUtc, bool IsStale, IReadOnlyList<Guid> LocalRepositoryIds, IReadOnlyList<GitHubItemView> Items);
public sealed record GitHubItemView(GitHubItemKind Kind, string ExternalKey, string? Title, string? State, string? Sha, string? Branch, string? Url, DateTimeOffset? UpdatedAtUtc, bool IsStale);
public sealed record GitHubSyncResult(Guid InstallationId, int Repositories, int Items, DateTimeOffset CompletedAtUtc, bool IsStale, string? Message);
public sealed record GitHubSyncRunView(Guid Id, Guid InstallationId, string CorrelationId, string Mode, IReadOnlyList<long> TargetRepositoryIds, Guid? ScopeProjectId, DateTimeOffset StartedAtUtc, DateTimeOffset? CompletedAtUtc, long? DurationMilliseconds, string State, int RepositoriesDiscovered, int RepositoriesSucceeded, int RepositoriesFailed, int ItemsProcessed, int HttpRequestCount, string? SafeMessage, int RepositoriesPending = 0, int RepositoriesInProgress = 0, int RepositoriesSkipped = 0, int RepositoriesCancelled = 0, DateTimeOffset? LastProgressAtUtc = null, DateTimeOffset? RateLimitResetAtUtc = null, long? CurrentRepositoryId = null, string? CurrentOperation = null);
public sealed record GitHubSyncOperationView(long Id, long? GitHubRepositoryId, string? RepositoryName, string Operation, string HttpMethod, int RequestCount, int RetryCount, long DurationMilliseconds, string Result, int? HttpStatusCode, string? ErrorCategory, string? SafeMessage, string? GitHubRequestId, long? RateLimitLimit, long? RateLimitRemaining, DateTimeOffset? RateLimitResetAtUtc, long? RateLimitUsed, string? RateLimitResource, int? RetryAfterSeconds);
public sealed record GitHubSyncOperationPage(IReadOnlyList<GitHubSyncOperationView> Items, int Page, int PageSize, int TotalCount);
public sealed record GitHubSyncDiagnosticsSummary(Guid InstallationId, int Runs, int PartialRuns, int FailedRuns, int RepositoriesFailed, int HttpRequests, IReadOnlyDictionary<string, int> ErrorsByCategory);
public sealed record GitHubSyncStatusView(Guid InstallationId, string ConnectionState, DateTimeOffset? LastConnectionCheckAtUtc, string? LatestGlobalSyncState, DateTimeOffset? LastGlobalSyncAttemptAtUtc, DateTimeOffset? LastGlobalSyncSuccessAtUtc, string? LatestSelectiveRecoveryState, DateTimeOffset? LastSelectiveRecoveryAtUtc, int StaleRepositoryCount, bool IsRunning, DateTimeOffset? RateLimitResetAtUtc);
public sealed record GitHubRecoveryRequest(IReadOnlyList<long> GitHubRepositoryIds);
public sealed record GitHubRecoveryResult(Guid InstallationId, Guid RunId, string State, int RepositoriesRequested, int RepositoriesSucceeded, int RepositoriesFailed, int ItemsProcessed, bool HasStaleRepositories, DateTimeOffset CompletedAtUtc, string? Message);
public sealed record GitHubDiscoveryResult(Guid InstallationId, Guid RunId, string State, int RepositoriesAvailable, int RepositoriesUnavailable, DateTimeOffset CompletedAtUtc, string? Message);
public sealed record GitHubRepositoryMonitoringRequest(IReadOnlyList<long> GitHubRepositoryIds, bool IsMonitored);
public sealed record GitHubRepositoryMonitoringInput(bool IsMonitored);
public sealed record GitHubRepositoryCatalogFilter(Guid InstallationId, string? Search = null, bool? IsPrivate = null, bool? IsMonitored = null, Guid? ProjectId = null, bool? IsStale = null, bool? IsArchived = null, bool? IsAvailable = null, int Page = 1, int PageSize = 50);
public sealed record GitHubRepositoryCatalogItem(long GitHubId, string OwnerLogin, string Name, string FullName, bool IsPrivate, bool IsArchived, bool IsAvailableInInstallation, bool IsMonitored, string? DefaultBranch, string? HtmlUrl, DateTimeOffset? RemoteCreatedAtUtc, DateTimeOffset? RemoteUpdatedAtUtc, DateTimeOffset? RemotePushedAtUtc, DateTimeOffset? LastDiscoveredAtUtc, DateTimeOffset? LastSuccessfulSyncAtUtc, bool IsStale, string? LastError, int ItemCount, IReadOnlyList<Guid> LocalRepositoryIds, IReadOnlyList<Guid> LinkedProjectIds, IReadOnlyList<string> LinkedProjectNames);
public sealed record GitHubRepositoryCatalogSummary(int Available, int Monitored, int Linked, int Stale, int Archived, int Unavailable);
public sealed record GitHubRepositoryCatalogPage(IReadOnlyList<GitHubRepositoryCatalogItem> Items, int Page, int PageSize, int TotalCount, GitHubRepositoryCatalogSummary Summary);
public sealed record GitHubProjectLocalRepository(Guid Id, string Path, bool IsLinked, string? ComponentName);
public sealed record GitHubHttpAttempt(string Operation, long? GitHubRepositoryId, string HttpMethod, int? HttpStatusCode, long DurationMilliseconds, int AttemptNumber, string Result, GitHubSyncErrorCategory? ErrorCategory, string? SafeMessage, string? GitHubRequestId, long? RateLimitLimit, long? RateLimitRemaining, DateTimeOffset? RateLimitResetAtUtc, long? RateLimitUsed, string? RateLimitResource, int? RetryAfterSeconds, string? CorrelationId = null);
public sealed record GitHubRepositoryFilter(string? Search, Guid? LocalRepositoryId, GitHubItemKind? Kind, bool IncludeStale = true, Guid? InstallationId = null, long? GitHubRepositoryId = null);
public sealed record GitHubJiraLinkRequest(Guid JiraIssueId, GitHubAssociationState State);

public interface IGitHubApplicationService
{
    Task<IReadOnlyList<GitHubInstallationView>> GetInstallationsAsync(CancellationToken cancellationToken);
    Task<GitHubInstallationView> SaveInstallationAsync(GitHubInstallationInput input, CancellationToken cancellationToken);
    Task DeleteInstallationAsync(Guid id, CancellationToken cancellationToken);
    Task<GitHubInstallationView> TestInstallationAsync(Guid id, CancellationToken cancellationToken);
    Task<GitHubSyncResult> SynchronizeAsync(Guid id, CancellationToken cancellationToken);
    Task<GitHubRecoveryResult> RetryRepositoryAsync(Guid installationId, long githubRepositoryId, CancellationToken cancellationToken);
    Task<GitHubRecoveryResult> RetryRepositoriesAsync(Guid installationId, IReadOnlyList<long> githubRepositoryIds, CancellationToken cancellationToken);
    Task<GitHubRecoveryResult> RetryStaleRepositoriesAsync(Guid installationId, CancellationToken cancellationToken);
    Task<GitHubDiscoveryResult> DiscoverRepositoriesAsync(Guid installationId, CancellationToken cancellationToken);
    Task<GitHubRecoveryResult> SynchronizeMonitoredAsync(Guid installationId, CancellationToken cancellationToken);
    Task<GitHubRecoveryResult> SynchronizeProjectAsync(Guid installationId, Guid projectId, CancellationToken cancellationToken);
    Task<GitHubRecoveryResult> SynchronizeSelectedAsync(Guid installationId, IReadOnlyList<long> githubRepositoryIds, CancellationToken cancellationToken);
    Task<GitHubRepositoryCatalogPage?> GetRepositoryCatalogAsync(GitHubRepositoryCatalogFilter filter, CancellationToken cancellationToken);
    Task SetRepositoryMonitoringAsync(Guid installationId, IReadOnlyList<long> githubRepositoryIds, bool isMonitored, CancellationToken cancellationToken);
    Task<IReadOnlyList<GitHubProjectLocalRepository>> GetProjectRepositoriesAsync(Guid projectId, long githubRepositoryId, CancellationToken cancellationToken);
    Task LinkRepositoryForInstallationAsync(Guid installationId, Guid localRepositoryId, long gitHubRepositoryId, bool remove, CancellationToken cancellationToken);
    Task<GitHubSyncStatusView?> GetSyncStatusAsync(Guid installationId, CancellationToken cancellationToken);
    Task<IReadOnlyList<GitHubSyncRunView>> GetSyncRunsAsync(Guid installationId, int page, int pageSize, CancellationToken cancellationToken);
    Task<GitHubSyncRunView?> GetSyncRunAsync(Guid runId, CancellationToken cancellationToken);
    Task<GitHubSyncOperationPage?> GetSyncRunOperationsAsync(Guid runId, int page, int pageSize, string? category, CancellationToken cancellationToken);
    Task<GitHubSyncDiagnosticsSummary?> GetSyncDiagnosticsSummaryAsync(Guid installationId, CancellationToken cancellationToken);
    Task<IReadOnlyList<GitHubRepositoryView>> GetRepositoriesAsync(GitHubRepositoryFilter filter, CancellationToken cancellationToken);
    Task LinkRepositoryAsync(Guid localRepositoryId, long gitHubRepositoryId, bool remove, CancellationToken cancellationToken);
    Task<IReadOnlyList<GitHubJiraAssociation>> GetJiraAssociationsAsync(long gitHubRepositoryId, CancellationToken cancellationToken);
    Task SetJiraAssociationAsync(long gitHubRepositoryId, GitHubJiraLinkRequest request, CancellationToken cancellationToken);
}

public sealed class GitHubSyncConflictException() : Exception("Ya existe una sincronización activa para esta instalación.");
public sealed class GitHubRateLimitActiveException(DateTimeOffset resetAtUtc) : Exception("GitHub mantiene un límite activo; reintenta después del restablecimiento indicado.")
{
    public DateTimeOffset ResetAtUtc { get; } = resetAtUtc;
}

public interface IGitHubPrivateKeyStore
{
    Task StoreAsync(Guid installationId, string privateKeyPem, CancellationToken cancellationToken);
    Task<string?> ReadAsync(Guid installationId, CancellationToken cancellationToken);
    Task DeleteAsync(Guid installationId, CancellationToken cancellationToken);
}

public interface IGitHubRemoteClientFactory
{
    IGitHubRemoteClient Create(long appId, long installationId, string privateKeyPem, Action<GitHubHttpAttempt>? diagnostics = null, string? correlationId = null);
    void Invalidate(long appId, long installationId) { }
}

public interface IGitHubRemoteClient
{
    Task<IReadOnlyList<RemoteGitHubRepository>> GetInstallationRepositoriesAsync(CancellationToken cancellationToken);
    Task<IReadOnlyList<RemoteGitHubItem>> GetRepositoryItemsAsync(string owner, string repository, CancellationToken cancellationToken, long? gitHubRepositoryId = null);
}

public sealed record RemoteGitHubRepository(long Id, string Owner, string Name, string FullName, bool IsPrivate, string? DefaultBranch, DateTimeOffset? UpdatedAtUtc, bool IsArchived = false, string? HtmlUrl = null, DateTimeOffset? CreatedAtUtc = null, DateTimeOffset? PushedAtUtc = null);
public sealed record RemoteGitHubItem(GitHubItemKind Kind, string Key, string? Title, string? State, string? Sha, string? Branch, string? Url, DateTimeOffset? UpdatedAtUtc);

public sealed class GitHubRemoteException(GitHubConnectionState state, string publicMessage, DateTimeOffset? resetAt = null, Exception? innerException = null, GitHubSyncErrorCategory category = GitHubSyncErrorCategory.Unknown, int? httpStatusCode = null, string? operation = null) : Exception(publicMessage, innerException)
{
    public GitHubConnectionState State { get; } = state;
    public string PublicMessage { get; } = publicMessage;
    public DateTimeOffset? ResetAtUtc { get; } = resetAt;
    public GitHubSyncErrorCategory Category { get; } = category;
    public int? HttpStatusCode { get; } = httpStatusCode;
    public string? Operation { get; } = operation;
}
