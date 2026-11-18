using System.Net;
using System.Net.Http.Json;
using DeveloperControlCenter.Application.Jira;
using DeveloperControlCenter.Domain;
using DeveloperControlCenter.Infrastructure.Jira;
using DeveloperControlCenter.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace DeveloperControlCenter.IntegrationTests;

public sealed class JiraInventoryApiTests
{
    [Fact]
    public async Task Connection_sync_cache_links_and_offline_recovery_are_local_and_idempotent()
    {
        var folder = Path.Combine(Path.GetTempPath(), $"dcc-jira-{Guid.NewGuid():N}"); Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, "jira.db"); var credentials = new FakeCredentials(); var remote = new FakeRemote(); var factory = new JiraFactory(path, credentials, remote);
        using (factory)
        using (var client = factory.CreateClient())
        {
            Guid localProjectId; Guid repositoryId;
            await using (var scope = factory.Services.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ControlCenterDbContext>();
                var project = new Project { Name = "Payments" }; var repository = new Repository { Path = Path.Combine(folder, "repo"), Project = project };
                db.AddRange(project, repository); await db.SaveChangesAsync(); localProjectId = project.Id; repositoryId = repository.Id;
            }

            var connectionResponse = await client.PostAsJsonAsync("/api/jira/connections", new JiraConnectionInput("Work", "https://work.atlassian.net", JiraAuthenticationMode.PersonalApiTokenBasic, null, "dev@example.com", "token-do-not-persist"));
            Assert.Equal(HttpStatusCode.Created, connectionResponse.StatusCode);
            var connectionJson = await connectionResponse.Content.ReadAsStringAsync(); Assert.DoesNotContain("token-do-not-persist", connectionJson);
            var serializer = new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true };
            serializer.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter());
            var connection = System.Text.Json.JsonSerializer.Deserialize<JiraConnectionView>(connectionJson, serializer)!;

            var sync = await client.PostAsync($"/api/jira/connections/{connection.Id}/sync?full=true", null);
            Assert.Equal(HttpStatusCode.OK, sync.StatusCode);
            var secondSync = await client.PostAsync($"/api/jira/connections/{connection.Id}/sync?full=true", null);
            Assert.Equal(HttpStatusCode.OK, secondSync.StatusCode);
            Assert.Equal(4, remote.SearchPagesRead);

            var list = await client.GetFromJsonAsync<JiraIssueView[]>("/api/jira/issues?includeStale=true");
            var issue = Assert.Single(list!); Assert.Equal("PAY-1", issue.IssueKey); Assert.False(issue.IsStale);
            var issueId = issue.Id;
            var jiraProjectId = (await client.GetFromJsonAsync<JiraProjectView[]>("/api/jira/projects"))!.Single().Id;
            var projectLink = await client.PutAsJsonAsync("/api/jira/project-links", new { projectId = localProjectId, jiraProjectId }); Assert.Equal(HttpStatusCode.OK, projectLink.StatusCode);
            projectLink = await client.PutAsJsonAsync("/api/jira/project-links", new { projectId = localProjectId, jiraProjectId, remove = true }); Assert.Equal(HttpStatusCode.OK, projectLink.StatusCode);
            Assert.Empty(await client.GetFromJsonAsync<JiraProjectView[]>($"/api/jira/projects?projectId={localProjectId}") ?? []);
            var link = await client.PutAsJsonAsync($"/api/jira/issues/{issueId}/links", new JiraIssueAssociation(localProjectId, null, null));
            Assert.Equal(HttpStatusCode.OK, link.StatusCode);
            link = await client.PutAsJsonAsync($"/api/jira/issues/{issueId}/links", new JiraIssueAssociation(null, repositoryId, null));
            Assert.Equal(HttpStatusCode.OK, link.StatusCode);
            link = await client.PutAsJsonAsync($"/api/jira/issues/{issueId}/links", new JiraIssueAssociation(localProjectId, null, null));
            Assert.Equal(HttpStatusCode.OK, link.StatusCode);

            remote.IsOffline = true;
            var offline = await client.PostAsync($"/api/jira/connections/{connection.Id}/sync?full=false", null);
            Assert.Equal(HttpStatusCode.OK, offline.StatusCode);
            var recoveredFromCache = await client.GetFromJsonAsync<JiraIssueView[]>("/api/jira/issues?includeStale=true");
            var cached = Assert.Single(recoveredFromCache!); Assert.Equal(issueId, cached.Id); Assert.True(cached.IsStale); Assert.Contains(localProjectId, cached.ProjectIds); Assert.Contains(repositoryId, cached.RepositoryIds);
            remote.IsOffline = false;
            var recovery = await client.PostAsync($"/api/jira/connections/{connection.Id}/sync?full=false", null);
            Assert.Equal(HttpStatusCode.OK, recovery.StatusCode);
            var refreshed = await client.GetFromJsonAsync<JiraIssueView[]>("/api/jira/issues?includeStale=true"); Assert.False(Assert.Single(refreshed!).IsStale);

            await using var verificationScope = factory.Services.CreateAsyncScope();
            var database = verificationScope.ServiceProvider.GetRequiredService<ControlCenterDbContext>();
            Assert.Equal(1, await database.JiraInstances.CountAsync()); Assert.Equal(1, await database.JiraIssues.CountAsync());
            var columns = await database.Database.SqlQueryRaw<string>("SELECT name AS Value FROM pragma_table_info('JiraInstances')").ToArrayAsync();
            Assert.DoesNotContain("ApiToken", columns); Assert.DoesNotContain("Token", columns);
            Assert.Equal("token-do-not-persist", await credentials.ReadAsync(connection.Id, CancellationToken.None));
        }
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        using (var restarted = new JiraFactory(path, credentials, remote))
        using (var client = restarted.CreateClient())
        {
            var cache = await client.GetFromJsonAsync<JiraIssueView[]>("/api/jira/issues?includeStale=true");
            Assert.Equal("PAY-1", Assert.Single(cache!).IssueKey);
        }
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); Directory.Delete(folder, true);
    }

    private sealed class JiraFactory(string path, FakeCredentials credentials, FakeRemote remote) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");
            builder.ConfigureLogging(logging => logging.ClearProviders());
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:ControlCenter"] = $"Data Source={path}" }));
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<IJiraCredentialStore>(); services.AddSingleton<IJiraCredentialStore>(credentials);
                services.RemoveAll<IJiraRemoteClientFactory>(); services.AddSingleton<IJiraRemoteClientFactory>(remote);
            });
        }
    }

    private sealed class FakeCredentials : IJiraCredentialStore
    {
        private readonly Dictionary<Guid, string> _values = [];
        public Task StoreAsync(Guid connectionId, string token, CancellationToken cancellationToken) { _values[connectionId] = token; return Task.CompletedTask; }
        public Task<string?> ReadAsync(Guid connectionId, CancellationToken cancellationToken) => Task.FromResult(_values.GetValueOrDefault(connectionId));
        public Task DeleteAsync(Guid connectionId, CancellationToken cancellationToken) { _values.Remove(connectionId); return Task.CompletedTask; }
    }

    private sealed class FakeRemote : IJiraRemoteClientFactory, IJiraRemoteClient
    {
        public bool IsOffline { get; set; }
        public int SearchPagesRead { get; private set; }
        public IJiraRemoteClient Create(JiraInstance instance, string apiToken) => this;
        public Task<JiraCurrentUser> GetCurrentUserAsync(CancellationToken cancellationToken) => IsOffline ? throw new HttpRequestException("simulated offline") : Task.FromResult(new JiraCurrentUser("acct-1", "Local user"));
        public Task<JiraIssuePage> SearchIssuesAsync(string jql, IReadOnlyList<string> fields, int pageSize, string? nextPageToken, CancellationToken cancellationToken)
        {
            if (IsOffline) throw new HttpRequestException("simulated offline");
            SearchPagesRead++;
            return Task.FromResult(nextPageToken is null
                ? new JiraIssuePage([Issue()], "page-2")
                : new JiraIssuePage([], null));
        }
        public Task<JiraRemoteIssue> GetIssueAsync(string issueIdOrKey, CancellationToken cancellationToken) => Task.FromResult(Issue());
        public Task<JiraProjectPage> SearchProjectsAsync(int startAt, int pageSize, CancellationToken cancellationToken) => Task.FromResult(new JiraProjectPage([new JiraRemoteProject("100", "PAY", "Payments")], 0, 50, 1));
        private static JiraRemoteIssue Issue() => new("2001", "PAY-1", "Payment defect", "Plain text from Jira", "Open", "Bug", "100", "PAY", "acct-1", "Local user", null, null, DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow);
    }
}
