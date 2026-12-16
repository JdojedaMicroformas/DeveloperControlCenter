using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using DeveloperControlCenter.Application.Jira;
using DeveloperControlCenter.Domain;
using DeveloperControlCenter.Infrastructure.Jira;
using DeveloperControlCenter.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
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

    [Theory]
    [InlineData(SyncScenario.Unauthorized, JiraConnectionState.InvalidCredentials, 1)]
    [InlineData(SyncScenario.Forbidden, JiraConnectionState.InsufficientPermissions, 1)]
    [InlineData(SyncScenario.ProjectForbidden, JiraConnectionState.InsufficientPermissions, 1)]
    [InlineData(SyncScenario.RateLimited, JiraConnectionState.RateLimited, 4)]
    [InlineData(SyncScenario.SecondPageUnavailable, JiraConnectionState.Error, 4)]
    [InlineData(SyncScenario.Timeout, JiraConnectionState.Offline, 1)]
    [InlineData(SyncScenario.EmptyScope, JiraConnectionState.Connected, 0)]
    public async Task Sync_preserves_cache_and_links_when_jira_is_unavailable_or_returns_no_issues(
        SyncScenario scenario, JiraConnectionState expectedState, int expectedAttempts)
    {
        const string token = "synthetic-jira-token";
        const string remoteError = "synthetic-remote-error-body";
        var folder = TestingSqliteDatabase.CreateRoot("dcc-jira-failures");
        try
        {
            using var handler = new JiraFailureHandler(scenario, remoteError);
            using var transport = new HttpClient(handler);
            if (scenario == SyncScenario.Timeout) transport.Timeout = TimeSpan.FromSeconds(2);
            using var factory = new JiraFactory(Path.Combine(folder, "jira.db"), new FakeCredentials(), new HttpRemoteFactory(transport));
            using var client = factory.CreateClient();
            await using var scope = factory.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<ControlCenterDbContext>();
            var project = new Project { Name = "Local project" };
            db.Projects.Add(project);
            await db.SaveChangesAsync();

            using var created = await client.PostAsJsonAsync("/api/jira/connections",
                new JiraConnectionInput("Fixture", "https://fixture.atlassian.net", JiraAuthenticationMode.PersonalApiTokenBasic, null, "test@example.com", token));
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
            var json = new JsonSerializerOptions(JsonSerializerDefaults.Web);
            json.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter());
            var connection = (await created.Content.ReadFromJsonAsync<JiraConnectionView>(json))!;
            var syncPath = $"/api/jira/connections/{connection.Id}/sync?full=true";
            using var initialSync = await client.PostAsync(syncPath, null);
            initialSync.EnsureSuccessStatusCode();
            Assert.False((await initialSync.Content.ReadFromJsonAsync<JiraSyncResult>())!.IsStale);
            var before = await db.JiraInstances.AsNoTracking().SingleAsync();
            Assert.NotNull(before.LastSuccessfulSyncAtUtc);
            Assert.NotNull(before.LastFullSyncAtUtc);
            const string projectsPath = "/api/jira/projects";
            var cachedProject = Assert.Single((await client.GetFromJsonAsync<JiraProjectView[]>(projectsPath))!);
            using var projectAssociation = await client.PutAsJsonAsync("/api/jira/project-links",
                new { projectId = project.Id, jiraProjectId = cachedProject.Id });
            projectAssociation.EnsureSuccessStatusCode();

            const string issuesPath = "/api/jira/issues?includeStale=true";
            var original = (await client.GetFromJsonAsync<JiraIssueView[]>(issuesPath))!.ToDictionary(issue => issue.IssueKey);
            var linked = original["PAY-2"];
            using var association = await client.PutAsJsonAsync($"/api/jira/issues/{linked.Id}/links", new JiraIssueAssociation(project.Id, null, null));
            association.EnsureSuccessStatusCode();

            handler.Fail = true;
            using var failedSync = await client.PostAsync(syncPath, null);
            failedSync.EnsureSuccessStatusCode();
            var payload = await failedSync.Content.ReadAsStringAsync();
            Assert.DoesNotContain(token, payload);
            Assert.DoesNotContain(remoteError, payload);
            var outcome = JsonSerializer.Deserialize<JiraSyncResult>(payload, json)!;
            var emptyScope = scenario == SyncScenario.EmptyScope;
            Assert.Equal(!emptyScope, outcome.IsStale);
            Assert.Equal(0, outcome.IssuesRead);
            Assert.Equal(expectedAttempts, handler.FailedAttemptTimestamps.Count);
            var after = await db.JiraInstances.AsNoTracking().SingleAsync();
            Assert.Equal(expectedState, after.State);
            if (emptyScope)
            {
                Assert.Equal(0, outcome.ProjectsRead);
                Assert.Null(after.LastError);
                Assert.Equal(outcome.CompletedAtUtc, after.LastSuccessfulSyncAtUtc);
                Assert.Equal(outcome.CompletedAtUtc, after.LastFullSyncAtUtc);
                Assert.Equal(2, await db.JiraIssues.CountAsync(issue => issue.IsStale));
            }
            else
            {
                Assert.False(string.IsNullOrWhiteSpace(after.LastError));
                Assert.DoesNotContain(remoteError, after.LastError);
                Assert.Equal(before.LastSuccessfulSyncAtUtc, after.LastSuccessfulSyncAtUtc);
                Assert.Equal(before.LastFullSyncAtUtc, after.LastFullSyncAtUtc);
            }
            if (scenario == SyncScenario.Timeout)
            {
                Assert.Contains("timed out", outcome.Message);
                Assert.Equal(outcome.CompletedAtUtc.AddMinutes(5), after.NextSyncAtUtc);
            }
            if (scenario == SyncScenario.RateLimited)
            {
                var firstRetryDelay = Stopwatch.GetElapsedTime(handler.FailedAttemptTimestamps[0], handler.FailedAttemptTimestamps[1]);
                Assert.True(firstRetryDelay >= TimeSpan.FromMilliseconds(900), $"Retry after {firstRetryDelay} ignored Retry-After.");
                Assert.Equal(outcome.CompletedAtUtc.AddSeconds(37), after.NextSyncAtUtc);
            }

            var cached = (await client.GetFromJsonAsync<JiraIssueView[]>(issuesPath))!;
            Assert.Equal(original.Values.Select(issue => issue.Id).Order(), cached.Select(issue => issue.Id).Order());
            Assert.All(cached, issue => Assert.True(issue.IsStale));
            var cachedLinked = Assert.Single(cached, issue => issue.Id == linked.Id);
            Assert.Contains(project.Id, cachedLinked.ProjectIds);
            Assert.True(await db.ProjectJiraIssues.AnyAsync(link => link.ProjectId == project.Id && link.JiraIssueId == linked.Id));
            Assert.Equal(linked.Summary, cachedLinked.Summary);
            var preservedProject = Assert.Single((await client.GetFromJsonAsync<JiraProjectView[]>($"{projectsPath}?projectId={project.Id}"))!);
            Assert.Equal(cachedProject.Id, preservedProject.Id);
            Assert.True(preservedProject.IsLinkedToLocalProject);
            if (scenario == SyncScenario.SecondPageUnavailable)
                Assert.Equal("Updated first page", Assert.Single(cached, issue => issue.IssueKey == "PAY-1").Summary);

            handler.Fail = false;
            using var recovered = await client.PostAsync(syncPath, null);
            recovered.EnsureSuccessStatusCode();
            Assert.False((await recovered.Content.ReadFromJsonAsync<JiraSyncResult>())!.IsStale);
            var refreshed = (await client.GetFromJsonAsync<JiraIssueView[]>(issuesPath))!;
            Assert.Equal(original.Values.Select(issue => issue.Id).Order(), refreshed.Select(issue => issue.Id).Order());
            Assert.All(refreshed, issue => Assert.False(issue.IsStale));
            Assert.Contains(project.Id, Assert.Single(refreshed, issue => issue.Id == linked.Id).ProjectIds);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            Directory.Delete(folder, recursive: true);
        }
    }

    private sealed class HttpRemoteFactory(HttpClient transport) : IJiraRemoteClientFactory
    {
        public IJiraRemoteClient Create(JiraInstance instance, string apiToken) =>
            new AtlassianJiraRemoteClient(transport, new Uri("https://fixture.atlassian.net/rest/api/3/"),
                instance.AuthenticationMode, instance.AccountEmail, apiToken);
    }

    public enum SyncScenario { Unauthorized, Forbidden, ProjectForbidden, RateLimited, SecondPageUnavailable, Timeout, EmptyScope }

    private sealed class JiraFailureHandler(SyncScenario scenario, string remoteError) : HttpMessageHandler
    {
        public bool Fail { get; set; }
        public List<long> FailedAttemptTimestamps { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            Assert.Equal("fixture.atlassian.net", request.RequestUri.Host);
            if (path == "/rest/api/3/myself")
            {
                Assert.Equal(HttpMethod.Get, request.Method);
                if (Fail && scenario == SyncScenario.Timeout)
                {
                    FailedAttemptTimestamps.Add(Stopwatch.GetTimestamp());
                    await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
                }
                if (Fail && scenario is SyncScenario.Unauthorized or SyncScenario.Forbidden or SyncScenario.RateLimited)
                {
                    FailedAttemptTimestamps.Add(Stopwatch.GetTimestamp());
                    var status = scenario switch
                    {
                        SyncScenario.Unauthorized => HttpStatusCode.Unauthorized,
                        SyncScenario.Forbidden => HttpStatusCode.Forbidden,
                        _ => HttpStatusCode.TooManyRequests
                    };
                    var response = Error(status);
                    if (scenario == SyncScenario.RateLimited)
                    {
                        var seconds = FailedAttemptTimestamps.Count switch { 1 => 1, 4 => 37, _ => 0 };
                        response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(seconds));
                    }
                    return response;
                }
                return Ok(new { accountId = "test-account" });
            }
            if (path == "/rest/api/3/project/search")
            {
                Assert.Equal(HttpMethod.Get, request.Method);
                if (Fail && scenario == SyncScenario.ProjectForbidden)
                {
                    FailedAttemptTimestamps.Add(Stopwatch.GetTimestamp());
                    return Error(HttpStatusCode.Forbidden);
                }
                var projects = Fail && scenario == SyncScenario.EmptyScope
                    ? []
                    : new[] { new { id = "100", key = "PAY", name = "Synthetic Jira project" } };
                return Ok(new { startAt = 0, maxResults = 100, total = projects.Length, values = projects });
            }
            Assert.Equal("/rest/api/3/search/jql", path);
            Assert.Equal(HttpMethod.Post, request.Method);
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
            var secondPage = body.RootElement.TryGetProperty("nextPageToken", out var cursor) && cursor.ValueKind != JsonValueKind.Null;
            if (Fail && scenario == SyncScenario.EmptyScope)
            {
                Assert.False(secondPage);
                return Ok(new { issues = Array.Empty<object>() });
            }
            if (secondPage)
            {
                Assert.Equal("page-2", cursor.GetString());
                if (Fail && scenario == SyncScenario.SecondPageUnavailable)
                {
                    FailedAttemptTimestamps.Add(Stopwatch.GetTimestamp());
                    var response = Error(HttpStatusCode.ServiceUnavailable);
                    response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.Zero);
                    return response;
                }
            }
            var key = secondPage ? "PAY-2" : "PAY-1";
            var summary = Fail && !secondPage ? "Updated first page" : key;
            return Ok(new
            {
                issues = new[]
                {
                    new { id = key, key, fields = new { summary, project = new { id = "100", key = "PAY" }, assignee = new { accountId = "test-account" } } }
                },
                nextPageToken = secondPage ? null : "page-2"
            });
        }

        private static HttpResponseMessage Ok<T>(T body) => new(HttpStatusCode.OK) { Content = JsonContent.Create(body) };
        private HttpResponseMessage Error(HttpStatusCode status) => new(status) { Content = JsonContent.Create(new { error = remoteError }) };
    }

    private sealed class JiraFactory(string path, FakeCredentials credentials, IJiraRemoteClientFactory remote) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            TestingSqliteDatabase.ConfigureHost(builder, path);
            builder.ConfigureLogging(logging => logging.ClearProviders());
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
