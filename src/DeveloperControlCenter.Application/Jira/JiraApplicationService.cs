using System.Text.RegularExpressions;
using DeveloperControlCenter.Domain;

namespace DeveloperControlCenter.Application.Jira;

public sealed partial class JiraApplicationService(IJiraDataStore data, IJiraCredentialStore credentials, IJiraRemoteClientFactory clients, TimeProvider timeProvider) : IJiraApplicationService
{
    private static readonly string[] IssueFields = ["summary", "description", "status", "issuetype", "project", "assignee", "reporter", "created", "updated"];
    private static readonly TimeSpan IncrementalOverlap = TimeSpan.FromMinutes(10);
    private const int PageSize = 100;

    public async Task<IReadOnlyList<JiraConnectionView>> GetConnectionsAsync(CancellationToken cancellationToken) => (await data.GetConnectionsAsync(cancellationToken)).Select(ToView).ToArray();

    public async Task<JiraConnectionView> SaveConnectionAsync(JiraConnectionInput input, CancellationToken cancellationToken)
    {
        Validate(input);
        var normalizedSite = NormalizeSiteUrl(input.SiteUrl);
        var existing = (await data.GetConnectionsAsync(cancellationToken)).FirstOrDefault(x => string.Equals(x.SiteUrl, normalizedSite, StringComparison.OrdinalIgnoreCase) && x.AuthenticationMode == input.AuthenticationMode && x.CloudId == input.CloudId?.Trim());
        var instance = existing ?? new JiraInstance { Name = "", SiteUrl = "", AuthenticationMode = input.AuthenticationMode };
        instance.Name = input.Name.Trim(); instance.SiteUrl = normalizedSite; instance.AuthenticationMode = input.AuthenticationMode;
        instance.CloudId = input.CloudId?.Trim(); instance.AccountEmail = input.AccountEmail?.Trim(); instance.UpdatedAtUtc = timeProvider.GetUtcNow();
        await data.SaveConnectionAsync(instance, cancellationToken);
        await credentials.StoreAsync(instance.Id, input.ApiToken, cancellationToken);
        return ToView(instance);
    }

    public async Task DeleteConnectionAsync(Guid id, CancellationToken cancellationToken)
    {
        await credentials.DeleteAsync(id, cancellationToken);
        await data.DeleteConnectionAsync(id, cancellationToken);
    }

    public async Task<JiraConnectionView> TestConnectionAsync(Guid id, CancellationToken cancellationToken)
    {
        var instance = await RequireConnection(id, cancellationToken);
        try
        {
            var token = await RequireToken(id, cancellationToken);
            var user = await clients.Create(instance, token).GetCurrentUserAsync(cancellationToken);
            instance.JiraAccountId = user.AccountId; instance.JiraDisplayName = user.DisplayName;
            instance.State = JiraConnectionState.Connected; instance.LastError = null; instance.LastTestedAtUtc = timeProvider.GetUtcNow(); instance.NextSyncAtUtc = timeProvider.GetUtcNow().AddMinutes(15);
        }
        catch (JiraRemoteException ex)
        {
            SetConnectionError(instance, ex);
            instance.NextSyncAtUtc = ex.State is JiraConnectionState.Offline or JiraConnectionState.RateLimited or JiraConnectionState.Error
                ? timeProvider.GetUtcNow().Add(ex.RetryAfter ?? TimeSpan.FromMinutes(5))
                : null;
        }
        catch (InvalidOperationException ex) { instance.State = JiraConnectionState.InvalidCredentials; instance.LastError = ex.Message; instance.LastTestedAtUtc = timeProvider.GetUtcNow(); }
        await data.SaveConnectionAsync(instance, cancellationToken);
        return ToView(instance);
    }

