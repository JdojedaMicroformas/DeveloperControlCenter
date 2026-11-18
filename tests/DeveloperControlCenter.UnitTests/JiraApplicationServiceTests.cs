using DeveloperControlCenter.Application.Jira;
using DeveloperControlCenter.Domain;

namespace DeveloperControlCenter.UnitTests;

public sealed class JiraApplicationServiceTests
{
    [Theory]
    [InlineData("http://company.atlassian.net")]
    [InlineData("https://jira.attacker.example")]
    [InlineData("https://user:pass@company.atlassian.net")]
    [InlineData("https://company.atlassian.net/path")]
    [InlineData("https://company.atlassian.net:8443")]
    public async Task Rejects_untrusted_or_non_https_site_urls(string siteUrl)
    {
        var service = CreateService();
        await Assert.ThrowsAsync<ArgumentException>(() => service.SaveConnectionAsync(new JiraConnectionInput("Work", siteUrl, JiraAuthenticationMode.PersonalApiTokenBasic, null, "dev@example.com", "not-a-real-secret"), CancellationToken.None));
    }

    [Fact]
    public async Task Scoped_tokens_require_cloud_id_and_scoped_user_tokens_require_email()
    {
        var service = CreateService();
        await Assert.ThrowsAsync<ArgumentException>(() => service.SaveConnectionAsync(new JiraConnectionInput("Scoped", "https://company.atlassian.net", JiraAuthenticationMode.ScopedUserApiTokenBasic, null, "dev@example.com", "token"), CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentException>(() => service.SaveConnectionAsync(new JiraConnectionInput("Scoped", "https://company.atlassian.net", JiraAuthenticationMode.ScopedUserApiTokenBasic, Guid.NewGuid().ToString(), null, "token"), CancellationToken.None));
    }

    [Fact]
    public void Incremental_jql_has_overlap_and_rejects_untrusted_manual_keys()
    {
        var instance = new JiraInstance { Name = "Work", SiteUrl = "https://company.atlassian.net", LastSuccessfulSyncAtUtc = new DateTimeOffset(2026, 11, 18, 14, 30, 0, TimeSpan.Zero) };
        var jql = JiraApplicationService.BuildJql(instance, ["APP-7", "key) OR project = SECRET", "OTHER-22"], full: false, DateTimeOffset.UtcNow);
        Assert.Contains("updated >= \"2026-11-18 14:20\"", jql);
        Assert.Contains("key in (APP-7, OTHER-22)", jql);
        Assert.DoesNotContain("SECRET", jql);
        Assert.EndsWith("ORDER BY updated ASC, key ASC", jql);
    }

    [Fact]
    public async Task Save_stores_token_through_credential_contract_without_returning_it()
    {
        var credentials = new FakeCredentials(); var service = CreateService(credentials: credentials);
        var result = await service.SaveConnectionAsync(new JiraConnectionInput("Work", "https://Company.atlassian.net/", JiraAuthenticationMode.PersonalApiTokenBasic, null, "dev@example.com", "opaque-token-value"), CancellationToken.None);
        Assert.Equal("https://company.atlassian.net", result.SiteUrl);
        Assert.DoesNotContain("opaque-token-value", System.Text.Json.JsonSerializer.Serialize(result));
        Assert.Equal("opaque-token-value", credentials.Values[result.Id]);
    }

    private static JiraApplicationService CreateService(FakeCredentials? credentials = null) => new(new FakeData(), credentials ?? new FakeCredentials(), new FakeClientFactory(), TimeProvider.System);
    private sealed class FakeCredentials : IJiraCredentialStore
    {
        public Dictionary<Guid, string> Values { get; } = [];
        public Task StoreAsync(Guid id, string token, CancellationToken ct) { Values[id] = token; return Task.CompletedTask; }
        public Task<string?> ReadAsync(Guid id, CancellationToken ct) => Task.FromResult(Values.GetValueOrDefault(id));
        public Task DeleteAsync(Guid id, CancellationToken ct) { Values.Remove(id); return Task.CompletedTask; }
    }
    private sealed class FakeData : IJiraDataStore
    {
        public Task<JiraInstance?> GetConnectionAsync(Guid id, CancellationToken ct) => Task.FromResult<JiraInstance?>(null);
        public Task<IReadOnlyList<JiraInstance>> GetConnectionsAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<JiraInstance>>([]);
        public Task SaveConnectionAsync(JiraInstance instance, CancellationToken ct) => Task.CompletedTask;
        public Task DeleteConnectionAsync(Guid id, CancellationToken ct) => Task.CompletedTask;
        public Task<IReadOnlyList<JiraProject>> GetProjectsAsync(Guid? localProjectId, CancellationToken ct) => Task.FromResult<IReadOnlyList<JiraProject>>([]);
        public Task<IReadOnlyList<JiraIssue>> GetIssuesAsync(JiraIssueFilter filter, CancellationToken ct) => Task.FromResult<IReadOnlyList<JiraIssue>>([]);
        public Task<JiraIssue?> GetIssueAsync(Guid id, CancellationToken ct) => Task.FromResult<JiraIssue?>(null);
        public Task<IReadOnlyList<string>> GetManuallyLinkedIssueKeysAsync(Guid instanceId, int maximumKeys, CancellationToken ct) => Task.FromResult<IReadOnlyList<string>>([]);
        public Task<int> UpsertProjectsAsync(Guid instanceId, IReadOnlyCollection<JiraRemoteProject> projects, DateTimeOffset syncedAtUtc, CancellationToken ct) => Task.FromResult(projects.Count);
        public Task<int> UpsertIssuesAsync(Guid instanceId, IReadOnlyCollection<JiraRemoteIssue> issues, string? currentAccountId, DateTimeOffset syncedAtUtc, CancellationToken ct) => Task.FromResult(issues.Count);
        public Task MarkUnseenIssuesStaleAsync(Guid instanceId, IReadOnlyCollection<string> seenExternalIds, DateTimeOffset observedAtUtc, CancellationToken ct) => Task.CompletedTask;
        public Task SetIssueAssociationAsync(Guid issueId, JiraIssueAssociation association, CancellationToken ct) => Task.CompletedTask;
        public Task SetProjectAssociationAsync(Guid localProjectId, Guid jiraProjectId, bool remove, CancellationToken ct) => Task.CompletedTask;
    }
    private sealed class FakeClientFactory : IJiraRemoteClientFactory { public IJiraRemoteClient Create(JiraInstance instance, string apiToken) => throw new NotSupportedException(); }
}
