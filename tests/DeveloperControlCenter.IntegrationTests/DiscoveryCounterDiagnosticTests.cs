using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using DeveloperControlCenter.Api;
using DeveloperControlCenter.Application.GitHub;
using DeveloperControlCenter.Domain;
using DeveloperControlCenter.Infrastructure.GitHub;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace DeveloperControlCenter.IntegrationTests;

public sealed class DiscoveryCounterDiagnosticTests
{
    [Theory]
    [InlineData("cold", "Succeeded", 3, 1, 0)]
    [InlineData("warm", "Succeeded", 3, 0, 0)]
    [InlineData("retry", "Succeeded", 4, 1, 1)]
    [InlineData("forbidden", "Failed", 2, 1, 0)]
    [InlineData("cancel", "Cancelled", 2, 1, 0)]
    [InlineData("malformed", "Failed", 2, 1, 0)]
    [InlineData("persistence", "Failed", 3, 1, 0)]
    public async Task DiscoveryPersistsTerminalRequestCountAndOperationDetails(
        string scenario, string expectedState, int expectedGets, int expectedPosts, int expectedRetries)
    {
        var directory = TestingSqliteDatabase.CreateRoot("discovery-counter");
        var path = Path.Combine(directory, "audit.db");
        var keyStore = new KeyStore();
        var handler = new CatalogHandler();
        var completion = new TerminalJobObserver();
        try
        {
            Guid installationId;
            Guid jobId;
            using (var factory = new Factory(path, keyStore, handler, completion, scenario == "persistence"))
            using (var client = factory.CreateClient())
            using (var key = RSA.Create(2048))
            {
                using var created = await client.PostAsJsonAsync("/api/github/installations",
                    new GitHubInstallationInput("Synthetic", 1, 2, key.ExportRSAPrivateKeyPem()));
                created.EnsureSuccessStatusCode();
                installationId = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
                if (scenario == "warm")
                {
                    using var preflight = await client.PostAsync($"/api/github/installations/{installationId}/test", null);
                    preflight.EnsureSuccessStatusCode();
                    handler.Gets = handler.Posts = 0;
                }

                handler.Scenario = scenario;
                using var queued = await client.PostAsJsonAsync($"/api/github/installations/{installationId}/sync-jobs/discover", new { });
                Assert.Equal(HttpStatusCode.Accepted, queued.StatusCode);
                jobId = (await queued.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("jobId").GetGuid();
                if (scenario == "cancel")
                {
                    await handler.SecondPageEntered.Task.WaitAsync(TimeSpan.FromSeconds(15));
                    using var cancelled = await client.PostAsync($"/api/github/sync-jobs/{jobId}/cancel", null);
                    Assert.Equal(HttpStatusCode.NoContent, cancelled.StatusCode);
                }

                Assert.Equal(jobId, await completion.JobId.Task.WaitAsync(TimeSpan.FromSeconds(20)));
                await AssertPersistedMetrics(client);
            }

            var restartedHandler = new CatalogHandler();
            using var restarted = new Factory(path, keyStore, restartedHandler);
            using var restartedClient = restarted.CreateClient();
            await AssertPersistedMetrics(restartedClient);
            Assert.Equal(0, restartedHandler.Gets + restartedHandler.Posts);
            Assert.Equal(expectedGets, handler.Gets);
            Assert.Equal(expectedPosts, handler.Posts);

            async Task AssertPersistedMetrics(HttpClient client)
            {
                var expectedTotal = expectedGets + expectedPosts;
                var runs = await client.GetFromJsonAsync<JsonElement>($"/api/github/installations/{installationId}/sync-runs");
                var run = Assert.Single(runs.EnumerateArray());
                Assert.Equal(expectedState, run.GetProperty("state").GetString());
                Assert.Equal(expectedTotal, run.GetProperty("httpRequestCount").GetInt32());
                if (expectedState == "Succeeded")
                    Assert.Equal(278, run.GetProperty("repositoriesDiscovered").GetInt32());

                var id = run.GetProperty("id").GetGuid();
                var status = await client.GetFromJsonAsync<JsonElement>($"/api/github/sync-jobs/{jobId}");
                var job = status.GetProperty("job");
                Assert.Equal(id, job.GetProperty("runId").GetGuid());
                Assert.Equal(expectedState, job.GetProperty("state").GetString());
                Assert.Equal(expectedTotal, job.GetProperty("httpRequestCount").GetInt32());

                var result = await client.GetFromJsonAsync<JsonElement>($"/api/github/sync-runs/{id}/operations");
                var ops = result.GetProperty("items").EnumerateArray().ToArray();
                var catalog = Assert.Single(ops, op => op.GetProperty("operation").GetString() == "ListInstallationRepositories");
                Assert.Equal(expectedGets, catalog.GetProperty("requestCount").GetInt32());
                Assert.Equal(expectedRetries, catalog.GetProperty("retryCount").GetInt32());
                if (scenario == "forbidden")
                {
                    Assert.Equal(403, catalog.GetProperty("httpStatusCode").GetInt32());
                    Assert.Equal("Failed", catalog.GetProperty("result").GetString());
                }
                if (scenario is "malformed" or "persistence")
                {
                    var operation = scenario == "malformed" ? "Unexpected" : "Persistence";
                    var failure = Assert.Single(ops, op => op.GetProperty("operation").GetString() == operation);
                    Assert.Equal(0, failure.GetProperty("requestCount").GetInt32());
                }
                Assert.Equal(ops.Length, ops.Select(op => op.GetProperty("operation").GetString()).Distinct().Count());
                Assert.Equal(expectedTotal, ops.Sum(op => op.GetProperty("requestCount").GetInt32()));
            }
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }

    private sealed class Factory(string path, KeyStore store, CatalogHandler handler,
        TerminalJobObserver? completion = null, bool failTerminalSave = false) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            TestingSqliteDatabase.ConfigureHost(builder, path);
            builder.ConfigureLogging(logging => logging.ClearProviders());
            builder.ConfigureServices(services =>
            {
                // The alert scheduler writes independently to SQLite and is outside this fixture.
                var alertScheduler = services.Single(service => service.ServiceType == typeof(IHostedService)
                    && service.ImplementationType == typeof(AlertEvaluationScheduler));
                services.Remove(alertScheduler);
                services.RemoveAll<IGitHubPrivateKeyStore>();
                services.AddSingleton<IGitHubPrivateKeyStore>(store);
                services.RemoveAll<IGitHubHttpClientFactory>();
                services.AddSingleton<IGitHubHttpClientFactory>(new HttpFactory(handler));
                if (completion is not null) services.AddSingleton<IInterceptor>(completion);
                if (failTerminalSave) services.AddSingleton<IInterceptor>(new RejectDiscoveryTerminalSave());
            });
        }
    }

