using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using DeveloperControlCenter.Application.GitHub;
using DeveloperControlCenter.Domain;
using DeveloperControlCenter.Infrastructure.GitHub;
using DeveloperControlCenter.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace DeveloperControlCenter.IntegrationTests;

public sealed class GitHubApiTests
{
    [Fact]
    public async Task PartialRepositoryFailurePreservesPreviousSuccessfulSyncTimestampAndCache()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"dcc-github-partial-{Guid.NewGuid():N}"); Directory.CreateDirectory(directory);
        var fakeRemote = new FakeRemote();
        var clock = new TestClock(DateTimeOffset.Parse("2026-11-20T12:00:00Z"));
        try
        {
            using var factory = new GitHubApiFactory(Path.Combine(directory, "api.db"), fakeRemote, clock);
            using var client = factory.CreateClient();
            using var rsa = RSA.Create(2048);
            var response = await client.PostAsJsonAsync("/api/github/installations", new GitHubInstallationInput("Personal", 1, 2, rsa.ExportRSAPrivateKeyPem()));
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            using var saved = System.Text.Json.JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            var id = saved.RootElement.GetProperty("id").GetGuid();

            var firstSync = await client.PostAsync($"/api/github/installations/{id}/sync", null);
            firstSync.EnsureSuccessStatusCode();
            var successfulAt = await GetLastSuccessfulSyncAsync(client, id);
            Assert.NotNull(successfulAt);

            clock.Advance(TimeSpan.FromHours(1));
            fakeRemote.FailRepositoryItems = true;
            var partialSync = await client.PostAsync($"/api/github/installations/{id}/sync", null);
            partialSync.EnsureSuccessStatusCode();
            using var result = System.Text.Json.JsonDocument.Parse(await partialSync.Content.ReadAsStringAsync());
            Assert.True(result.RootElement.GetProperty("isStale").GetBoolean());

            Assert.Equal(successfulAt, await GetLastSuccessfulSyncAsync(client, id));
            using var runs = System.Text.Json.JsonDocument.Parse(await (await client.GetAsync($"/api/github/installations/{id}/sync-runs")).Content.ReadAsStringAsync());
            var failedRun = runs.RootElement.EnumerateArray().First();
            Assert.Equal("PartialSuccess", failedRun.GetProperty("state").GetString());
            Assert.Equal(1, failedRun.GetProperty("repositoriesFailed").GetInt32());
            Assert.True(failedRun.GetProperty("httpRequestCount").GetInt32() > 0);
            var runId = failedRun.GetProperty("id").GetGuid();
            var diagnosticResponse = await (await client.GetAsync($"/api/github/sync-runs/{runId}/operations?category=NetworkError")).Content.ReadAsStringAsync();
            Assert.DoesNotContain("private-response-secret", diagnosticResponse, StringComparison.Ordinal);
            Assert.DoesNotContain("ghp_", diagnosticResponse, StringComparison.Ordinal);
            using var diagnosticPage = System.Text.Json.JsonDocument.Parse(diagnosticResponse);
            Assert.True(diagnosticPage.RootElement.GetProperty("totalCount").GetInt32() > 0);
            Assert.Equal("GetRepositoryItems", diagnosticPage.RootElement.GetProperty("items")[0].GetProperty("operation").GetString());
            Assert.Equal("octo/private-renamed", diagnosticPage.RootElement.GetProperty("items")[0].GetProperty("repositoryName").GetString());
            using var repositories = System.Text.Json.JsonDocument.Parse(await (await client.GetAsync("/api/github/repositories")).Content.ReadAsStringAsync());
            Assert.Single(repositories.RootElement.EnumerateArray());
            Assert.True(repositories.RootElement[0].GetProperty("isStale").GetBoolean());
            Assert.NotEmpty(repositories.RootElement[0].GetProperty("items").EnumerateArray());
        }
        finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }

    [Fact]
    public async Task ScaleSimulationIdentifiesEightFailuresAmong276AndPreservesOtherCaches()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"dcc-github-scale-{Guid.NewGuid():N}"); Directory.CreateDirectory(directory);
        var fakeRemote = new FakeRemote { RepositoryCount = 276 };
        try
        {
            using var factory = new GitHubApiFactory(Path.Combine(directory, "api.db"), fakeRemote);
            using var client = factory.CreateClient();
            using var rsa = RSA.Create(2048);
            var created = await client.PostAsJsonAsync("/api/github/installations", new GitHubInstallationInput("Scale test", 1, 2, rsa.ExportRSAPrivateKeyPem()));
            created.EnsureSuccessStatusCode();
            using var createdJson = System.Text.Json.JsonDocument.Parse(await created.Content.ReadAsStringAsync());
            var installationId = createdJson.RootElement.GetProperty("id").GetGuid();

            (await client.PostAsync($"/api/github/installations/{installationId}/sync", null)).EnsureSuccessStatusCode();
            fakeRemote.FailRepositoryIds = Enumerable.Range(0, 8).Select(index => 10_000L + index).ToHashSet();
            (await client.PostAsync($"/api/github/installations/{installationId}/sync", null)).EnsureSuccessStatusCode();

            using var runs = System.Text.Json.JsonDocument.Parse(await (await client.GetAsync($"/api/github/installations/{installationId}/sync-runs?page=1&pageSize=10")).Content.ReadAsStringAsync());
            var failedRun = runs.RootElement[0];
            Assert.Equal("PartialSuccess", failedRun.GetProperty("state").GetString());
            Assert.Equal(276, failedRun.GetProperty("repositoriesDiscovered").GetInt32());
            Assert.Equal(268, failedRun.GetProperty("repositoriesSucceeded").GetInt32());
            Assert.Equal(8, failedRun.GetProperty("repositoriesFailed").GetInt32());

            using var failures = System.Text.Json.JsonDocument.Parse(await (await client.GetAsync($"/api/github/sync-runs/{failedRun.GetProperty("id").GetGuid()}/operations?category=NetworkError&pageSize=100")).Content.ReadAsStringAsync());
            Assert.Equal(8, failures.RootElement.GetProperty("totalCount").GetInt32());
            Assert.Equal(8, failures.RootElement.GetProperty("items").GetArrayLength());
            Assert.Equal(8, failures.RootElement.GetProperty("items").EnumerateArray().Select(item => item.GetProperty("gitHubRepositoryId").GetInt64()).Distinct().Count());

            using var cached = System.Text.Json.JsonDocument.Parse(await (await client.GetAsync("/api/github/repositories")).Content.ReadAsStringAsync());
            var cachedRepositories = cached.RootElement.EnumerateArray().ToArray();
            Assert.Equal(276, cachedRepositories.Length);
            Assert.Equal(8, cachedRepositories.Count(item => item.GetProperty("isStale").GetBoolean()));
            Assert.Equal(268, cachedRepositories.Count(item => !item.GetProperty("isStale").GetBoolean()));
            Assert.All(cachedRepositories, repository => Assert.NotEmpty(repository.GetProperty("items").EnumerateArray()));
        }
        finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }

    [Fact]
    public async Task MissingCredentialOnSyncMarksInstallationInvalidAndRetainsStaleCache()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"dcc-github-missing-key-{Guid.NewGuid():N}"); Directory.CreateDirectory(directory);
        var fakeRemote = new FakeRemote();
        try
        {
            using var factory = new GitHubApiFactory(Path.Combine(directory, "api.db"), fakeRemote);
            using var client = factory.CreateClient();
            using var rsa = RSA.Create(2048);
            var saved = await client.PostAsJsonAsync("/api/github/installations", new GitHubInstallationInput("Personal", 1, 2, rsa.ExportRSAPrivateKeyPem()));
            saved.EnsureSuccessStatusCode();
            using var savedDocument = System.Text.Json.JsonDocument.Parse(await saved.Content.ReadAsStringAsync());
            var id = savedDocument.RootElement.GetProperty("id").GetGuid();
            (await client.PostAsync($"/api/github/installations/{id}/sync", null)).EnsureSuccessStatusCode();

            await factory.Services.GetRequiredService<IGitHubPrivateKeyStore>().DeleteAsync(id, CancellationToken.None);
            var failedSync = await client.PostAsync($"/api/github/installations/{id}/sync", null);

            Assert.Equal(HttpStatusCode.Unauthorized, failedSync.StatusCode);
            using var installations = System.Text.Json.JsonDocument.Parse(await (await client.GetAsync("/api/github/installations")).Content.ReadAsStringAsync());
            var installation = installations.RootElement.EnumerateArray().Single(item => item.GetProperty("id").GetGuid() == id);
            Assert.Equal("InvalidCredentials", installation.GetProperty("state").GetString());
            Assert.Equal("No se encontró la clave privada en Windows Credential Manager.", installation.GetProperty("lastError").GetString());

            using var repositories = System.Text.Json.JsonDocument.Parse(await (await client.GetAsync("/api/github/repositories")).Content.ReadAsStringAsync());
            Assert.Single(repositories.RootElement.EnumerateArray());
            Assert.True(repositories.RootElement[0].GetProperty("isStale").GetBoolean());
            Assert.NotEmpty(repositories.RootElement[0].GetProperty("items").EnumerateArray());
        }
        finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }

    [Fact]
    public async Task InstallationSyncPersistsOfflineCacheAndNeverReturnsPrivateKey()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"dcc-github-api-{Guid.NewGuid():N}"); Directory.CreateDirectory(directory);
        var fakeRemote = new FakeRemote();
        try
        {
            using var factory = new GitHubApiFactory(Path.Combine(directory, "api.db"), fakeRemote);
            using var client = factory.CreateClient();
            using var rsa = RSA.Create(2048);
            var privateKey = rsa.ExportRSAPrivateKeyPem();
            var response = await client.PostAsJsonAsync("/api/github/installations", new GitHubInstallationInput("Personal", 1, 2, privateKey));
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            var responseText = await response.Content.ReadAsStringAsync();
            Assert.DoesNotContain(privateKey, responseText, StringComparison.Ordinal);
            using var saved = System.Text.Json.JsonDocument.Parse(responseText);
            var id = saved.RootElement.GetProperty("id").GetGuid();
            using var installationList = System.Text.Json.JsonDocument.Parse(await (await client.GetAsync("/api/github/installations")).Content.ReadAsStringAsync());
            Assert.Single(installationList.RootElement.EnumerateArray());

            var sync = await client.PostAsync($"/api/github/installations/{id}/sync", null);
            sync.EnsureSuccessStatusCode();
            using var cached = System.Text.Json.JsonDocument.Parse(await (await client.GetAsync("/api/github/repositories")).Content.ReadAsStringAsync());
            Assert.Equal(1, cached.RootElement.GetArrayLength());
            Assert.Equal("octo/private-renamed", cached.RootElement[0].GetProperty("fullName").GetString());
            Assert.Contains(cached.RootElement[0].GetProperty("items").EnumerateArray(), item => item.GetProperty("kind").GetString() == "WorkflowRun");
            Assert.Contains(cached.RootElement[0].GetProperty("items").EnumerateArray(), item => item.GetProperty("title").GetString() == "CI token=[redacted]");

            await using (var database = factory.Services.GetRequiredService<IDbContextFactory<ControlCenterDbContext>>().CreateDbContext())
            {
                foreach (var instanceIndex in new[] { 1, 2 })
                {
                    var instance = new JiraInstance { Name = $"Jira {instanceIndex}", SiteUrl = $"https://site{instanceIndex}.atlassian.net", AuthenticationMode = JiraAuthenticationMode.PersonalApiTokenBasic };
                    database.JiraInstances.Add(instance);
                    database.JiraIssues.Add(new JiraIssue { JiraInstance = instance, ExternalIssueId = $"{instanceIndex}00", IssueKey = "ABC-123", Summary = $"Duplicate candidate {instanceIndex}" });
                }
                await database.SaveChangesAsync();
            }
            (await client.PostAsync($"/api/github/installations/{id}/sync", null)).EnsureSuccessStatusCode();
            var linksUrl = "/api/github/repositories/44/jira-associations";
            using var suggested = System.Text.Json.JsonDocument.Parse(await (await client.GetAsync(linksUrl)).Content.ReadAsStringAsync());
            Assert.Equal(2, suggested.RootElement.GetArrayLength());
            Assert.All(suggested.RootElement.EnumerateArray(), item => Assert.Equal("Suggested", item.GetProperty("state").GetString()));
            var firstIssue = suggested.RootElement[0].GetProperty("jiraIssueId").GetString()!;
            var secondIssue = suggested.RootElement[1].GetProperty("jiraIssueId").GetString()!;
            (await client.PutAsJsonAsync(linksUrl, new GitHubJiraLinkRequest(Guid.Parse(firstIssue), GitHubAssociationState.Confirmed))).EnsureSuccessStatusCode();
            (await client.PutAsJsonAsync(linksUrl, new GitHubJiraLinkRequest(Guid.Parse(secondIssue), GitHubAssociationState.Dismissed))).EnsureSuccessStatusCode();
            (await client.PostAsync($"/api/github/installations/{id}/sync", null)).EnsureSuccessStatusCode();
            using var preservedDecisions = System.Text.Json.JsonDocument.Parse(await (await client.GetAsync(linksUrl)).Content.ReadAsStringAsync());
            Assert.Equal(2, preservedDecisions.RootElement.GetArrayLength());
            Assert.Contains(preservedDecisions.RootElement.EnumerateArray(), item => item.GetProperty("state").GetString() == "Confirmed");
            Assert.Contains(preservedDecisions.RootElement.EnumerateArray(), item => item.GetProperty("state").GetString() == "Dismissed");

            fakeRemote.IsOffline = true;
            var failed = await client.PostAsync($"/api/github/installations/{id}/sync", null);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, failed.StatusCode);
            using var afterOffline = System.Text.Json.JsonDocument.Parse(await (await client.GetAsync("/api/github/repositories")).Content.ReadAsStringAsync());
            Assert.Equal("octo/private-renamed", afterOffline.RootElement[0].GetProperty("fullName").GetString());
        }
        finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }

    private static async Task<DateTimeOffset?> GetLastSuccessfulSyncAsync(HttpClient client, Guid id)
    {
        using var installations = System.Text.Json.JsonDocument.Parse(await (await client.GetAsync("/api/github/installations")).Content.ReadAsStringAsync());
        var installation = installations.RootElement.EnumerateArray().Single(item => item.GetProperty("id").GetGuid() == id);
        var value = installation.GetProperty("lastSuccessfulSyncAtUtc");
        return value.ValueKind == System.Text.Json.JsonValueKind.Null ? null : value.GetDateTimeOffset();
    }

    private sealed class GitHubApiFactory(string path, FakeRemote remote, TimeProvider? timeProvider = null) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            TestingSqliteDatabase.ConfigureHost(builder, path);
            builder.ConfigureLogging(logging => logging.ClearProviders());
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<TimeProvider>(); services.AddSingleton(timeProvider ?? TimeProvider.System);
                services.RemoveAll<IGitHubPrivateKeyStore>(); services.AddSingleton<IGitHubPrivateKeyStore, FakeKeyStore>();
                services.RemoveAll<IGitHubRemoteClientFactory>(); services.AddSingleton<IGitHubRemoteClientFactory>(remote);
            });
        }
    }

    private sealed class FakeKeyStore : IGitHubPrivateKeyStore
    {
        private readonly Dictionary<Guid, string> _keys = [];
        public Task StoreAsync(Guid installationId, string privateKeyPem, CancellationToken cancellationToken) { _keys[installationId] = privateKeyPem; return Task.CompletedTask; }
        public Task<string?> ReadAsync(Guid installationId, CancellationToken cancellationToken) => Task.FromResult(_keys.GetValueOrDefault(installationId));
        public Task DeleteAsync(Guid installationId, CancellationToken cancellationToken) { _keys.Remove(installationId); return Task.CompletedTask; }
    }

    private sealed class FakeRemote : IGitHubRemoteClientFactory, IGitHubRemoteClient
    {
        private Action<GitHubHttpAttempt>? _diagnostics;
        public bool IsOffline { get; set; }
        public bool FailRepositoryItems { get; set; }
        public int RepositoryCount { get; set; } = 1;
        public HashSet<long> FailRepositoryIds { get; set; } = [];
        public IGitHubRemoteClient Create(long appId, long installationId, string privateKeyPem, Action<GitHubHttpAttempt>? diagnostics = null, string? correlationId = null) { _diagnostics = diagnostics; return this; }
        public Task<IReadOnlyList<RemoteGitHubRepository>> GetInstallationRepositoriesAsync(CancellationToken cancellationToken)
        {
            _diagnostics?.Invoke(new("ListInstallationRepositories", null, "GET", IsOffline ? null : 200, 3, 1, IsOffline ? "Failed" : "Succeeded", IsOffline ? GitHubSyncErrorCategory.NetworkError : null, IsOffline ? "No se pudo establecer conexión con GitHub." : null, "test-request-1", null, null, null, null, null, null));
            return IsOffline ? throw new GitHubRemoteException(GitHubConnectionState.Offline, "simulated offline", category: GitHubSyncErrorCategory.NetworkError, operation: "ListInstallationRepositories")
                : Task.FromResult<IReadOnlyList<RemoteGitHubRepository>>(RepositoryCount == 1
                    ? [new RemoteGitHubRepository(44, "octo", "private-renamed", "octo/private-renamed", true, "main", DateTimeOffset.UtcNow)]
                    : Enumerable.Range(0, RepositoryCount).Select(index => new RemoteGitHubRepository(10_000 + index, "octo", $"repo-{index:000}", $"octo/repo-{index:000}", true, "main", DateTimeOffset.UtcNow)).ToArray());
        }
        public Task<IReadOnlyList<RemoteGitHubItem>> GetRepositoryItemsAsync(string owner, string repository, CancellationToken cancellationToken, long? gitHubRepositoryId = null)
        {
            var shouldFail = IsOffline || FailRepositoryItems || (gitHubRepositoryId is { } id && FailRepositoryIds.Contains(id));
            _diagnostics?.Invoke(new("GetRepositoryItems", gitHubRepositoryId, "GET", shouldFail ? null : 200, 3, 1, shouldFail ? "Failed" : "Succeeded", shouldFail ? GitHubSyncErrorCategory.NetworkError : null, shouldFail ? "No se pudo establecer conexión con GitHub." : null, "test-request-2", null, null, null, null, null, null));
            return shouldFail
            ? throw new GitHubRemoteException(GitHubConnectionState.Offline, "simulated offline", category: GitHubSyncErrorCategory.NetworkError, operation: "GetRepositoryItems")
            : Task.FromResult<IReadOnlyList<RemoteGitHubItem>>([
                new RemoteGitHubItem(GitHubItemKind.WorkflowRun, "99", "CI token=ghp_aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", "in_progress", "abc", "main", "https://github.com/octo/private-renamed/actions/runs/99", DateTimeOffset.UtcNow),
                new RemoteGitHubItem(GitHubItemKind.Branch, "ABC-123-feature", "ABC-123-feature", null, "abc", "ABC-123-feature", null, DateTimeOffset.UtcNow),
                new RemoteGitHubItem(GitHubItemKind.PullRequest, "100", "ABC-123: implement", "open", "abc", "ABC-123-feature", null, DateTimeOffset.UtcNow)]);
        }
    }

    private sealed class TestClock(DateTimeOffset now) : TimeProvider
    {
        private DateTimeOffset _now = now;
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan delta) => _now += delta;
    }
}
