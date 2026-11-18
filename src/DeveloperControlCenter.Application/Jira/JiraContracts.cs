using DeveloperControlCenter.Domain;

namespace DeveloperControlCenter.Application.Jira;

public sealed record JiraConnectionInput(string Name, string SiteUrl, JiraAuthenticationMode AuthenticationMode, string? CloudId, string? AccountEmail, string ApiToken);
public sealed record JiraConnectionView(Guid Id, string Name, string SiteUrl, JiraAuthenticationMode AuthenticationMode, string? CloudId, string? AccountEmail, string? AccountId, string? DisplayName, JiraConnectionState State, string? LastError, DateTimeOffset? LastTestedAtUtc, DateTimeOffset? LastSuccessfulSyncAtUtc, DateTimeOffset? LastFullSyncAtUtc);
public sealed record JiraProjectView(Guid Id, Guid JiraInstanceId, string ExternalProjectId, string ProjectKey, string Name, bool IsLinkedToLocalProject);
public sealed record JiraIssueFilter(Guid? JiraInstanceId, Guid? ProjectId, Guid? RepositoryId, Guid? WorkSessionId, string? Search, string? Status, bool IncludeStale = true);
public sealed record JiraIssueView(Guid Id, Guid JiraInstanceId, string ExternalIssueId, string IssueKey, string Summary, string? DescriptionText, string? StatusName, string? IssueTypeName, string? ProjectKey, string? ProjectName, string? AssigneeDisplayName, string? ReporterDisplayName, DateTimeOffset? JiraUpdatedAtUtc, DateTimeOffset SyncedAtUtc, bool IsStale, IReadOnlyList<Guid> ProjectIds, IReadOnlyList<Guid> RepositoryIds, IReadOnlyList<Guid> WorkSessionIds);
public sealed record JiraSyncResult(Guid JiraInstanceId, string Mode, int IssuesRead, int ProjectsRead, DateTimeOffset CompletedAtUtc, bool IsStale, string? Message);
public sealed record JiraIssueAssociation(Guid? ProjectId, Guid? RepositoryId, Guid? WorkSessionId, bool Remove = false);

public interface IJiraApplicationService
{
    Task<IReadOnlyList<JiraConnectionView>> GetConnectionsAsync(CancellationToken cancellationToken);
    Task<JiraConnectionView> SaveConnectionAsync(JiraConnectionInput input, CancellationToken cancellationToken);
    Task DeleteConnectionAsync(Guid id, CancellationToken cancellationToken);
    Task<JiraConnectionView> TestConnectionAsync(Guid id, CancellationToken cancellationToken);
    Task<JiraSyncResult> SynchronizeAsync(Guid id, bool fullReconciliation, CancellationToken cancellationToken);
    Task<IReadOnlyList<JiraProjectView>> GetProjectsAsync(Guid? localProjectId, CancellationToken cancellationToken);
    Task<JiraProjectView> LinkProjectAsync(Guid localProjectId, Guid jiraProjectId, bool remove, CancellationToken cancellationToken);
    Task<IReadOnlyList<JiraIssueView>> GetIssuesAsync(JiraIssueFilter filter, CancellationToken cancellationToken);
    Task<JiraIssueView?> GetIssueAsync(Guid id, CancellationToken cancellationToken);
    Task<JiraIssueView> LinkIssueAsync(Guid id, JiraIssueAssociation association, CancellationToken cancellationToken);
    Task<JiraIssueView> ImportIssueAsync(Guid jiraInstanceId, string issueKey, CancellationToken cancellationToken);
}

public interface IJiraCredentialStore
{
    Task StoreAsync(Guid connectionId, string token, CancellationToken cancellationToken);
    Task<string?> ReadAsync(Guid connectionId, CancellationToken cancellationToken);
    Task DeleteAsync(Guid connectionId, CancellationToken cancellationToken);
}

public interface IJiraDataStore
{
    Task<JiraInstance?> GetConnectionAsync(Guid id, CancellationToken cancellationToken);
    Task<IReadOnlyList<JiraInstance>> GetConnectionsAsync(CancellationToken cancellationToken);
    Task SaveConnectionAsync(JiraInstance instance, CancellationToken cancellationToken);
    Task DeleteConnectionAsync(Guid id, CancellationToken cancellationToken);
    Task<IReadOnlyList<JiraProject>> GetProjectsAsync(Guid? localProjectId, CancellationToken cancellationToken);
    Task<IReadOnlyList<JiraIssue>> GetIssuesAsync(JiraIssueFilter filter, CancellationToken cancellationToken);
    Task<JiraIssue?> GetIssueAsync(Guid id, CancellationToken cancellationToken);
    Task<IReadOnlyList<string>> GetManuallyLinkedIssueKeysAsync(Guid instanceId, int maximumKeys, CancellationToken cancellationToken);
    Task<int> UpsertProjectsAsync(Guid instanceId, IReadOnlyCollection<JiraRemoteProject> projects, DateTimeOffset syncedAtUtc, CancellationToken cancellationToken);
    Task<int> UpsertIssuesAsync(Guid instanceId, IReadOnlyCollection<JiraRemoteIssue> issues, string? currentAccountId, DateTimeOffset syncedAtUtc, CancellationToken cancellationToken);
    Task MarkUnseenIssuesStaleAsync(Guid instanceId, IReadOnlyCollection<string> seenExternalIds, DateTimeOffset observedAtUtc, CancellationToken cancellationToken);
    Task SetIssueAssociationAsync(Guid issueId, JiraIssueAssociation association, CancellationToken cancellationToken);
    Task SetProjectAssociationAsync(Guid localProjectId, Guid jiraProjectId, bool remove, CancellationToken cancellationToken);
}

public interface IJiraRemoteClientFactory
{
    IJiraRemoteClient Create(JiraInstance instance, string apiToken);
}

public interface IJiraRemoteClient
{
    Task<JiraCurrentUser> GetCurrentUserAsync(CancellationToken cancellationToken);
    Task<JiraIssuePage> SearchIssuesAsync(string jql, IReadOnlyList<string> fields, int pageSize, string? nextPageToken, CancellationToken cancellationToken);
    Task<JiraRemoteIssue> GetIssueAsync(string issueIdOrKey, CancellationToken cancellationToken);
    Task<JiraProjectPage> SearchProjectsAsync(int startAt, int pageSize, CancellationToken cancellationToken);
}

public sealed record JiraCurrentUser(string AccountId, string DisplayName);
public sealed record JiraRemoteProject(string ExternalProjectId, string ProjectKey, string Name);
public sealed record JiraRemoteIssue(string ExternalIssueId, string IssueKey, string Summary, string? DescriptionText, string? StatusName, string? IssueTypeName, string? ExternalProjectId, string? ProjectKey, string? AssigneeAccountId, string? AssigneeDisplayName, string? ReporterAccountId, string? ReporterDisplayName, DateTimeOffset? CreatedAtUtc, DateTimeOffset? UpdatedAtUtc);
public sealed record JiraIssuePage(IReadOnlyList<JiraRemoteIssue> Issues, string? NextPageToken);
public sealed record JiraProjectPage(IReadOnlyList<JiraRemoteProject> Projects, int StartAt, int MaxResults, int Total);

public sealed class JiraRemoteException(JiraConnectionState state, string publicMessage, TimeSpan? retryAfter = null, Exception? innerException = null) : Exception(publicMessage, innerException)
{
    public JiraConnectionState State { get; } = state;
    public string PublicMessage { get; } = publicMessage;
    public TimeSpan? RetryAfter { get; } = retryAfter;
}