    private sealed class TerminalJobObserver : SaveChangesInterceptor
    {
        public TaskCompletionSource<Guid> JobId { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public override ValueTask<int> SavedChangesAsync(
            SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
        {
            foreach (var entry in eventData.Context!.ChangeTracker.Entries<GitHubSyncJob>())
            {
                if (entry.Entity.CompletedAtUtc is not null)
                    JobId.TrySetResult(entry.Entity.Id);
            }
            return base.SavedChangesAsync(eventData, result, cancellationToken);
        }
    }

    private sealed class RejectDiscoveryTerminalSave : SaveChangesInterceptor
    {
        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (eventData.Context!.ChangeTracker.Entries<GitHubSyncRun>().Any(entry =>
                entry.State == EntityState.Modified && entry.Entity.Mode == GitHubSyncRunMode.Discovery &&
                entry.Entity.State == GitHubSyncRunState.Succeeded))
                throw new DbUpdateException("Synthetic failure before saving successful Discovery.");
            return base.SavingChangesAsync(eventData, result, cancellationToken);
        }
    }

    private sealed class KeyStore : IGitHubPrivateKeyStore
    {
        private string? _key;
        public Task StoreAsync(Guid id, string pem, CancellationToken ct) { _key = pem; return Task.CompletedTask; }
        public Task<string?> ReadAsync(Guid id, CancellationToken ct) => Task.FromResult(_key);
        public Task DeleteAsync(Guid id, CancellationToken ct) { _key = null; return Task.CompletedTask; }
    }

    private sealed class HttpFactory(CatalogHandler handler) : IGitHubHttpClientFactory
    {
        public HttpClient CreateClient() => new(handler);
    }

    private sealed class CatalogHandler : HttpMessageHandler
    {
        public int Gets, Posts;
        public string? Scenario;
        public TaskCompletionSource SecondPageEntered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var uri = request.RequestUri!;
            Assert.Equal("api.github.com", uri.Host);
            if (request.Method == HttpMethod.Post)
            {
                Assert.Equal("/app/installations/2/access_tokens", uri.AbsolutePath);
                Posts++;
                return new HttpResponseMessage(HttpStatusCode.Created)
                {
                    Content = JsonContent.Create(new { token = "synthetic-only", expires_at = DateTimeOffset.UtcNow.AddHours(1) })
                };
            }

            Assert.Equal("/installation/repositories", uri.AbsolutePath);
            Gets++;
            var page = uri.Query.Contains("&page=3") ? 3 : uri.Query.Contains("&page=2") ? 2 : 1;
            if (page == 2 && Scenario == "cancel")
            {
                SecondPageEntered.TrySetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            }
            if (page == 2 && Scenario == "malformed")
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{") };
            if (page == 2 && Scenario == "forbidden")
                return new HttpResponseMessage(HttpStatusCode.Forbidden) { Content = JsonContent.Create(new { message = "synthetic" }) };
            if (page == 2 && Scenario == "retry")
            {
                Scenario = null;
                return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
            }

            var response = new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = JsonContent.Create(new
                {
                    repositories = Enumerable.Range((page - 1) * 100 + 1, page == 3 ? 78 : 100)
                        .Select(i => new { id = i, name = $"repo-{i}", full_name = $"synthetic/repo-{i}", @private = true, owner = new { login = "synthetic" } })
                })
            };
            if (page < 3)
                response.Headers.TryAddWithoutValidation("Link", $"<https://api.github.com/installation/repositories?per_page=100&page={page + 1}>; rel=\"next\"");
            return response;
        }
    }
}