    public async Task<JiraSyncResult> SynchronizeAsync(Guid id, bool fullReconciliation, CancellationToken cancellationToken)
    {
        var instance = await RequireConnection(id, cancellationToken);
        var now = timeProvider.GetUtcNow();
        try
        {
            var token = await RequireToken(id, cancellationToken);
            var client = clients.Create(instance, token);
            var user = await client.GetCurrentUserAsync(cancellationToken);
            instance.JiraAccountId = user.AccountId; instance.JiraDisplayName = user.DisplayName;
            var projectCount = await SyncProjects(client, id, now, cancellationToken);
            var keys = await data.GetManuallyLinkedIssueKeysAsync(id, 5000, cancellationToken);
            var jql = BuildJql(instance, keys, fullReconciliation, now);
            var seenIds = new HashSet<string>(StringComparer.Ordinal);
            var seenTokens = new HashSet<string>(StringComparer.Ordinal);
            var issueCount = 0;
            string? pageToken = null;
            do
            {
                cancellationToken.ThrowIfCancellationRequested();
                var page = await client.SearchIssuesAsync(jql, IssueFields, PageSize, pageToken, cancellationToken);
                issueCount += await data.UpsertIssuesAsync(id, page.Issues, user.AccountId, now, cancellationToken);
                foreach (var issue in page.Issues) seenIds.Add(issue.ExternalIssueId);
                pageToken = page.NextPageToken;
                if (pageToken is not null && !seenTokens.Add(pageToken)) throw new JiraRemoteException(JiraConnectionState.Error, "Jira returned a repeated pagination token; synchronization stopped safely.");
            } while (pageToken is not null);

            if (fullReconciliation) await data.MarkUnseenIssuesStaleAsync(id, seenIds, now, cancellationToken);
            instance.State = JiraConnectionState.Connected; instance.LastError = null; instance.LastTestedAtUtc = now; instance.LastSuccessfulSyncAtUtc = now;
            if (fullReconciliation) instance.LastFullSyncAtUtc = now;
            instance.NextSyncAtUtc = now.AddMinutes(15); instance.UpdatedAtUtc = now;
            await data.SaveConnectionAsync(instance, cancellationToken);
            return new JiraSyncResult(id, fullReconciliation ? "Full" : "Incremental", issueCount, projectCount, now, false, null);
        }
        catch (OperationCanceledException) { throw; }
        catch (JiraRemoteException ex)
        {
            SetConnectionError(instance, ex); instance.NextSyncAtUtc = now.Add(ex.RetryAfter ?? TimeSpan.FromMinutes(5)); await data.SaveConnectionAsync(instance, cancellationToken);
            return new JiraSyncResult(id, fullReconciliation ? "Full" : "Incremental", 0, 0, now, true, ex.PublicMessage);
        }
        catch (HttpRequestException)
        {
            instance.State = JiraConnectionState.Offline; instance.LastError = "Jira is unreachable. Cached issues remain available and may be out of date."; instance.NextSyncAtUtc = now.AddMinutes(5); await data.SaveConnectionAsync(instance, cancellationToken);
            return new JiraSyncResult(id, fullReconciliation ? "Full" : "Incremental", 0, 0, now, true, instance.LastError);
        }
        catch (InvalidOperationException ex)
        {
            instance.State = JiraConnectionState.InvalidCredentials; instance.LastError = ex.Message; instance.NextSyncAtUtc = now.AddHours(1); await data.SaveConnectionAsync(instance, cancellationToken);
            return new JiraSyncResult(id, fullReconciliation ? "Full" : "Incremental", 0, 0, now, true, instance.LastError);
        }
    }

    public async Task<IReadOnlyList<JiraProjectView>> GetProjectsAsync(Guid? localProjectId, CancellationToken cancellationToken) =>
        (await data.GetProjectsAsync(localProjectId, cancellationToken)).Select(x => new JiraProjectView(x.Id, x.JiraInstanceId, x.ExternalProjectId, x.ProjectKey, x.Name, x.LocalProjectLinks.Count > 0)).ToArray();

    public async Task<JiraProjectView> LinkProjectAsync(Guid localProjectId, Guid jiraProjectId, bool remove, CancellationToken cancellationToken)
    {
        await data.SetProjectAssociationAsync(localProjectId, jiraProjectId, remove, cancellationToken);
        var project = (await data.GetProjectsAsync(null, cancellationToken)).SingleOrDefault(x => x.Id == jiraProjectId) ?? throw new KeyNotFoundException("Jira project was not found.");
        return new JiraProjectView(project.Id, project.JiraInstanceId, project.ExternalProjectId, project.ProjectKey, project.Name, project.LocalProjectLinks.Any(x => x.ProjectId == localProjectId));
    }

    public async Task<IReadOnlyList<JiraIssueView>> GetIssuesAsync(JiraIssueFilter filter, CancellationToken cancellationToken) =>
        (await data.GetIssuesAsync(filter, cancellationToken)).Select(ToView).ToArray();

    public async Task<JiraIssueView?> GetIssueAsync(Guid id, CancellationToken cancellationToken)
    {
        var issue = await data.GetIssueAsync(id, cancellationToken);
        return issue is null ? null : ToView(issue);
    }

    public async Task<JiraIssueView> LinkIssueAsync(Guid id, JiraIssueAssociation association, CancellationToken cancellationToken)
    {
        var issue = await data.GetIssueAsync(id, cancellationToken) ?? throw new KeyNotFoundException("The Jira issue is not in the local cache.");
        var targetCount = (association.ProjectId.HasValue ? 1 : 0) + (association.RepositoryId.HasValue ? 1 : 0) + (association.WorkSessionId.HasValue ? 1 : 0);
        if (targetCount != 1) throw new ArgumentException("Select exactly one local project, repository, or work session.");
        await data.SetIssueAssociationAsync(id, association, cancellationToken);
        return ToView(await data.GetIssueAsync(id, cancellationToken) ?? issue);
    }

    public async Task<JiraIssueView> ImportIssueAsync(Guid jiraInstanceId, string issueKey, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(issueKey) || !IssueKeyPattern().IsMatch(issueKey.Trim())) throw new ArgumentException("Enter a valid Jira issue key.");
        var instance = await RequireConnection(jiraInstanceId, cancellationToken);
        var token = await RequireToken(jiraInstanceId, cancellationToken);
        var client = clients.Create(instance, token);
        var user = await client.GetCurrentUserAsync(cancellationToken);
        var remoteIssue = await client.GetIssueAsync(issueKey.Trim(), cancellationToken);
        var now = timeProvider.GetUtcNow();
        await SyncProjects(client, jiraInstanceId, now, cancellationToken);
        await data.UpsertIssuesAsync(jiraInstanceId, [remoteIssue], user.AccountId, now, cancellationToken);
        var cached = (await data.GetIssuesAsync(new JiraIssueFilter(jiraInstanceId, null, null, null, remoteIssue.IssueKey, null), cancellationToken)).FirstOrDefault(x => x.ExternalIssueId == remoteIssue.ExternalIssueId);
        return cached is null ? throw new InvalidOperationException("Jira returned an issue that could not be stored.") : ToView(cached);
    }

    public static string BuildJql(JiraInstance instance, IReadOnlyList<string> manuallyLinkedKeys, bool full, DateTimeOffset now)
    {
        var ownerCriteria = "(assignee = currentUser() OR reporter = currentUser())";
        var validKeys = manuallyLinkedKeys.Where(x => IssueKeyPattern().IsMatch(x)).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        var manualCriteria = validKeys.Length == 0 ? null : $"key in ({string.Join(", ", validKeys)})";
        var criteria = manualCriteria is null ? ownerCriteria : $"{ownerCriteria} OR {manualCriteria}";
        if (!full && instance.LastSuccessfulSyncAtUtc is { } lastSync)
        {
            var since = lastSync.Subtract(IncrementalOverlap).ToUniversalTime().ToString("yyyy-MM-dd HH:mm", System.Globalization.CultureInfo.InvariantCulture);
            criteria = $"updated >= \"{since}\" AND ({criteria})";
        }
        return $"({criteria}) ORDER BY updated ASC, key ASC";
    }

    private async Task<int> SyncProjects(IJiraRemoteClient client, Guid instanceId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var read = 0; var offset = 0;
        while (true)
        {
            var page = await client.SearchProjectsAsync(offset, PageSize, cancellationToken);
            read += await data.UpsertProjectsAsync(instanceId, page.Projects, now, cancellationToken);
            offset = page.StartAt + page.Projects.Count;
            if (page.Projects.Count == 0 || offset >= page.Total || offset == page.StartAt) break;
        }
        return read;
    }

    private async Task<JiraInstance> RequireConnection(Guid id, CancellationToken cancellationToken) => await data.GetConnectionAsync(id, cancellationToken) ?? throw new KeyNotFoundException("Jira connection was not found.");
    private async Task<string> RequireToken(Guid id, CancellationToken cancellationToken) => await credentials.ReadAsync(id, cancellationToken) ?? throw new InvalidOperationException("Jira credentials are not configured. Add the API token using the connection form.");
    private void SetConnectionError(JiraInstance instance, JiraRemoteException ex) { instance.State = ex.State; instance.LastError = ex.PublicMessage; instance.LastTestedAtUtc = timeProvider.GetUtcNow(); }
    private static JiraConnectionView ToView(JiraInstance x) => new(x.Id, x.Name, x.SiteUrl, x.AuthenticationMode, x.CloudId, x.AccountEmail, x.JiraAccountId, x.JiraDisplayName, x.State, x.LastError, x.LastTestedAtUtc, x.LastSuccessfulSyncAtUtc, x.LastFullSyncAtUtc);
    private static JiraIssueView ToView(JiraIssue x) => new(x.Id, x.JiraInstanceId, x.ExternalIssueId, x.IssueKey, x.Summary, x.DescriptionText, x.StatusName, x.IssueTypeName, x.JiraProject?.ProjectKey, x.JiraProject?.Name, x.AssigneeDisplayName, x.ReporterDisplayName, x.JiraUpdatedAtUtc, x.SyncedAtUtc, x.IsStale || x.JiraInstance?.State != JiraConnectionState.Connected, x.ProjectLinks.Select(y => y.ProjectId).Concat(x.JiraProject?.LocalProjectLinks.Select(y => y.ProjectId) ?? []).Distinct().ToArray(), x.RepositoryLinks.Select(y => y.RepositoryId).ToArray(), x.WorkSessionLinks.Select(y => y.WorkSessionId).ToArray());

    private static void Validate(JiraConnectionInput input)
    {
        if (input.Name is null || input.Name.Trim().Length is < 1 or > 120 || input.Name.Any(char.IsControl)) throw new ArgumentException("Connection name must contain 1 to 120 printable characters.");
        if (!Enum.IsDefined(input.AuthenticationMode)) throw new ArgumentException("Unsupported Jira authentication mode.");
        _ = NormalizeSiteUrl(input.SiteUrl);
        if (input.ApiToken is null || input.ApiToken.Length is < 1 or > 4096 || input.ApiToken.Any(char.IsControl)) throw new ArgumentException("The Jira API token is missing or invalid.");
        var emailRequired = input.AuthenticationMode != JiraAuthenticationMode.ScopedServiceAccountBearer;
        if (emailRequired && (string.IsNullOrWhiteSpace(input.AccountEmail) || input.AccountEmail.Length > 320 || !input.AccountEmail.Contains('@'))) throw new ArgumentException("A valid Atlassian account email is required for this authentication mode.");
        var gateway = input.AuthenticationMode is JiraAuthenticationMode.ScopedUserApiTokenBasic or JiraAuthenticationMode.ScopedServiceAccountBearer;
        if (gateway && (!Guid.TryParse(input.CloudId, out _) || input.CloudId!.Length > 80)) throw new ArgumentException("Scoped tokens require the Jira Cloud ID (not the organization ID).");
        if (!gateway && !string.IsNullOrWhiteSpace(input.CloudId)) throw new ArgumentException("Classic API tokens use the site URL and do not take a Cloud ID.");
    }

    private static string NormalizeSiteUrl(string siteUrl)
    {
        if (!Uri.TryCreate(siteUrl?.Trim(), UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps || !uri.IsDefaultPort || !string.IsNullOrEmpty(uri.UserInfo) || !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment) || uri.AbsolutePath != "/" || !SiteHostPattern().IsMatch(uri.IdnHost))
            throw new ArgumentException("Site URL must be an HTTPS Atlassian Cloud site host, without a path, query, credentials, or custom port.");
        return $"https://{uri.IdnHost.ToLowerInvariant()}";
    }

    [GeneratedRegex("^[A-Z][A-Z0-9]+-[0-9]+$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)] private static partial Regex IssueKeyPattern();
    [GeneratedRegex("^[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?\\.atlassian\\.net$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)] private static partial Regex SiteHostPattern();
}
