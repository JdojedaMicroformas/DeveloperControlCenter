using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Diagnostics;
using System.Data.Common;
using System.Collections.Concurrent;
using DeveloperControlCenter.Application.GitHub;
using DeveloperControlCenter.Api;
using DeveloperControlCenter.Domain;
using DeveloperControlCenter.Infrastructure.GitHub;
using DeveloperControlCenter.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace DeveloperControlCenter.IntegrationTests;

public sealed class GitHubApiTests
{
    private readonly Xunit.Abstractions.ITestOutputHelper _output;
    public GitHubApiTests(Xunit.Abstractions.ITestOutputHelper output) => _output = output;

    [Fact]
    public async Task Synthetic276RepositoryConcurrencyBenchmarkReportsRepeatedMeasurements()
    {
        var rows = new List<(int Concurrency, long Milliseconds, long PeakWorkingSetBytes, int HttpRequests, int MaxRepositoryConcurrency)>();
        foreach (var concurrency in new[] { 1, 2, 3, 5 })
        foreach (var repetition in Enumerable.Range(1, 3))
        {
            var remote = new FakeRemote { RepositoryCount = 276, RepositoryItemsDelay = TimeSpan.FromMilliseconds(8) };
            var attempts = 0;
            var client = remote.Create(1, repetition, "synthetic", _ => Interlocked.Increment(ref attempts));
            using var process = Process.GetCurrentProcess();
            long peakMemory = process.WorkingSet64;
            using var sampleStop = new CancellationTokenSource();
            var sampler = Task.Run(async () =>
            {
                while (!sampleStop.IsCancellationRequested)
                {
                    process.Refresh(); InterlockedExtensions.Max(ref peakMemory, process.WorkingSet64);
                    try { await Task.Delay(20, sampleStop.Token); } catch (OperationCanceledException) { break; }
                }
            });
            var timer = Stopwatch.StartNew();
            var repositories = await client.GetInstallationRepositoriesAsync(CancellationToken.None);
            var itemCount = 0;
            await Parallel.ForEachAsync(repositories, new ParallelOptions { MaxDegreeOfParallelism = concurrency }, async (repository, ct) =>
            {
                var items = await client.GetRepositoryItemsAsync(repository.Owner, repository.Name, ct, repository.Id);
                Interlocked.Add(ref itemCount, items.Count);
            });
            timer.Stop(); sampleStop.Cancel(); await sampler;
            Assert.Equal(276, repositories.Count); Assert.Equal(828, itemCount);
            rows.Add((concurrency, timer.ElapsedMilliseconds, peakMemory, attempts, remote.MaxConcurrentRepositoryReads));
        }

        foreach (var group in rows.GroupBy(row => row.Concurrency).OrderBy(group => group.Key))
        {
            var values = group.Select(row => row.Milliseconds).Order().ToArray();
            _output.WriteLine($"Concurrency={group.Key}; duration_ms=[{string.Join(',', values)}]; median_ms={values[1]}; range_ms={values[^1] - values[0]}; peak_ws_bytes={group.Max(row => row.PeakWorkingSetBytes)}; HTTP={string.Join(',', group.Select(row => row.HttpRequests))}; max_repo_concurrency={group.Max(row => row.MaxRepositoryConcurrency)}");
            Assert.All(group, row => Assert.InRange(row.MaxRepositoryConcurrency, 1, group.Key));
            Assert.All(group, row => Assert.Equal(277, row.HttpRequests));
        }
    }

    [Fact]
    public async Task Durable276RepositoryBenchmarkMeasuresAcceptedThroughSqliteTerminalAtEachConcurrency()
    {
        var rows = new List<(int Concurrency, long Milliseconds, long PeakWorkingSetBytes, int HttpRequests, int MaxRepositoryConcurrency)>();
        foreach (var concurrency in new[] { 1, 2, 3, 5 })
        foreach (var repetition in Enumerable.Range(1, 3))
        {
            var directory = Path.Combine(Path.GetTempPath(), $"dcc-github-e2e-{Guid.NewGuid():N}"); Directory.CreateDirectory(directory);
            var databasePath = Path.Combine(directory, "api.db");
            var remote = new FakeRemote { RepositoryCount = 276, RepositoryItemsDelay = TimeSpan.FromMilliseconds(3), FailRepositoryIds = Enumerable.Range(0, 8).Select(index => 10_000L + index).ToHashSet() };
            var stopwatch = new Stopwatch();
            long peakWorkingSet = Process.GetCurrentProcess().WorkingSet64;
            using var sampleStop = new CancellationTokenSource();
            using var process = Process.GetCurrentProcess();
            var sampler = Task.Run(async () =>
            {
                while (!sampleStop.IsCancellationRequested)
                {
                    process.Refresh(); InterlockedExtensions.Max(ref peakWorkingSet, process.WorkingSet64);
                    try { await Task.Delay(10, sampleStop.Token); } catch (OperationCanceledException) { break; }
                }
            });
            try
            {
                using (var factory = new GitHubApiFactory(databasePath, remote, maxConcurrentRepositories: concurrency))
                using (var client = factory.CreateClient())
                using (var rsa = RSA.Create(2048))
                {
                    using var created = await client.PostAsJsonAsync("/api/github/installations", new GitHubInstallationInput($"Benchmark {concurrency}-{repetition}", 1, 50_000 + concurrency * 10 + repetition, rsa.ExportRSAPrivateKeyPem()));
                    created.EnsureSuccessStatusCode();
                    using var installation = System.Text.Json.JsonDocument.Parse(await created.Content.ReadAsStringAsync());
                    var installationId = installation.RootElement.GetProperty("id").GetGuid();
                    using var accepted = await client.PostAsJsonAsync($"/api/github/installations/{installationId}/sync-jobs/full", new { });
                    Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
                    using var acceptedJson = System.Text.Json.JsonDocument.Parse(await accepted.Content.ReadAsStringAsync());
                    var jobId = acceptedJson.RootElement.GetProperty("jobId").GetGuid();
                    stopwatch.Start();
                    var deadline = DateTimeOffset.UtcNow.AddMinutes(2);
                    string jobBody = "{}";
                    while (DateTimeOffset.UtcNow < deadline)
                    {
                        jobBody = await (await client.GetAsync($"/api/github/sync-jobs/{jobId}")).Content.ReadAsStringAsync();
                        using var polled = System.Text.Json.JsonDocument.Parse(jobBody);
                        if (polled.RootElement.GetProperty("job").GetProperty("state").GetString() is "Succeeded" or "PartialSuccess" or "Failed") break;
                        await Task.Delay(10);
                    }
                    stopwatch.Stop();
                    using var finalStatus = System.Text.Json.JsonDocument.Parse(jobBody);
                    var job = finalStatus.RootElement.GetProperty("job");
                    Assert.Equal("PartialSuccess", job.GetProperty("state").GetString());
                    Assert.Equal(276, job.GetProperty("repositoriesDiscovered").GetInt32());
                    Assert.Equal(268, job.GetProperty("repositoriesSucceeded").GetInt32());
                    Assert.Equal(8, job.GetProperty("repositoriesFailed").GetInt32());
                    Assert.Equal(804, job.GetProperty("itemsProcessed").GetInt32());
                    Assert.Equal(277, job.GetProperty("httpRequestCount").GetInt32());
                }

                await using var independent = new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder
                {
                    DataSource = databasePath, Mode = Microsoft.Data.Sqlite.SqliteOpenMode.ReadOnly, Pooling = false
                }.ToString());
                await independent.OpenAsync();
                async Task<long> ScalarAsync(string sql)
                {
                    await using var command = independent.CreateCommand(); command.CommandText = sql;
                    return Convert.ToInt64(await command.ExecuteScalarAsync());
                }
                await using (var check = independent.CreateCommand())
                {
                    check.CommandText = "PRAGMA integrity_check";
                    Assert.Equal("ok", Convert.ToString(await check.ExecuteScalarAsync()));
                    check.CommandText = "PRAGMA foreign_key_check";
                    await using var foreignKeys = await check.ExecuteReaderAsync(); Assert.False(await foreignKeys.ReadAsync());
                }
                Assert.Equal(276, await ScalarAsync("SELECT COUNT(*) FROM GitHubRepositories"));
                Assert.Equal(804, await ScalarAsync("SELECT COUNT(*) FROM GitHubItems"));
                Assert.Equal(1, await ScalarAsync("SELECT COUNT(*) FROM GitHubSyncRuns WHERE State = 2 AND RepositoriesSucceeded = 268 AND RepositoriesFailed = 8"));
                Assert.Equal(1, await ScalarAsync("SELECT COUNT(*) FROM GitHubSyncJobs WHERE State = 4 AND RepositoriesSucceeded = 268 AND RepositoriesFailed = 8"));
                rows.Add((concurrency, stopwatch.ElapsedMilliseconds, peakWorkingSet, remote.RequestCount, remote.MaxConcurrentRepositoryReads));
            }
            finally
            {
                sampleStop.Cancel(); await sampler;
                Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
                if (Directory.Exists(directory)) Directory.Delete(directory, true);
            }
        }

        foreach (var group in rows.GroupBy(row => row.Concurrency).OrderBy(group => group.Key))
        {
            var values = group.Select(row => row.Milliseconds).Order().ToArray();
            _output.WriteLine($"SQLite end-to-end concurrency={group.Key}; repetitions_ms=[{string.Join(',', values)}]; median_ms={values[1]}; min_ms={values[0]}; max_ms={values[^1]}; variability_ms={values[^1] - values[0]}; peak_process_working_set_bytes={group.Max(row => row.PeakWorkingSetBytes)}; HTTP={string.Join(',', group.Select(row => row.HttpRequests))}; max_repo_concurrency={group.Max(row => row.MaxRepositoryConcurrency)}; failures_per_run=8; persisted_repo/items=276/804");
            Assert.All(group, row => Assert.InRange(row.MaxRepositoryConcurrency, 1, group.Key));
            Assert.All(group, row => Assert.Equal(277, row.HttpRequests));
        }
    }

    [Fact]
    public async Task BackgroundSyncReturnsAcceptedAndExposesQueryableProgressAndCancellation()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"dcc-github-jobs-{Guid.NewGuid():N}"); Directory.CreateDirectory(directory);
        var remote = new FakeRemote { RepositoryCount = 20, RepositoryItemsDelay = TimeSpan.FromMilliseconds(10) };
        try
        {
            using var factory = new GitHubApiFactory(Path.Combine(directory, "api.db"), remote);
            using var client = factory.CreateClient();
            using var rsa = RSA.Create(2048);
            using var created = await client.PostAsJsonAsync("/api/github/installations", new GitHubInstallationInput("Background", 1, 2, rsa.ExportRSAPrivateKeyPem()));
            created.EnsureSuccessStatusCode();
            using var saved = System.Text.Json.JsonDocument.Parse(await created.Content.ReadAsStringAsync());
            var installationId = saved.RootElement.GetProperty("id").GetGuid();
            using var accepted = await client.PostAsJsonAsync($"/api/github/installations/{installationId}/sync-jobs/full", new { });
            Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
            using var queued = System.Text.Json.JsonDocument.Parse(await accepted.Content.ReadAsStringAsync());
            var jobId = queued.RootElement.GetProperty("jobId").GetGuid();
            Assert.Equal("Full", queued.RootElement.GetProperty("mode").GetString());
            var deadline = DateTimeOffset.UtcNow.AddSeconds(10);
            string statusBody = "{}";
            while (DateTimeOffset.UtcNow < deadline)
            {
                statusBody = await (await client.GetAsync($"/api/github/sync-jobs/{jobId}")).Content.ReadAsStringAsync();
                using var statusCheck = System.Text.Json.JsonDocument.Parse(statusBody);
                if (statusCheck.RootElement.GetProperty("job").GetProperty("state").GetString() is "Succeeded" or "PartialSuccess" or "Failed") break;
                await Task.Delay(25);
            }
            using var status = System.Text.Json.JsonDocument.Parse(statusBody);
            Assert.Equal("Succeeded", status.RootElement.GetProperty("job").GetProperty("state").GetString());
            Assert.NotEqual(Guid.Empty, status.RootElement.GetProperty("progress").GetProperty("id").GetGuid());
            Assert.True(remote.MaxConcurrentRepositoryReads is > 1 and <= 3);
        }
        finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }

    [Fact]
    public async Task CancelWhileSqliteWriterIsHeldPreservesCacheAndReleasesQueueAdmission()
    {
        await using var fixture = new CancellationFixture();
        var successfulAt = await GetLastSuccessfulSyncAsync(fixture.Client, fixture.InstallationId);
        var fingerprint = await GetCacheFingerprintAsync(fixture.DatabasePath);
        fixture.Remote.RepositoryItemsEntered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Remote.RepositoryItemsGate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.SqliteBarrier.Enable();
        var jobId = await fixture.EnqueueAsync();
        await fixture.Remote.RepositoryItemsEntered.Task.WaitAsync(TimeSpan.FromSeconds(15));

        await using var blocker = new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder
        { DataSource = fixture.DatabasePath, Pooling = false, DefaultTimeout = 5 }.ToString());
        await blocker.OpenAsync();
        await using (var lockCommand = blocker.CreateCommand()) { lockCommand.CommandText = "BEGIN IMMEDIATE"; await lockCommand.ExecuteNonQueryAsync(); }
        fixture.Remote.RepositoryItemsGate.TrySetResult();
        await fixture.SqliteBarrier.ItemWriteAttempted.Task.WaitAsync(TimeSpan.FromSeconds(15));

        var cancelRequest = fixture.Client.PostAsync($"/api/github/sync-jobs/{jobId}/cancel", null);
        await fixture.Hook.WaitForAsync(GitHubSyncJobTestPoint.PersistenceCancellationObserved, TimeSpan.FromSeconds(15));
        fixture.Hook.ReleaseAll();
        await fixture.Hook.WaitForAsync(GitHubSyncJobTestPoint.CancellationPersistenceRetry, TimeSpan.FromSeconds(15));
        Assert.False(cancelRequest.IsCompleted);
        await using (var release = blocker.CreateCommand()) { release.CommandText = "ROLLBACK"; await release.ExecuteNonQueryAsync(); }
        using var cancelled = await cancelRequest.WaitAsync(TimeSpan.FromSeconds(15));
        Assert.Equal(HttpStatusCode.NoContent, cancelled.StatusCode);
        await fixture.Hook.WaitForAsync(GitHubSyncJobTestPoint.WorkerCancellationObserved, TimeSpan.FromSeconds(15));
        Assert.Equal(fingerprint, await GetCacheFingerprintAsync(fixture.DatabasePath));
        Assert.Equal(successfulAt, await GetLastSuccessfulSyncAsync(fixture.Client, fixture.InstallationId));
        Assert.Equal(3, await ReadScalarAsync(fixture.DatabasePath, "SELECT COUNT(*) FROM GitHubItems"));
        Assert.Equal("Cancelled", await fixture.WaitForTerminalAsync(jobId));
        await AssertCancellationPairAsync(fixture.DatabasePath, jobId, "Cancelled", "Cancelled");
        await AssertWorkerDatabaseIntegrityAsync(fixture.DatabasePath);

        var followup = await fixture.EnqueueAsync();
        Assert.Equal("Succeeded", await fixture.WaitForTerminalAsync(followup));
    }

    [Fact]
    public async Task CancellationDuringSqliteCommitRollsBackUncommittedCacheChanges()
    {
        await using var fixture = new CancellationFixture();
        var successfulAt = await GetLastSuccessfulSyncAsync(fixture.Client, fixture.InstallationId);
        var fingerprint = await GetCacheFingerprintAsync(fixture.DatabasePath);
        fixture.Remote.AdditionalItems = [new RemoteGitHubItem(GitHubItemKind.Commit, "new-uncommitted", "synthetic", null, "def", "main", null, DateTimeOffset.UtcNow)];
        fixture.Remote.RepositoryItemsEntered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.Remote.RepositoryItemsGate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        fixture.SqliteBarrier.EnableCommitPause();
        var jobId = await fixture.EnqueueAsync();
        await fixture.Remote.RepositoryItemsEntered.Task.WaitAsync(TimeSpan.FromSeconds(15));
        fixture.Remote.RepositoryItemsGate.TrySetResult();
        await fixture.CommitBarrier.TransactionCommitEntered.Task.WaitAsync(TimeSpan.FromSeconds(15));

        var cancelRequest = fixture.Client.PostAsync($"/api/github/sync-jobs/{jobId}/cancel", null);
        await fixture.Hook.WaitForAsync(GitHubSyncJobTestPoint.PersistenceCancellationObserved, TimeSpan.FromSeconds(15));
        fixture.Hook.ReleaseAll();
        using var cancelled = await cancelRequest.WaitAsync(TimeSpan.FromSeconds(15));
        Assert.Equal(HttpStatusCode.NoContent, cancelled.StatusCode);
        await fixture.Hook.WaitForAsync(GitHubSyncJobTestPoint.WorkerCancellationObserved, TimeSpan.FromSeconds(15));
        Assert.Equal(fingerprint, await GetCacheFingerprintAsync(fixture.DatabasePath));
        Assert.Equal(successfulAt, await GetLastSuccessfulSyncAsync(fixture.Client, fixture.InstallationId));
        Assert.Equal(3, await ReadScalarAsync(fixture.DatabasePath, "SELECT COUNT(*) FROM GitHubItems"));
        Assert.Equal(0, await ReadScalarAsync(fixture.DatabasePath, "SELECT COUNT(*) FROM GitHubItems WHERE ExternalKey='new-uncommitted'"));
        Assert.Equal("Cancelled", await fixture.WaitForTerminalAsync(jobId));
        await AssertCancellationPairAsync(fixture.DatabasePath, jobId, "Cancelled", "Cancelled");
        await AssertWorkerDatabaseIntegrityAsync(fixture.DatabasePath);
        fixture.SqliteBarrier.DisableCommitPause();
        var followup = await fixture.EnqueueAsync();
        Assert.Equal("Succeeded", await fixture.WaitForTerminalAsync(followup));
    }

    [Fact]
    public async Task CancellationWithPersistentWriterRemainsRecoverableWithoutAcknowledgingSuccess()
    {
        string path;
        Guid jobId;
        using var commandTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(25));
        await using (var fixture = new CancellationFixture())
        {
            path = fixture.DatabasePath;
            var fingerprint = await GetCacheFingerprintAsync(path);
            jobId = await fixture.PauseFullBeforeCacheCommitAsync();
            var cancel = fixture.Client.PostAsync($"/api/github/sync-jobs/{jobId}/cancel", null);
            await fixture.Hook.WaitForAsync(GitHubSyncJobTestPoint.PersistenceCancellationObserved, TimeSpan.FromSeconds(15));
            await using var blocker = new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder
                { DataSource = path, Pooling = false, DefaultTimeout = 5 }.ToString());
            await blocker.OpenAsync(commandTimeout.Token);
            await using var writeLease = blocker.BeginTransaction(deferred: false);
            fixture.Hook.ReleaseAll();
            using var response = await cancel.WaitAsync(commandTimeout.Token);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
            await fixture.Hook.WaitForAsync(GitHubSyncJobTestPoint.CancellationFinalizationDeferred, TimeSpan.FromSeconds(15));
            Assert.Equal(4, fixture.Hook.PersistenceRetries);
            Assert.Equal("Running", await fixture.JobStateAsync(jobId));
            await writeLease.RollbackAsync(commandTimeout.Token);
            Assert.Equal(fingerprint, await GetCacheFingerprintAsync(path));
            Assert.Equal(0, await ReadScalarAsync(path, "SELECT COUNT(*) FROM GitHubItems WHERE ExternalKey='new-uncommitted'"));
        }

        var restartedRemote = new FakeRemote();
        using var restarted = new GitHubApiFactory(path, restartedRemote);
        using var client = restarted.CreateClient();
        await AssertCancellationPairAsync(path, jobId, "Interrupted", "Interrupted");
        Assert.Equal(0, restartedRemote.RequestCount);
        Assert.Equal(0, await ReadScalarAsync(path, "SELECT COUNT(*) FROM GitHubSyncJobs WHERE State IN (0,1,2)"));
        Assert.Equal(0, await ReadScalarAsync(path, "SELECT COUNT(*) FROM GitHubSyncRuns WHERE State=0"));
        Assert.Equal(3, await ReadScalarAsync(path, "SELECT COUNT(*) FROM GitHubItems"));
        await AssertWorkerDatabaseIntegrityAsync(path);
    }

    [Fact]
    public async Task CancellationTerminalCommitFailureRollsBackBothRowsBeforeRetry()
    {
        await using var fixture = new CancellationFixture();
        fixture.CommitBarrier.RejectTerminalCommitOnce();
        fixture.Hook.PausePersistenceRetry = true;
        var jobId = await fixture.PauseFullBeforeCacheCommitAsync();
        var cancel = fixture.Client.PostAsync($"/api/github/sync-jobs/{jobId}/cancel", null);
        await fixture.Hook.WaitForAsync(GitHubSyncJobTestPoint.PersistenceCancellationObserved, TimeSpan.FromSeconds(15));
        fixture.Hook.ReleaseAll();

        await fixture.Hook.WaitForAsync(GitHubSyncJobTestPoint.CancellationPersistenceRetry, TimeSpan.FromSeconds(15));
        Assert.True(fixture.CommitBarrier.TerminalCommitRejected);
        Assert.Equal(0, await ReadScalarAsync(fixture.DatabasePath, "SELECT COUNT(*) FROM GitHubSyncRuns WHERE State=4"));
        Assert.Equal(0, await ReadScalarAsync(fixture.DatabasePath, "SELECT COUNT(*) FROM GitHubSyncJobs WHERE State=6"));
        fixture.Hook.ReleaseRetry();
        using var response = await cancel.WaitAsync(TimeSpan.FromSeconds(15));
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal("Cancelled", await fixture.WaitForTerminalAsync(jobId));
        await AssertCancellationPairAsync(fixture.DatabasePath, jobId, "Cancelled", "Cancelled");
        Assert.Equal(0, await ReadScalarAsync(fixture.DatabasePath, "SELECT COUNT(*) FROM GitHubItems WHERE ExternalKey='new-uncommitted'"));
        await AssertWorkerDatabaseIntegrityAsync(fixture.DatabasePath);
    }

    [Fact]
    public async Task ConcurrentCancellationRecordsOneOutcomeAndLateRequestConflicts()
    {
        await using var fixture = new CancellationFixture();
        var jobId = await fixture.PauseFullBeforeCacheCommitAsync();
        var first = fixture.Client.PostAsync($"/api/github/sync-jobs/{jobId}/cancel", null);
        await fixture.Hook.WaitForAsync(GitHubSyncJobTestPoint.PersistenceCancellationObserved, TimeSpan.FromSeconds(15));
        var second = fixture.Client.PostAsync($"/api/github/sync-jobs/{jobId}/cancel", null);
        await fixture.Hook.ConcurrentCancellationSignalled.Task.WaitAsync(TimeSpan.FromSeconds(15));
        fixture.Hook.ReleaseAll();
        using var firstResponse = await first.WaitAsync(TimeSpan.FromSeconds(15));
        using var secondResponse = await second.WaitAsync(TimeSpan.FromSeconds(15));
        Assert.Equal(HttpStatusCode.NoContent, firstResponse.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, secondResponse.StatusCode);
        Assert.Equal("Cancelled", await fixture.WaitForTerminalAsync(jobId));
        await AssertCancellationPairAsync(fixture.DatabasePath, jobId, "Cancelled", "Cancelled");

        using var late = await fixture.Client.PostAsync($"/api/github/sync-jobs/{jobId}/cancel", null);
        Assert.Equal(HttpStatusCode.Conflict, late.StatusCode);
        Assert.Equal(1, await ReadScalarAsync(fixture.DatabasePath, "SELECT COUNT(*) FROM GitHubSyncRuns WHERE State=4"));
        await AssertCancellationPairAsync(fixture.DatabasePath, jobId, "Cancelled", "Cancelled");
    }

    [Fact]
    public async Task SuccessfulRunSummaryRetriesBusyWithoutRepeatingRemoteWork()
    {
        await using var fixture = new CancellationFixture();
        fixture.CommitBarrier.RejectTerminalCommitOnce(GitHubSyncJobState.Succeeded);
        var requestsBefore = fixture.Remote.RequestCount;
        var jobId = await fixture.EnqueueAsync();
        Assert.Equal("Succeeded", await fixture.WaitForTerminalAsync(jobId));
        Assert.True(fixture.CommitBarrier.TerminalCommitRejected);
        Assert.Equal(2, fixture.Remote.RequestCount - requestsBefore);
        await AssertCancellationPairAsync(fixture.DatabasePath, jobId, "Succeeded", "Succeeded");
        Assert.Equal(3, await ReadScalarAsync(fixture.DatabasePath, "SELECT COUNT(*) FROM GitHubItems"));
        await AssertWorkerDatabaseIntegrityAsync(fixture.DatabasePath);
    }

    private static async Task AssertCancellationPairAsync(string path, Guid jobId, string expectedJob, string expectedRun)
    {
        await using var database = new ControlCenterDbContext(new DbContextOptionsBuilder<ControlCenterDbContext>()
            .UseSqlite(TestingSqliteDatabase.ConnectionString(path)).Options);
        var job = await database.GitHubSyncJobs.AsNoTracking().SingleAsync(item => item.Id == jobId);
        var run = await database.GitHubSyncRuns.AsNoTracking().SingleAsync(item => item.Id == job.RunId);
        Assert.Equal(expectedJob, job.State.ToString());
        Assert.Equal(expectedRun, run.State.ToString());
        Assert.NotNull(job.CompletedAtUtc);
        Assert.NotNull(run.CompletedAtUtc);
        Assert.Equal(run.HttpRequestCount, job.HttpRequestCount);
    }

    [Fact]
    public async Task DurableJobAdmissionIsIdempotentAndRestartReconcilesQueuedScopeWithoutExecutingIt()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"dcc-github-durable-{Guid.NewGuid():N}"); Directory.CreateDirectory(directory);
        var databasePath = Path.Combine(directory, "api.db");
        var remote = new FakeRemote { RepositoryCount = 1 };
        try
        {
            Guid installationId;
            Guid jobId;
            using (var factory = new GitHubApiFactory(databasePath, remote))
            using (var client = factory.CreateClient())
            using (var rsa = RSA.Create(2048))
            {
                using var created = await client.PostAsJsonAsync("/api/github/installations", new GitHubInstallationInput("Durable", 1, 7, rsa.ExportRSAPrivateKeyPem()));
                created.EnsureSuccessStatusCode();
                using var installation = System.Text.Json.JsonDocument.Parse(await created.Content.ReadAsStringAsync());
                installationId = installation.RootElement.GetProperty("id").GetGuid();
                var request = new HttpRequestMessage(HttpMethod.Post, $"/api/github/installations/{installationId}/sync-jobs/full") { Content = JsonContent.Create(new { }) };
                request.Headers.Add("Idempotency-Key", "durable-test-key");
                using var accepted = await client.SendAsync(request);
                Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
                using var acceptedJson = System.Text.Json.JsonDocument.Parse(await accepted.Content.ReadAsStringAsync());
                jobId = acceptedJson.RootElement.GetProperty("jobId").GetGuid();

                var duplicateRequest = new HttpRequestMessage(HttpMethod.Post, $"/api/github/installations/{installationId}/sync-jobs/full") { Content = JsonContent.Create(new { }) };
                duplicateRequest.Headers.Add("Idempotency-Key", "durable-test-key");
                using var duplicate = await client.SendAsync(duplicateRequest);
                Assert.Equal(HttpStatusCode.Accepted, duplicate.StatusCode);
                using var duplicateJson = System.Text.Json.JsonDocument.Parse(await duplicate.Content.ReadAsStringAsync());
                Assert.Equal(jobId, duplicateJson.RootElement.GetProperty("jobId").GetGuid());

                var conflictRequest = new HttpRequestMessage(HttpMethod.Post, $"/api/github/installations/{installationId}/sync-jobs/discover") { Content = JsonContent.Create(new { }) };
                conflictRequest.Headers.Add("Idempotency-Key", "durable-test-key");
                using var conflict = await client.SendAsync(conflictRequest);
                Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
                await using var database = factory.Services.GetRequiredService<IDbContextFactory<ControlCenterDbContext>>().CreateDbContext();
                var persisted = await database.GitHubSyncJobs.SingleAsync(job => job.Id == jobId);
                Assert.Equal("Full", persisted.Mode);
                Assert.Contains(installationId.ToString(), persisted.ScopeJson, StringComparison.OrdinalIgnoreCase);
                var deadline = DateTimeOffset.UtcNow.AddSeconds(10);
                while (persisted.State is GitHubSyncJobState.Queued or GitHubSyncJobState.Running or GitHubSyncJobState.CancelRequested && DateTimeOffset.UtcNow < deadline)
                {
                    await Task.Delay(25);
                    await database.Entry(persisted).ReloadAsync();
                }
                Assert.Contains(persisted.State, new[] { GitHubSyncJobState.Succeeded, GitHubSyncJobState.PartialSuccess, GitHubSyncJobState.Failed });
            }

            var pendingId = Guid.NewGuid();
            var pendingScope = System.Text.Json.JsonSerializer.Serialize(new { installationId, mode = "Full", repositoryIds = (long[]?)null, projectId = (Guid?)null }, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
            await using (var oldSchema = new ControlCenterDbContext(new DbContextOptionsBuilder<ControlCenterDbContext>()
                .UseSqlite(TestingSqliteDatabase.ConnectionString(databasePath)).Options))
            {
                oldSchema.GitHubSyncJobs.Add(new GitHubSyncJob
                {
                    Id = pendingId, InstallationId = installationId, Mode = "Full", ScopeJson = pendingScope,
                    IdempotencyKey = "restart-pending", PayloadHash = Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(pendingScope))),
                    RequestedAtUtc = DateTimeOffset.UtcNow.AddSeconds(1), State = GitHubSyncJobState.Queued
                });
                await oldSchema.SaveChangesAsync();
            }
            var requestCountBeforeRestart = remote.RequestCount;
            using (var factory = new GitHubApiFactory(databasePath, remote))
            using (var client = factory.CreateClient())
            {
                using var latest = System.Text.Json.JsonDocument.Parse(await (await client.GetAsync($"/api/github/installations/{installationId}/sync-jobs/latest")).Content.ReadAsStringAsync());
                Assert.Equal(pendingId, latest.RootElement.GetProperty("job").GetProperty("jobId").GetGuid());
                Assert.Equal("Interrupted", latest.RootElement.GetProperty("job").GetProperty("state").GetString());
                Assert.Equal(requestCountBeforeRestart, remote.RequestCount);
            }
        }
        finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }

    [Theory]
    [InlineData("PersistedBeforeEnqueue")]
    [InlineData("QueuedBeforeWorkerRead")]
    [InlineData("RunningBeforeExecution")]
    [InlineData("TransactionDuringPersistence")]
    [InlineData("ResultsBeforeTerminalUpdate")]
    [InlineData("CancelSignalledBeforePersistence")]
    [InlineData("CancellationTerminalCommit")]
    public async Task WorkerProcessTerminationAtDurableBoundaryRecoversWithoutAutomaticRetry(string scenario)
    {
        Assert.True(OperatingSystem.IsWindows(), "This child-process recovery test is certified on Windows.");
        var root = Path.Combine(Path.GetTempPath(), "dcc-github-crash-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var signal = Path.Combine(root, "barrier.signal");
        var jobFile = Path.Combine(root, "job.id");
        var child = new Process { StartInfo = new ProcessStartInfo("dotnet") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true } };
        child.StartInfo.ArgumentList.Add("test");
        child.StartInfo.ArgumentList.Add(Path.Combine(FindRepositoryRoot(), "tests", "DeveloperControlCenter.IntegrationTests", "DeveloperControlCenter.IntegrationTests.csproj"));
        child.StartInfo.ArgumentList.Add("-c"); child.StartInfo.ArgumentList.Add("Release");
        child.StartInfo.ArgumentList.Add("--no-build"); child.StartInfo.ArgumentList.Add("--no-restore");
        child.StartInfo.ArgumentList.Add("--filter"); child.StartInfo.ArgumentList.Add("FullyQualifiedName~WorkerCrashChildScenario");
        child.StartInfo.Environment["DCC_WORKER_CRASH_SCENARIO"] = scenario;
        child.StartInfo.Environment["DCC_WORKER_CRASH_ROOT"] = root;
        child.StartInfo.Environment["DCC_WORKER_CRASH_SIGNAL"] = signal;
        child.StartInfo.Environment["DCC_WORKER_CRASH_JOB"] = jobFile;
        try
        {
            Assert.True(child.Start());
            await WaitForFileAsync(signal, child, TimeSpan.FromSeconds(60));
            var useJobFile = scenario is "QueuedBeforeWorkerRead" or "RunningBeforeExecution" or "TransactionDuringPersistence" or "CancellationTerminalCommit";
            if (useJobFile) await WaitForFileAsync(jobFile, child, TimeSpan.FromSeconds(30));
            Assert.False(child.HasExited, "The child must be alive and blocked at the deterministic worker barrier before termination.");
            child.Kill(entireProcessTree: true);
            await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(20));
            Assert.NotEqual(0, child.ExitCode);

            var jobId = Guid.Parse((useJobFile ? await File.ReadAllTextAsync(jobFile) : await File.ReadAllTextAsync(signal)).Trim());
            var recoveryRemote = new FakeRemote();
            using var restarted = new GitHubApiFactory(Path.Combine(root, "worker.db"), recoveryRemote);
            using var client = restarted.CreateClient();
            using var jobResponse = await client.GetAsync($"/api/github/sync-jobs/{jobId}");
            jobResponse.EnsureSuccessStatusCode();
            using var jobJson = System.Text.Json.JsonDocument.Parse(await jobResponse.Content.ReadAsStringAsync());
            var state = jobJson.RootElement.GetProperty("job").GetProperty("state").GetString();
            if (scenario == "ResultsBeforeTerminalUpdate") Assert.Equal("Succeeded", state);
            else if (scenario == "CancelSignalledBeforePersistence") Assert.Contains(state, new[] { "Cancelled", "Interrupted" });
            else Assert.Equal("Interrupted", state);
            if (scenario == "CancellationTerminalCommit")
                await AssertCancellationPairAsync(Path.Combine(root, "worker.db"), jobId, "Interrupted", "Interrupted");
            Assert.Equal(0, recoveryRemote.RequestCount);

            await AssertWorkerDatabaseIntegrityAsync(Path.Combine(root, "worker.db"));
            Assert.Equal(1, await ReadScalarAsync(Path.Combine(root, "worker.db"), "SELECT COUNT(*) FROM GitHubSyncJobs WHERE Id=$id", jobId));
            Assert.Equal(scenario is "RunningBeforeExecution" or "TransactionDuringPersistence" or "ResultsBeforeTerminalUpdate" or "CancelSignalledBeforePersistence" or "CancellationTerminalCommit" ? 2 : 1,
                await ReadScalarAsync(Path.Combine(root, "worker.db"), "SELECT COUNT(*) FROM GitHubSyncJobs"));
            Assert.Equal(0, await ReadScalarAsync(Path.Combine(root, "worker.db"), "SELECT COUNT(*) FROM GitHubSyncJobs j LEFT JOIN GitHubInstallations i ON i.Id=j.InstallationId WHERE i.Id IS NULL"));
            Assert.Equal(0, await ReadScalarAsync(Path.Combine(root, "worker.db"), "SELECT COUNT(*) FROM GitHubSyncJobs WHERE State IN (0,1,2)"));
            if (scenario is "RunningBeforeExecution" or "TransactionDuringPersistence" or "ResultsBeforeTerminalUpdate" or "CancelSignalledBeforePersistence" or "CancellationTerminalCommit")
            {
                var installationId = jobJson.RootElement.GetProperty("job").GetProperty("installationId").GetGuid();
                Assert.Equal(await File.ReadAllTextAsync(Path.Combine(root, "cache.fingerprint")), await GetCacheFingerprintAsync(Path.Combine(root, "worker.db")));
                Assert.Equal(3, await ReadScalarAsync(Path.Combine(root, "worker.db"), "SELECT COUNT(*) FROM GitHubItems"));
                if (scenario != "ResultsBeforeTerminalUpdate")
                    Assert.Equal(DateTimeOffset.Parse(await File.ReadAllTextAsync(Path.Combine(root, "successful-sync.txt")), System.Globalization.CultureInfo.InvariantCulture),
                        await GetLastSuccessfulSyncAsync(client, installationId));
            }
        }
        finally
        {
            if (!child.HasExited) { child.Kill(entireProcessTree: true); await child.WaitForExitAsync(); }
            child.Dispose();
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task WorkerCrashChildScenario()
    {
        var scenario = Environment.GetEnvironmentVariable("DCC_WORKER_CRASH_SCENARIO");
        if (string.IsNullOrWhiteSpace(scenario)) return;
        var root = Environment.GetEnvironmentVariable("DCC_WORKER_CRASH_ROOT")!;
        var signal = Environment.GetEnvironmentVariable("DCC_WORKER_CRASH_SIGNAL")!;
        var jobFile = Environment.GetEnvironmentVariable("DCC_WORKER_CRASH_JOB")!;
        var databasePath = Path.Combine(root, "worker.db");
        var remote = new FakeRemote();
        var keys = new FakeKeyStore();
        Guid installationId;

        using (var setup = new GitHubApiFactory(databasePath, remote, keyStore: keys))
        using (var setupClient = setup.CreateClient())
        using (var rsa = RSA.Create(2048))
        {
            using var created = await setupClient.PostAsJsonAsync("/api/github/installations", new GitHubInstallationInput("Crash test", 3, 9_000_001, rsa.ExportRSAPrivateKeyPem()));
            created.EnsureSuccessStatusCode();
            using var saved = System.Text.Json.JsonDocument.Parse(await created.Content.ReadAsStringAsync());
            installationId = saved.RootElement.GetProperty("id").GetGuid();
            if (scenario is "RunningBeforeExecution" or "TransactionDuringPersistence" or "ResultsBeforeTerminalUpdate" or "CancelSignalledBeforePersistence" or "CancellationTerminalCommit")
            {
                (await setupClient.PostAsync($"/api/github/installations/{installationId}/sync", null)).EnsureSuccessStatusCode();
                await File.WriteAllTextAsync(Path.Combine(root, "successful-sync.txt"), (await GetLastSuccessfulSyncAsync(setupClient, installationId))!.Value.ToString("O", System.Globalization.CultureInfo.InvariantCulture));
                await File.WriteAllTextAsync(Path.Combine(root, "cache.fingerprint"), await GetCacheFingerprintAsync(databasePath));
            }
        }

        if (scenario is "CancelSignalledBeforePersistence" or "CancellationTerminalCommit")
        {
            remote.RepositoryListEntered = new(TaskCreationOptions.RunContinuationsAsynchronously);
            remote.RepositoryListGate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        }
        var point = scenario switch
        {
            "PersistedBeforeEnqueue" => GitHubSyncJobTestPoint.JobPersistedBeforeEnqueue,
            "QueuedBeforeWorkerRead" => GitHubSyncJobTestPoint.WorkerReadyBeforeRead,
            "RunningBeforeExecution" => GitHubSyncJobTestPoint.RepositoryFetchedBeforePersistence,
            "TransactionDuringPersistence" => (GitHubSyncJobTestPoint?)null,
            "ResultsBeforeTerminalUpdate" => GitHubSyncJobTestPoint.ResultsPersistedBeforeTerminalJobUpdate,
            "CancelSignalledBeforePersistence" => GitHubSyncJobTestPoint.CancellationSignalledBeforePersistence,
            "CancellationTerminalCommit" => null,
            _ => throw new ArgumentException("Unknown child crash scenario.")
        };
        var hook = point is { } selectedPoint ? new FileWorkerCrashBarrier(selectedPoint, signal) : null;
        var transactionBarrier = scenario == "TransactionDuringPersistence" ? new FileSqliteTransactionCrashBarrier(signal) : null;
        var terminalBarrier = scenario == "CancellationTerminalCommit" ? new FileCancellationCommitBarrier(signal) : null;
        using var factory = new GitHubApiFactory(databasePath, remote, testHook: hook, keyStore: keys,
            persistenceInterceptor: transactionBarrier, secondaryPersistenceInterceptor: terminalBarrier);
        using var client = factory.CreateClient();
        using var accepted = await client.PostAsJsonAsync($"/api/github/installations/{installationId}/sync-jobs/full", new { });
        accepted.EnsureSuccessStatusCode();
        using var acceptedJson = System.Text.Json.JsonDocument.Parse(await accepted.Content.ReadAsStringAsync());
        var jobId = acceptedJson.RootElement.GetProperty("jobId").GetGuid();
        await File.WriteAllTextAsync(jobFile, jobId.ToString());

        if (scenario == "CancelSignalledBeforePersistence")
        {
            await remote.RepositoryListEntered.Task.WaitAsync(TimeSpan.FromSeconds(15));
            using var cancellation = await client.PostAsync($"/api/github/sync-jobs/{jobId}/cancel", null);
            cancellation.EnsureSuccessStatusCode();
        }
        if (scenario == "CancellationTerminalCommit")
        {
            await remote.RepositoryListEntered.Task.WaitAsync(TimeSpan.FromSeconds(15));
            using var cancellation = await client.PostAsync($"/api/github/sync-jobs/{jobId}/cancel", null);
            cancellation.EnsureSuccessStatusCode();
        }
        if (scenario is not "QueuedBeforeWorkerRead" and not "TransactionDuringPersistence" and not "CancellationTerminalCommit")
            await hook!.Reached.Task.WaitAsync(TimeSpan.FromSeconds(30));
        await Task.Delay(Timeout.InfiniteTimeSpan);
    }

    private static async Task WaitForFileAsync(string path, Process process, TimeSpan timeout)
    {
        var deadline = DateTimeOffset.UtcNow + timeout;
        while (DateTimeOffset.UtcNow < deadline)
        {
            if (File.Exists(path)) return;
            if (process.HasExited)
                throw new InvalidOperationException($"Crash harness exited before barrier (exit {process.ExitCode}). stdout={await process.StandardOutput.ReadToEndAsync()} stderr={await process.StandardError.ReadToEndAsync()}");
            await Task.Delay(25);
        }
        throw new TimeoutException("Crash harness did not reach its deterministic barrier.");
    }

    private static string FindRepositoryRoot()
    {
        for (var current = new DirectoryInfo(AppContext.BaseDirectory); current is not null; current = current.Parent)
            if (File.Exists(Path.Combine(current.FullName, "DeveloperControlCenter.sln"))) return current.FullName;
        throw new DirectoryNotFoundException("Repository root could not be located for the child worker crash test.");
    }

    private static async Task AssertWorkerDatabaseIntegrityAsync(string path)
    {
        await using var connection = new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder
        { DataSource = path, Mode = Microsoft.Data.Sqlite.SqliteOpenMode.ReadOnly, Pooling = false, ForeignKeys = true }.ToString());
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA integrity_check";
        Assert.Equal("ok", Convert.ToString(await command.ExecuteScalarAsync()));
        command.CommandText = "PRAGMA foreign_key_check";
        await using (var reader = await command.ExecuteReaderAsync())
            Assert.False(await reader.ReadAsync());
        command.CommandText = "SELECT COUNT(*) FROM __EFMigrationsHistory";
        Assert.Equal(19L, Convert.ToInt64(await command.ExecuteScalarAsync()));
        command.CommandText = """
            SELECT COUNT(*) FROM (
                SELECT 1 FROM GitHubItems GROUP BY GitHubRepositoryId, Kind, ExternalKey HAVING COUNT(*) > 1
                UNION ALL SELECT 1 FROM GitHubSyncJobs GROUP BY InstallationId, IdempotencyKey HAVING COUNT(*) > 1)
            """;
        Assert.Equal(0L, Convert.ToInt64(await command.ExecuteScalarAsync()));
    }

    private static async Task<long> ReadScalarAsync(string path, string sql, Guid? id = null)
    {
        await using var connection = new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder
        { DataSource = path, Mode = Microsoft.Data.Sqlite.SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
        await connection.OpenAsync();
        await using var command = connection.CreateCommand(); command.CommandText = sql;
        if (id is not null) command.Parameters.AddWithValue("$id", id.Value);
        return Convert.ToInt64(await command.ExecuteScalarAsync());
    }

    private static async Task<string> GetCacheFingerprintAsync(string path)
    {
        await using var connection = new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder
        { DataSource = path, Mode = Microsoft.Data.Sqlite.SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT Kind, ExternalKey, Title, State, Sha, Branch FROM GitHubItems ORDER BY Kind, ExternalKey";
        await using var reader = await command.ExecuteReaderAsync();
        var rows = new List<string>();
        while (await reader.ReadAsync()) rows.Add(string.Join("|", Enumerable.Range(0, reader.FieldCount).Select(index => reader.IsDBNull(index) ? "<null>" : Convert.ToString(reader.GetValue(index), System.Globalization.CultureInfo.InvariantCulture))));
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(string.Join("\n", rows))));
    }

    private sealed class FileWorkerCrashBarrier(GitHubSyncJobTestPoint target, string signalPath) : IGitHubSyncJobTestHook
    {
        public TaskCompletionSource Reached { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async Task ReachAsync(GitHubSyncJobTestPoint point, Guid jobId, CancellationToken cancellationToken)
        {
            if (point != target) return;
            await File.WriteAllTextAsync(signalPath, jobId.ToString(), cancellationToken);
            Reached.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        }
    }

    private sealed class AsyncGitHubTestBarrier(GitHubSyncJobTestPoint target) : IGitHubSyncJobTestHook
    {
        public TaskCompletionSource Reached { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async Task ReachAsync(GitHubSyncJobTestPoint point, Guid jobId, CancellationToken cancellationToken)
        {
            if (point != target) return;
            Reached.TrySetResult();
            await Release.Task.WaitAsync(cancellationToken);
        }
    }

    private sealed class MultiPointCancellationHook : IGitHubSyncJobTestHook
    {
        private readonly ConcurrentDictionary<GitHubSyncJobTestPoint, TaskCompletionSource> _reached = new();
        private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _retryRelease = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _signals;
        private int _persistenceRetries;
        public bool PausePersistenceRetry { get; set; }
        public int PersistenceRetries => Volatile.Read(ref _persistenceRetries);
        public TaskCompletionSource ConcurrentCancellationSignalled { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task WaitForAsync(GitHubSyncJobTestPoint point, TimeSpan timeout) => _reached.GetOrAdd(point, static _ => new(TaskCreationOptions.RunContinuationsAsynchronously)).Task.WaitAsync(timeout);
        public void ReleaseAll() => _release.TrySetResult();
        public void ReleaseRetry() => _retryRelease.TrySetResult();
        public async Task ReachAsync(GitHubSyncJobTestPoint point, Guid jobId, CancellationToken cancellationToken)
        {
            if (point is GitHubSyncJobTestPoint.CancellationSignalledBeforePersistence && Interlocked.Increment(ref _signals) == 2)
                ConcurrentCancellationSignalled.TrySetResult();
            if (point is GitHubSyncJobTestPoint.CancellationPersistenceRetry) Interlocked.Increment(ref _persistenceRetries);
            _reached.GetOrAdd(point, static _ => new(TaskCreationOptions.RunContinuationsAsynchronously)).TrySetResult();
            if (point is GitHubSyncJobTestPoint.CancellationSignalledBeforePersistence or GitHubSyncJobTestPoint.PersistenceCancellationObserved)
                await _release.Task.WaitAsync(cancellationToken);
            if (point == GitHubSyncJobTestPoint.CancellationPersistenceRetry && PausePersistenceRetry)
                await _retryRelease.Task.WaitAsync(cancellationToken);
        }
    }

    private sealed class SqliteCancellationBarrier : DbCommandInterceptor
    {
        public ConcurrentDictionary<Guid, byte> TransactionsWithCacheWrites { get; } = new();
        private int _enabled;
        private int _pauseAtCommit;
        public TaskCompletionSource ItemWriteAttempted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public void Enable() => Volatile.Write(ref _enabled, 1);
        public void EnableCommitPause() { Volatile.Write(ref _enabled, 1); Volatile.Write(ref _pauseAtCommit, 1); }
        public void DisableCommitPause() => Volatile.Write(ref _pauseAtCommit, 0);

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            ObserveCacheWrite(command, eventData);
            return ValueTask.FromResult(result);
        }
        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            ObserveCacheWrite(command, eventData);
            return ValueTask.FromResult(result);
        }
        private void ObserveCacheWrite(DbCommand command, CommandEventData eventData)
        {
            if (Volatile.Read(ref _enabled) == 0 || !command.CommandText.Contains("GitHubItems", StringComparison.OrdinalIgnoreCase)) return;
            ItemWriteAttempted.TrySetResult();
            if (Volatile.Read(ref _pauseAtCommit) != 0 && command.Transaction is not null && eventData.Context?.Database.CurrentTransaction?.TransactionId is { } transactionId) TransactionsWithCacheWrites.TryAdd(transactionId, 0);
        }
    }

    private sealed class SqliteCommitCancellationBarrier(SqliteCancellationBarrier commands) : DbTransactionInterceptor
    {
        private int _rejectTerminalCommit;
        public bool TerminalCommitRejected { get; private set; }
        public TaskCompletionSource TransactionCommitEntered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public void RejectTerminalCommitOnce(GitHubSyncJobState state = GitHubSyncJobState.Cancelled) =>
            Volatile.Write(ref _rejectTerminalCommit, (int)state);
        public override async ValueTask<InterceptionResult> TransactionCommittingAsync(DbTransaction transaction, TransactionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
        {
            var expectedJobState = (GitHubSyncJobState)Volatile.Read(ref _rejectTerminalCommit);
            if (expectedJobState != GitHubSyncJobState.Queued &&
                eventData.Context?.ChangeTracker.Entries<GitHubSyncJob>().Any(entry => entry.Entity.State == expectedJobState) == true &&
                (expectedJobState != GitHubSyncJobState.Cancelled ||
                 eventData.Context.ChangeTracker.Entries<GitHubSyncRun>().Any(entry => entry.Entity.State == GitHubSyncRunState.Cancelled)) &&
                Interlocked.Exchange(ref _rejectTerminalCommit, 0) != 0)
            {
                TerminalCommitRejected = true;
                throw new Microsoft.Data.Sqlite.SqliteException("Synthetic BUSY after staging the cancel pair.", 5);
            }
            if (!commands.TransactionsWithCacheWrites.TryRemove(eventData.TransactionId, out _)) return result;
            TransactionCommitEntered.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return result;
        }
    }

    private sealed class CancellationFixture : IAsyncDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "dcc-github-cancel-" + Guid.NewGuid().ToString("N"));
        private readonly FakeKeyStore _keys = new();
        public string DatabasePath { get; }
        public FakeRemote Remote { get; } = new();
        public MultiPointCancellationHook Hook { get; } = new();
        public SqliteCancellationBarrier SqliteBarrier { get; } = new();
        public SqliteCommitCancellationBarrier CommitBarrier { get; }
        public GitHubApiFactory Factory { get; }
        public HttpClient Client { get; }
        public Guid InstallationId { get; }

        public CancellationFixture()
        {
            Directory.CreateDirectory(_root);
            DatabasePath = Path.Combine(_root, "test.db");
            CommitBarrier = new SqliteCommitCancellationBarrier(SqliteBarrier);
            Factory = new GitHubApiFactory(DatabasePath, Remote, testHook: Hook, keyStore: _keys, persistenceInterceptor: SqliteBarrier, secondaryPersistenceInterceptor: CommitBarrier);
            Client = Factory.CreateClient();
            using var rsa = RSA.Create(2048);
            var created = Client.PostAsJsonAsync("/api/github/installations", new GitHubInstallationInput("Cancellation fixture", 1, 778001, rsa.ExportRSAPrivateKeyPem())).GetAwaiter().GetResult();
            created.EnsureSuccessStatusCode();
            using var body = System.Text.Json.JsonDocument.Parse(created.Content.ReadAsStringAsync().GetAwaiter().GetResult());
            InstallationId = body.RootElement.GetProperty("id").GetGuid();
            created.Dispose();
            using var synced = Client.PostAsync($"/api/github/installations/{InstallationId}/sync", null).GetAwaiter().GetResult();
            synced.EnsureSuccessStatusCode();
        }

        public async Task<Guid> EnqueueAsync()
        {
            using var response = await Client.PostAsJsonAsync($"/api/github/installations/{InstallationId}/sync-jobs/full", new { });
            Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
            using var body = System.Text.Json.JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            return body.RootElement.GetProperty("jobId").GetGuid();
        }
        public async Task<Guid> PauseFullBeforeCacheCommitAsync()
        {
            Remote.AdditionalItems = [new RemoteGitHubItem(GitHubItemKind.Commit, "new-uncommitted", "synthetic", null, "def", "main", null, DateTimeOffset.UtcNow)];
            Remote.RepositoryItemsEntered = new(TaskCreationOptions.RunContinuationsAsynchronously);
            Remote.RepositoryItemsGate = new(TaskCreationOptions.RunContinuationsAsynchronously);
            SqliteBarrier.EnableCommitPause();
            var jobId = await EnqueueAsync();
            await Remote.RepositoryItemsEntered.Task.WaitAsync(TimeSpan.FromSeconds(15));
            Remote.RepositoryItemsGate.TrySetResult();
            await CommitBarrier.TransactionCommitEntered.Task.WaitAsync(TimeSpan.FromSeconds(15));
            return jobId;
        }
        public async Task<string?> WaitForTerminalAsync(Guid jobId)
        {
            for (var attempt = 0; attempt < 150; attempt++)
            {
                var state = await JobStateAsync(jobId);
                if (state is "Succeeded" or "PartialSuccess" or "Failed" or "Cancelled" or "Interrupted") return state;
                await Task.Delay(100);
            }
            throw new TimeoutException("The isolated sync job did not reach a terminal state.");
        }
        public async Task<string?> JobStateAsync(Guid jobId)
        {
            using var response = await Client.GetAsync($"/api/github/sync-jobs/{jobId}");
            response.EnsureSuccessStatusCode();
            using var body = System.Text.Json.JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            return body.RootElement.GetProperty("job").GetProperty("state").GetString();
        }
        public async ValueTask DisposeAsync()
        {
            Remote.RepositoryItemsGate?.TrySetResult(); Hook.ReleaseAll(); Hook.ReleaseRetry();
            Client.Dispose(); Factory.Dispose();
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            // VSTest can retain a native SQLite handle until runner teardown on Windows.
            // Preserve only this isolated synthetic fixture instead of failing after assertions pass.
        }
    }

    private sealed class FileCancellationCommitBarrier(string signalPath) : DbTransactionInterceptor
    {
        public override async ValueTask<InterceptionResult> TransactionCommittingAsync(DbTransaction transaction,
            TransactionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default)
        {
            if (eventData.Context?.ChangeTracker.Entries<GitHubSyncJob>()
                    .Any(entry => entry.Entity.State == GitHubSyncJobState.Cancelled) == true &&
                eventData.Context.ChangeTracker.Entries<GitHubSyncRun>()
                    .Any(entry => entry.Entity.State == GitHubSyncRunState.Cancelled))
            {
                await File.WriteAllTextAsync(signalPath, "cancel pair written before commit", cancellationToken);
                await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            }
            return result;
        }
    }

    private sealed class FileSqliteTransactionCrashBarrier(string signalPath) : DbCommandInterceptor
    {
        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData,
            InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
        {
            await PauseIfTargetWriteAsync(command, cancellationToken);
            return result;
        }

        public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData,
            InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            await PauseIfTargetWriteAsync(command, cancellationToken);
            return result;
        }

        private async Task PauseIfTargetWriteAsync(DbCommand command, CancellationToken cancellationToken)
        {
            if (!command.CommandText.Contains("GitHubItems", StringComparison.OrdinalIgnoreCase) || command.Transaction is null) return;
            await File.WriteAllTextAsync(signalPath, "transaction-open");
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
        }
    }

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

            var globalSuccessAt = await GetLastSuccessfulSyncAsync(client, installationId);
            Assert.NotNull(globalSuccessAt);
            using var installationList = System.Text.Json.JsonDocument.Parse(await (await client.GetAsync("/api/github/installations")).Content.ReadAsStringAsync());
            Assert.Equal("Connected", installationList.RootElement[0].GetProperty("state").GetString());
            fakeRemote.RequestedRepositoryIds.Clear();
            fakeRemote.FailRepositoryIds.Clear();
            var retryIds = Enumerable.Range(0, 8).Select(index => 10_000L + index).ToArray();
            var recovery = await client.PostAsJsonAsync($"/api/github/installations/{installationId}/repositories/retry", new GitHubRecoveryRequest([.. retryIds, retryIds[0]]));
            recovery.EnsureSuccessStatusCode();
            using var recovered = System.Text.Json.JsonDocument.Parse(await recovery.Content.ReadAsStringAsync());
            Assert.Equal("Succeeded", recovered.RootElement.GetProperty("state").GetString());
            Assert.Equal(8, recovered.RootElement.GetProperty("repositoriesSucceeded").GetInt32());
            Assert.Equal(0, recovered.RootElement.GetProperty("repositoriesFailed").GetInt32());
            Assert.Equal(8, fakeRemote.RequestedRepositoryIds.Count);
            Assert.All(fakeRemote.RequestedRepositoryIds, repositoryId => Assert.Contains(repositoryId, retryIds));
            Assert.Equal(globalSuccessAt, await GetLastSuccessfulSyncAsync(client, installationId));

            using var status = System.Text.Json.JsonDocument.Parse(await (await client.GetAsync($"/api/github/installations/{installationId}/sync-status")).Content.ReadAsStringAsync());
            Assert.Equal("Connected", status.RootElement.GetProperty("connectionState").GetString());
            Assert.Equal("PartialSuccess", status.RootElement.GetProperty("latestGlobalSyncState").GetString());
            Assert.Equal(0, status.RootElement.GetProperty("staleRepositoryCount").GetInt32());
            Assert.NotNull(status.RootElement.GetProperty("lastSelectiveRecoveryAtUtc").GetString());
            using var runsAfterRecovery = System.Text.Json.JsonDocument.Parse(await (await client.GetAsync($"/api/github/installations/{installationId}/sync-runs?page=1&pageSize=10")).Content.ReadAsStringAsync());
            Assert.Equal("SelectedRepositories", runsAfterRecovery.RootElement[0].GetProperty("mode").GetString());
            Assert.Equal(8, runsAfterRecovery.RootElement[0].GetProperty("targetRepositoryIds").GetArrayLength());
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
    public async Task SelectiveRecoveryDeduplicatesIdsRejectsCrossInstallationAndHonorsRateLimit()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"dcc-github-selective-validation-{Guid.NewGuid():N}"); Directory.CreateDirectory(directory);
        var fakeRemote = new FakeRemote();
        try
        {
            using var factory = new GitHubApiFactory(Path.Combine(directory, "api.db"), fakeRemote);
            using var client = factory.CreateClient();
            using var rsa = RSA.Create(2048);
            async Task<Guid> AddInstallation(string name)
            {
                var response = await client.PostAsJsonAsync("/api/github/installations", new GitHubInstallationInput(name, name == "first" ? 1 : 2, name == "first" ? 11 : 22, rsa.ExportRSAPrivateKeyPem()));
                response.EnsureSuccessStatusCode();
                using var json = System.Text.Json.JsonDocument.Parse(await response.Content.ReadAsStringAsync());
                return json.RootElement.GetProperty("id").GetGuid();
            }
            var firstId = await AddInstallation("first");
            var secondId = await AddInstallation("second");
            (await client.PostAsync($"/api/github/installations/{firstId}/sync", null)).EnsureSuccessStatusCode();

            fakeRemote.RequestedRepositoryIds.Clear();
            var duplicateSelection = await client.PostAsJsonAsync($"/api/github/installations/{firstId}/repositories/retry", new GitHubRecoveryRequest([44, 44]));
            duplicateSelection.EnsureSuccessStatusCode();
            Assert.Single(fakeRemote.RequestedRepositoryIds);
            Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync($"/api/github/installations/{secondId}/repositories/44/retry", null)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsync($"/api/github/installations/{firstId}/repositories/999/retry", null)).StatusCode);

            await using (var database = factory.Services.GetRequiredService<IDbContextFactory<ControlCenterDbContext>>().CreateDbContext())
            {
                var installation = await database.GitHubInstallations.SingleAsync(x => x.Id == firstId);
                installation.RateLimitResetAtUtc = DateTimeOffset.UtcNow.AddHours(1);
                await database.SaveChangesAsync();
            }
            fakeRemote.RequestedRepositoryIds.Clear();
            var rateLimited = await client.PostAsync($"/api/github/installations/{firstId}/repositories/44/retry", null);
            Assert.Equal(HttpStatusCode.TooManyRequests, rateLimited.StatusCode);
            Assert.Empty(fakeRemote.RequestedRepositoryIds);
        }
        finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }

    [Fact]
    public async Task DiscoveryCatalogMonitoringAndScopedSyncArePersistentAndDoNotLoadUnmonitoredActivity()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"dcc-github-catalog-{Guid.NewGuid():N}"); Directory.CreateDirectory(directory);
        var databasePath = Path.Combine(directory, "api.db");
        var fakeRemote = new FakeRemote { RepositoryCount = 276 };
        try
        {
            Guid installationId;
            using (var factory = new GitHubApiFactory(databasePath, fakeRemote))
            using (var client = factory.CreateClient())
            using (var rsa = RSA.Create(2048))
            {
                var created = await client.PostAsJsonAsync("/api/github/installations", new GitHubInstallationInput("Catalog", 1, 2, rsa.ExportRSAPrivateKeyPem()));
                created.EnsureSuccessStatusCode();
                using var createdJson = System.Text.Json.JsonDocument.Parse(await created.Content.ReadAsStringAsync());
                installationId = createdJson.RootElement.GetProperty("id").GetGuid();

                var discovery = await client.PostAsync($"/api/github/installations/{installationId}/discover", null);
                discovery.EnsureSuccessStatusCode();
                using var discoveryJson = System.Text.Json.JsonDocument.Parse(await discovery.Content.ReadAsStringAsync());
                Assert.Equal(276, discoveryJson.RootElement.GetProperty("repositoriesAvailable").GetInt32());
                Assert.Empty(fakeRemote.RequestedRepositoryIds);

                fakeRemote.IsOffline = true;
                Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.PostAsync($"/api/github/installations/{installationId}/discover", null)).StatusCode);
                fakeRemote.IsOffline = false;
                using (var afterFailedDiscovery = System.Text.Json.JsonDocument.Parse(await (await client.GetAsync($"/api/github/installations/{installationId}/repository-catalog?isAvailable=true&pageSize=100")).Content.ReadAsStringAsync()))
                {
                    Assert.Equal(276, afterFailedDiscovery.RootElement.GetProperty("totalCount").GetInt32());
                    Assert.Equal(0, afterFailedDiscovery.RootElement.GetProperty("summary").GetProperty("stale").GetInt32());
                }

                var catalog = await client.GetFromJsonAsync<System.Text.Json.JsonElement>($"/api/github/installations/{installationId}/repository-catalog?page=1&pageSize=25");
                Assert.Equal(276, catalog.GetProperty("totalCount").GetInt32());
                Assert.Equal(25, catalog.GetProperty("items").GetArrayLength());
                Assert.Equal(276, catalog.GetProperty("summary").GetProperty("available").GetInt32());
                Assert.Equal(0, catalog.GetProperty("summary").GetProperty("monitored").GetInt32());

                var monitoredIds = Enumerable.Range(0, 15).Select(index => 10_000L + index).ToArray();
                var monitor = await client.PutAsJsonAsync($"/api/github/installations/{installationId}/repositories/monitoring", new GitHubRepositoryMonitoringRequest(monitoredIds, true));
                Assert.Equal(HttpStatusCode.NoContent, monitor.StatusCode);
                fakeRemote.RequestedRepositoryIds.Clear();
                var monitoredSync = await client.PostAsync($"/api/github/installations/{installationId}/sync-monitored", null);
                monitoredSync.EnsureSuccessStatusCode();
                Assert.Equal(15, fakeRemote.RequestedRepositoryIds.Count);
                Assert.All(fakeRemote.RequestedRepositoryIds, id => Assert.Contains(id, monitoredIds));
                await AssertLatestRequestTotalAsync(client, installationId, "Monitored", 16);

                using var runs = System.Text.Json.JsonDocument.Parse(await (await client.GetAsync($"/api/github/installations/{installationId}/sync-runs?page=1&pageSize=20")).Content.ReadAsStringAsync());
                Assert.Equal("Monitored", runs.RootElement[0].GetProperty("mode").GetString());
                using var status = System.Text.Json.JsonDocument.Parse(await (await client.GetAsync($"/api/github/installations/{installationId}/sync-status")).Content.ReadAsStringAsync());
                Assert.Null(status.RootElement.GetProperty("lastGlobalSyncSuccessAtUtc").GetString());

                using var selected = await client.PostAsJsonAsync($"/api/github/installations/{installationId}/sync-selected",
                    new GitHubRecoveryRequest(monitoredIds.Take(2).ToArray()));
                selected.EnsureSuccessStatusCode();
                await AssertLatestRequestTotalAsync(client, installationId, "SelectedRepositories", 3);

                var project = new Project { Name = "Catalog project" };
                var directlyLinked = new Repository { Project = project, Path = Path.Combine(directory, "direct") };
                var componentOnly = new Repository { Path = Path.Combine(directory, "component") };
                var unrelated = new Repository { Path = Path.Combine(directory, "unrelated") };
                var component = new ProjectComponent { Project = project, Name = "Backend", Kind = ProjectComponentKind.Backend };
                await using (var database = factory.Services.GetRequiredService<IDbContextFactory<ControlCenterDbContext>>().CreateDbContext())
                {
                    database.Projects.Add(project);
                    database.Repositories.AddRange(directlyLinked, componentOnly, unrelated);
                    database.ProjectComponents.Add(component);
                    database.ProjectComponentRepositories.Add(new ProjectComponentRepository { Component = component, Repository = componentOnly });
                    database.RepositoryGitHubLinks.AddRange(
                        new RepositoryGitHubLink { Repository = directlyLinked, GitHubRepositoryId = 10_000, IsManuallyConfirmed = true },
                        new RepositoryGitHubLink { Repository = componentOnly, GitHubRepositoryId = 10_001, IsManuallyConfirmed = true },
                        new RepositoryGitHubLink { Repository = unrelated, GitHubRepositoryId = 10_002, IsManuallyConfirmed = true });
                    await database.SaveChangesAsync();
                }

                fakeRemote.RequestedRepositoryIds.Clear();
                var projectSync = await client.PostAsync($"/api/github/installations/{installationId}/projects/{project.Id}/sync", null);
                projectSync.EnsureSuccessStatusCode();
                Assert.Equal(new long[] { 10_000, 10_001 }, fakeRemote.RequestedRepositoryIds.Order().ToArray());
                using var scopedRuns = System.Text.Json.JsonDocument.Parse(await (await client.GetAsync($"/api/github/installations/{installationId}/sync-runs?page=1&pageSize=20")).Content.ReadAsStringAsync());
                Assert.Equal("Project", scopedRuns.RootElement[0].GetProperty("mode").GetString());
                Assert.Equal(project.Id, scopedRuns.RootElement[0].GetProperty("scopeProjectId").GetGuid());

                var unmonitor = await client.PutAsJsonAsync($"/api/github/installations/{installationId}/repositories/10000/monitoring", new GitHubRepositoryMonitoringInput(false));
                Assert.Equal(HttpStatusCode.NoContent, unmonitor.StatusCode);
                fakeRemote.ExcludedRepositoryIds.Add(10_002);
                fakeRemote.RepositoryCount = 277;
                fakeRemote.RemoteNames[10_276] = "octo/new-repo";
                fakeRemote.RemoteNames[10_004] = "octo/renamed-stable-id";
                Assert.True((await client.PostAsync($"/api/github/installations/{installationId}/discover", null)).IsSuccessStatusCode);
                using var finalCatalog = System.Text.Json.JsonDocument.Parse(await (await client.GetAsync($"/api/github/installations/{installationId}/repository-catalog?search=new-repo&pageSize=10")).Content.ReadAsStringAsync());
                Assert.Equal("octo/new-repo", finalCatalog.RootElement.GetProperty("items")[0].GetProperty("fullName").GetString());
                Assert.False(finalCatalog.RootElement.GetProperty("items")[0].GetProperty("isMonitored").GetBoolean());
                Assert.Equal(1, finalCatalog.RootElement.GetProperty("summary").GetProperty("unavailable").GetInt32());
                using var renamed = System.Text.Json.JsonDocument.Parse(await (await client.GetAsync($"/api/github/installations/{installationId}/repository-catalog?search=renamed-stable-id&pageSize=10")).Content.ReadAsStringAsync());
                Assert.Equal(10_004, renamed.RootElement.GetProperty("items")[0].GetProperty("gitHubId").GetInt64());
                Assert.True(renamed.RootElement.GetProperty("items")[0].GetProperty("isMonitored").GetBoolean());
                Assert.Equal(HttpStatusCode.NotFound, (await client.PutAsJsonAsync($"/api/github/installations/{installationId}/repositories/999999/monitoring", new GitHubRepositoryMonitoringInput(true))).StatusCode);
            }

            using (var restartedFactory = new GitHubApiFactory(databasePath, fakeRemote))
            using (var restartedClient = restartedFactory.CreateClient())
            {
                using var persisted = System.Text.Json.JsonDocument.Parse(await (await restartedClient.GetAsync($"/api/github/installations/{installationId}/repository-catalog?isMonitored=true&pageSize=100")).Content.ReadAsStringAsync());
                Assert.Equal(14, persisted.RootElement.GetProperty("totalCount").GetInt32());
                Assert.All(persisted.RootElement.GetProperty("items").EnumerateArray(), item => Assert.True(item.GetProperty("isMonitored").GetBoolean()));
            }
        }
        finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }

    [Fact]
    public async Task SelectedRecoveryCanRecoverFiveOfEightAndRetryAllRemainingFailures()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"dcc-github-recovery-outcomes-{Guid.NewGuid():N}"); Directory.CreateDirectory(directory);
        var fakeRemote = new FakeRemote { RepositoryCount = 8 };
        try
        {
            using var factory = new GitHubApiFactory(Path.Combine(directory, "api.db"), fakeRemote);
            using var client = factory.CreateClient();
            using var rsa = RSA.Create(2048);
            var created = await client.PostAsJsonAsync("/api/github/installations", new GitHubInstallationInput("recovery", 1, 2, rsa.ExportRSAPrivateKeyPem()));
            created.EnsureSuccessStatusCode();
            using var json = System.Text.Json.JsonDocument.Parse(await created.Content.ReadAsStringAsync());
            var installationId = json.RootElement.GetProperty("id").GetGuid();
            var ids = Enumerable.Range(0, 8).Select(index => 10_000L + index).ToArray();
            (await client.PostAsync($"/api/github/installations/{installationId}/sync", null)).EnsureSuccessStatusCode();
            await AssertLatestRequestTotalAsync(client, installationId, "Full", 9);
            var globalSuccessAt = await GetLastSuccessfulSyncAsync(client, installationId);

            fakeRemote.FailRepositoryIds = ids.ToHashSet();
            using (var failAll = await client.PostAsync($"/api/github/installations/{installationId}/sync", null))
                Assert.Equal(HttpStatusCode.OK, failAll.StatusCode);
            Assert.Equal(globalSuccessAt, await GetLastSuccessfulSyncAsync(client, installationId));

            fakeRemote.FailRepositoryIds = ids.Take(3).ToHashSet();
            var partial = await client.PostAsJsonAsync($"/api/github/installations/{installationId}/repositories/retry", new GitHubRecoveryRequest(ids));
            partial.EnsureSuccessStatusCode();
            using var partialJson = System.Text.Json.JsonDocument.Parse(await partial.Content.ReadAsStringAsync());
            Assert.Equal("PartialSuccess", partialJson.RootElement.GetProperty("state").GetString());
            Assert.Equal(5, partialJson.RootElement.GetProperty("repositoriesSucceeded").GetInt32());
            Assert.Equal(3, partialJson.RootElement.GetProperty("repositoriesFailed").GetInt32());
            Assert.Equal(globalSuccessAt, await GetLastSuccessfulSyncAsync(client, installationId));
            using var partialStatus = System.Text.Json.JsonDocument.Parse(await (await client.GetAsync($"/api/github/installations/{installationId}/sync-status")).Content.ReadAsStringAsync());
            Assert.Equal(3, partialStatus.RootElement.GetProperty("staleRepositoryCount").GetInt32());

            fakeRemote.FailRepositoryIds = ids.Take(3).ToHashSet();
            var remaining = await client.PostAsync($"/api/github/installations/{installationId}/retry-stale", null);
            remaining.EnsureSuccessStatusCode();
            using var remainingJson = System.Text.Json.JsonDocument.Parse(await remaining.Content.ReadAsStringAsync());
            Assert.Equal("Failed", remainingJson.RootElement.GetProperty("state").GetString());
            Assert.Equal(0, remainingJson.RootElement.GetProperty("repositoriesSucceeded").GetInt32());
            Assert.Equal(3, remainingJson.RootElement.GetProperty("repositoriesFailed").GetInt32());
            await AssertLatestRequestTotalAsync(client, installationId, "StaleRepositories", 4);
            using var finalStatus = System.Text.Json.JsonDocument.Parse(await (await client.GetAsync($"/api/github/installations/{installationId}/sync-status")).Content.ReadAsStringAsync());
            Assert.Equal(3, finalStatus.RootElement.GetProperty("staleRepositoryCount").GetInt32());
        }
        finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }

    [Fact]
    public async Task ConcurrentSyncForSameInstallationReturnsConflictAndOnlyOneRun()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"dcc-github-single-flight-{Guid.NewGuid():N}"); Directory.CreateDirectory(directory);
        var fakeRemote = new FakeRemote { RepositoryListGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously) };
        try
        {
            using var factory = new GitHubApiFactory(Path.Combine(directory, "api.db"), fakeRemote);
            using var client = factory.CreateClient();
            using var rsa = RSA.Create(2048);
            var created = await client.PostAsJsonAsync("/api/github/installations", new GitHubInstallationInput("single-flight", 1, 2, rsa.ExportRSAPrivateKeyPem()));
            created.EnsureSuccessStatusCode();
            using var json = System.Text.Json.JsonDocument.Parse(await created.Content.ReadAsStringAsync());
            var installationId = json.RootElement.GetProperty("id").GetGuid();

            var firstRequest = client.PostAsync($"/api/github/installations/{installationId}/sync", null);
            await fakeRemote.RepositoryListEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            var secondResponse = await client.PostAsync($"/api/github/installations/{installationId}/sync", null);
            Assert.Equal(HttpStatusCode.Conflict, secondResponse.StatusCode);
            fakeRemote.RepositoryListGate.SetResult();
            Assert.Equal(HttpStatusCode.OK, (await firstRequest).StatusCode);
            using var runs = System.Text.Json.JsonDocument.Parse(await (await client.GetAsync($"/api/github/installations/{installationId}/sync-runs")).Content.ReadAsStringAsync());
            Assert.Single(runs.RootElement.EnumerateArray());
        }
        finally { fakeRemote.RepositoryListGate.TrySetResult(); Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }

    [Fact]
    public async Task RestartMarksRunningRecoveryInterruptedAndKeepsAffectedCacheStale()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"dcc-github-interrupted-{Guid.NewGuid():N}"); Directory.CreateDirectory(directory);
        var databasePath = Path.Combine(directory, "api.db");
        var fakeRemote = new FakeRemote();
        Guid installationId; Guid runId;
        try
        {
            using (var firstFactory = new GitHubApiFactory(databasePath, fakeRemote))
            using (var client = firstFactory.CreateClient())
            using (var rsa = RSA.Create(2048))
            {
                var created = await client.PostAsJsonAsync("/api/github/installations", new GitHubInstallationInput("restart", 1, 2, rsa.ExportRSAPrivateKeyPem()));
                created.EnsureSuccessStatusCode();
                using var json = System.Text.Json.JsonDocument.Parse(await created.Content.ReadAsStringAsync());
                installationId = json.RootElement.GetProperty("id").GetGuid();
                runId = Guid.NewGuid();
                await using var database = firstFactory.Services.GetRequiredService<IDbContextFactory<ControlCenterDbContext>>().CreateDbContext();
                database.GitHubRepositories.Add(new GitHubRepository { GitHubId = 777, InstallationId = installationId, OwnerLogin = "octo", Name = "interrupted", FullName = "octo/interrupted", SyncedAtUtc = DateTimeOffset.UtcNow, LastSuccessfulSyncAtUtc = DateTimeOffset.UtcNow });
                database.GitHubItems.Add(new GitHubItem { GitHubRepositoryId = 777, Kind = GitHubItemKind.Branch, ExternalKey = "main", Title = "cached branch", SyncedAtUtc = DateTimeOffset.UtcNow });
                database.GitHubSyncRuns.Add(new GitHubSyncRun { Id = runId, InstallationId = installationId, CorrelationId = "simulated-interruption", Mode = GitHubSyncRunMode.SelectedRepositories, TargetRepositoryIdsJson = "[777]", StartedAtUtc = DateTimeOffset.UtcNow, State = GitHubSyncRunState.Running });
                await database.SaveChangesAsync();
            }

            using var restartedFactory = new GitHubApiFactory(databasePath, fakeRemote);
            using var restartedClient = restartedFactory.CreateClient();
            using var run = System.Text.Json.JsonDocument.Parse(await (await restartedClient.GetAsync($"/api/github/sync-runs/{runId}")).Content.ReadAsStringAsync());
            Assert.Equal("Interrupted", run.RootElement.GetProperty("state").GetString());
            Assert.NotNull(run.RootElement.GetProperty("completedAtUtc").GetString());
            using var repositories = System.Text.Json.JsonDocument.Parse(await (await restartedClient.GetAsync($"/api/github/repositories?installationId={installationId}")).Content.ReadAsStringAsync());
            Assert.True(repositories.RootElement[0].GetProperty("isStale").GetBoolean());
            Assert.True(repositories.RootElement[0].GetProperty("items")[0].GetProperty("isStale").GetBoolean());
            Assert.Empty(fakeRemote.RequestedRepositoryIds);
        }
        finally { Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }

    [Fact]
    public async Task CancelledSelectiveRecoveryRecordsCancelledAndRetainsStaleCache()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"dcc-github-cancel-retry-{Guid.NewGuid():N}"); Directory.CreateDirectory(directory);
        var fakeRemote = new FakeRemote { RepositoryCount = 3 };
        try
        {
            using var factory = new GitHubApiFactory(Path.Combine(directory, "api.db"), fakeRemote);
            using var client = factory.CreateClient();
            using var rsa = RSA.Create(2048);
            var created = await client.PostAsJsonAsync("/api/github/installations", new GitHubInstallationInput("cancel", 1, 2, rsa.ExportRSAPrivateKeyPem()));
            created.EnsureSuccessStatusCode();
            using var json = System.Text.Json.JsonDocument.Parse(await created.Content.ReadAsStringAsync());
            var installationId = json.RootElement.GetProperty("id").GetGuid();
            var ids = Enumerable.Range(0, 3).Select(index => 10_000L + index).ToArray();
            (await client.PostAsync($"/api/github/installations/{installationId}/sync", null)).EnsureSuccessStatusCode();
            fakeRemote.FailRepositoryIds = ids.ToHashSet();
            (await client.PostAsync($"/api/github/installations/{installationId}/sync", null)).EnsureSuccessStatusCode();

            fakeRemote.RepositoryListEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            fakeRemote.RepositoryListGate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/github/installations/{installationId}/sync-jobs/retry-selected") { Content = JsonContent.Create(new GitHubRecoveryRequest(ids)) };
            using var accepted = await client.SendAsync(request);
            Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
            using var acceptedJson = System.Text.Json.JsonDocument.Parse(await accepted.Content.ReadAsStringAsync());
            var jobId = acceptedJson.RootElement.GetProperty("jobId").GetGuid();
            await fakeRemote.RepositoryListEntered.Task.WaitAsync(TimeSpan.FromSeconds(10));
            using var cancel = await client.PostAsync($"/api/github/sync-jobs/{jobId}/cancel", null);
            Assert.Equal(HttpStatusCode.NoContent, cancel.StatusCode);
            fakeRemote.RepositoryListGate.SetResult();
            var deadline = DateTimeOffset.UtcNow.AddSeconds(10);
            string jobJson = "{}";
            while (DateTimeOffset.UtcNow < deadline)
            {
                jobJson = await (await client.GetAsync($"/api/github/sync-jobs/{jobId}")).Content.ReadAsStringAsync();
                using var polledJob = System.Text.Json.JsonDocument.Parse(jobJson);
                if (polledJob.RootElement.GetProperty("job").GetProperty("state").GetString() is "Cancelled" or "Interrupted") break;
                await Task.Delay(25);
            }
            using var finalJob = System.Text.Json.JsonDocument.Parse(jobJson);
            Assert.Equal("Cancelled", finalJob.RootElement.GetProperty("job").GetProperty("state").GetString());

            using var runs = System.Text.Json.JsonDocument.Parse(await (await client.GetAsync($"/api/github/installations/{installationId}/sync-runs?page=1&pageSize=10")).Content.ReadAsStringAsync());
            Assert.Equal("Cancelled", runs.RootElement[0].GetProperty("state").GetString());
            using var status = System.Text.Json.JsonDocument.Parse(await (await client.GetAsync($"/api/github/installations/{installationId}/sync-status")).Content.ReadAsStringAsync());
            Assert.False(status.RootElement.GetProperty("isRunning").GetBoolean());
            Assert.Equal(3, status.RootElement.GetProperty("staleRepositoryCount").GetInt32());
        }
        finally { fakeRemote.RepositoryListGate?.TrySetResult(); Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }

    [Fact]
    public async Task QueuedJobCanBeCancelledBeforeWorkerReadWithoutRemoteRequests()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"dcc-github-cancel-queued-{Guid.NewGuid():N}"); Directory.CreateDirectory(directory);
        var remote = new FakeRemote();
        var barrier = new AsyncGitHubTestBarrier(GitHubSyncJobTestPoint.WorkerReadyBeforeRead);
        try
        {
            using var factory = new GitHubApiFactory(Path.Combine(directory, "api.db"), remote, testHook: barrier);
            using var client = factory.CreateClient();
            using var rsa = RSA.Create(2048);
            var installationId = await CreateInstallationAsync(client, rsa);
            await barrier.Reached.Task.WaitAsync(TimeSpan.FromSeconds(5));
            using var accepted = await client.PostAsJsonAsync($"/api/github/installations/{installationId}/sync-jobs/full", new { });
            Assert.Equal(HttpStatusCode.Accepted, accepted.StatusCode);
            using var job = System.Text.Json.JsonDocument.Parse(await accepted.Content.ReadAsStringAsync());
            var id = job.RootElement.GetProperty("jobId").GetGuid();
            using var cancelled = await client.PostAsync($"/api/github/sync-jobs/{id}/cancel", null);
            Assert.Equal(HttpStatusCode.NoContent, cancelled.StatusCode);
            barrier.Release.TrySetResult();
            var final = await WaitForJobAsync(client, id);
            Assert.Equal("Cancelled", final);
            Assert.Equal(0, remote.RequestCount);
        }
        finally
        {
            barrier.Release.TrySetResult();
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (Directory.Exists(directory))
            {
                try { Directory.Delete(directory, true); }
                catch (IOException) { /* VSTest may retain the isolated SQLite handle until runner teardown. */ }
            }
        }
    }

    [Fact]
    public async Task CancellationDuringCredentialReadIsPropagatedWithoutRemoteRequest()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"dcc-github-cancel-credential-{Guid.NewGuid():N}"); Directory.CreateDirectory(directory);
        var remote = new FakeRemote();
        var keyStore = new FakeKeyStore { BlockReads = true };
        try
        {
            using var factory = new GitHubApiFactory(Path.Combine(directory, "api.db"), remote, keyStore: keyStore);
            using var client = factory.CreateClient();
            using var rsa = RSA.Create(2048);
            var installationId = await CreateInstallationAsync(client, rsa);
            using var accepted = await client.PostAsJsonAsync($"/api/github/installations/{installationId}/sync-jobs/full", new { });
            using var job = System.Text.Json.JsonDocument.Parse(await accepted.Content.ReadAsStringAsync());
            var id = job.RootElement.GetProperty("jobId").GetGuid();
            await keyStore.ReadEntered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            using var cancelled = await client.PostAsync($"/api/github/sync-jobs/{id}/cancel", null);
            Assert.Equal(HttpStatusCode.NoContent, cancelled.StatusCode);
            keyStore.ReadRelease.TrySetResult();
            Assert.Equal("Cancelled", await WaitForJobAsync(client, id));
            Assert.Equal(0, remote.RequestCount);
        }
        finally { keyStore.ReadRelease.TrySetResult(); Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }

    [Fact]
    public async Task CancellationRacingWithTerminalPersistenceProducesOneCoherentTerminalState()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"dcc-github-cancel-race-{Guid.NewGuid():N}"); Directory.CreateDirectory(directory);
        var remote = new FakeRemote();
        var barrier = new AsyncGitHubTestBarrier(GitHubSyncJobTestPoint.ResultsPersistedBeforeTerminalJobUpdate);
        try
        {
            using var factory = new GitHubApiFactory(Path.Combine(directory, "api.db"), remote, testHook: barrier);
            using var client = factory.CreateClient();
            using var rsa = RSA.Create(2048);
            var installationId = await CreateInstallationAsync(client, rsa);
            using var accepted = await client.PostAsJsonAsync($"/api/github/installations/{installationId}/sync-jobs/full", new { });
            using var job = System.Text.Json.JsonDocument.Parse(await accepted.Content.ReadAsStringAsync());
            var id = job.RootElement.GetProperty("jobId").GetGuid();
            await barrier.Reached.Task.WaitAsync(TimeSpan.FromSeconds(10));
            using var cancelled = await client.PostAsync($"/api/github/sync-jobs/{id}/cancel", null);
            Assert.Equal(HttpStatusCode.Conflict, cancelled.StatusCode);
            barrier.Release.TrySetResult();
            var final = await WaitForJobAsync(client, id);
            Assert.Equal("Succeeded", final);
            await using var db = await factory.Services.GetRequiredService<IDbContextFactory<ControlCenterDbContext>>().CreateDbContextAsync();
            var stored = await db.GitHubSyncJobs.SingleAsync(item => item.Id == id);
            Assert.Equal(final, stored.State.ToString());
            Assert.NotNull(stored.CompletedAtUtc);
            Assert.False(await db.GitHubSyncJobs.AnyAsync(item => item.Id == id && new[] { GitHubSyncJobState.Queued, GitHubSyncJobState.Running, GitHubSyncJobState.CancelRequested }.Contains(item.State)));
        }
        finally { barrier.Release.TrySetResult(); Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }

    private static async Task<Guid> CreateInstallationAsync(HttpClient client, RSA rsa)
    {
        using var created = await client.PostAsJsonAsync("/api/github/installations", new GitHubInstallationInput("Cancel test", 1, Random.Shared.Next(100, 100_000), rsa.ExportRSAPrivateKeyPem()));
        created.EnsureSuccessStatusCode();
        using var json = System.Text.Json.JsonDocument.Parse(await created.Content.ReadAsStringAsync());
        return json.RootElement.GetProperty("id").GetGuid();
    }

    private static async Task<string> WaitForJobAsync(HttpClient client, Guid id)
    {
        var deadline = DateTimeOffset.UtcNow.AddSeconds(10);
        while (DateTimeOffset.UtcNow < deadline)
        {
            using var status = System.Text.Json.JsonDocument.Parse(await (await client.GetAsync($"/api/github/sync-jobs/{id}")).Content.ReadAsStringAsync());
            var state = status.RootElement.GetProperty("job").GetProperty("state").GetString()!;
            if (state is "Succeeded" or "PartialSuccess" or "Failed" or "Cancelled" or "Interrupted") return state;
            await Task.Delay(20);
        }
        throw new TimeoutException($"GitHub sync job {id} did not reach a terminal state.");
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

    private static async Task AssertLatestRequestTotalAsync(HttpClient client, Guid installationId, string mode, int expected)
    {
        var runs = await client.GetFromJsonAsync<System.Text.Json.JsonElement>($"/api/github/installations/{installationId}/sync-runs");
        var run = runs[0];
        Assert.Equal(mode, run.GetProperty("mode").GetString());
        Assert.Equal(expected, run.GetProperty("httpRequestCount").GetInt32());
        var operations = await client.GetFromJsonAsync<System.Text.Json.JsonElement>(
            $"/api/github/sync-runs/{run.GetProperty("id").GetGuid()}/operations");
        Assert.Equal(expected, operations.GetProperty("items").EnumerateArray().Sum(operation => operation.GetProperty("requestCount").GetInt32()));
    }

    private sealed class GitHubApiFactory(string path, FakeRemote remote, TimeProvider? timeProvider = null, int maxConcurrentRepositories = 3, IGitHubSyncJobTestHook? testHook = null, FakeKeyStore? keyStore = null, IInterceptor? persistenceInterceptor = null, IInterceptor? secondaryPersistenceInterceptor = null) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            TestingSqliteDatabase.ConfigureHost(builder, path);
            builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["GitHubSync:MaxConcurrentRepositories"] = maxConcurrentRepositories.ToString(System.Globalization.CultureInfo.InvariantCulture) }));
            builder.ConfigureLogging(logging => logging.ClearProviders());
            builder.ConfigureServices(services =>
            {
                services.RemoveAll<TimeProvider>(); services.AddSingleton(timeProvider ?? TimeProvider.System);
                services.RemoveAll<IGitHubPrivateKeyStore>(); services.AddSingleton<IGitHubPrivateKeyStore>(keyStore ?? new FakeKeyStore());
                services.RemoveAll<IGitHubRemoteClientFactory>(); services.AddSingleton<IGitHubRemoteClientFactory>(remote);
                if (testHook is not null) { services.RemoveAll<IGitHubSyncJobTestHook>(); services.AddSingleton(testHook); }
                if (persistenceInterceptor is not null) services.AddSingleton(persistenceInterceptor);
                if (secondaryPersistenceInterceptor is not null) services.AddSingleton(secondaryPersistenceInterceptor);
            });
        }
    }

    private sealed class FakeKeyStore : IGitHubPrivateKeyStore
    {
        private readonly Dictionary<Guid, string> _keys = [];
        public bool BlockReads { get; init; }
        public TaskCompletionSource ReadEntered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ReadRelease { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task StoreAsync(Guid installationId, string privateKeyPem, CancellationToken cancellationToken) { _keys[installationId] = privateKeyPem; return Task.CompletedTask; }
        public async Task<string?> ReadAsync(Guid installationId, CancellationToken cancellationToken)
        {
            if (BlockReads) { ReadEntered.TrySetResult(); await ReadRelease.Task.WaitAsync(cancellationToken); }
            return _keys.GetValueOrDefault(installationId);
        }
        public Task DeleteAsync(Guid installationId, CancellationToken cancellationToken) { _keys.Remove(installationId); return Task.CompletedTask; }
    }

    private sealed class FakeRemote : IGitHubRemoteClientFactory, IGitHubRemoteClient
    {
        private Action<GitHubHttpAttempt>? _diagnostics;
        private readonly object _requestedIdsLock = new();
        private int _requestCount;
        public int RequestCount => Volatile.Read(ref _requestCount);
        public bool IsOffline { get; set; }
        public bool FailRepositoryItems { get; set; }
        public int RepositoryCount { get; set; } = 1;
        public TimeSpan RepositoryItemsDelay { get; set; }
        private int _activeRepositoryReads;
        private int _maxConcurrentRepositoryReads;
        public int MaxConcurrentRepositoryReads => Volatile.Read(ref _maxConcurrentRepositoryReads);
        public HashSet<long> FailRepositoryIds { get; set; } = [];
        public HashSet<long> ExcludedRepositoryIds { get; set; } = [];
        public Dictionary<long, string> RemoteNames { get; } = [];
        public int RepositoryListRequests { get; private set; }
        public HashSet<long> RequestedRepositoryIds { get; } = [];
        public TaskCompletionSource? RepositoryListGate { get; set; }
        public TaskCompletionSource RepositoryListEntered { get; set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource? RepositoryItemsGate { get; set; }
        public TaskCompletionSource RepositoryItemsEntered { get; set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public IReadOnlyList<RemoteGitHubItem> AdditionalItems { get; set; } = [];
        public IGitHubRemoteClient Create(long appId, long installationId, string privateKeyPem, Action<GitHubHttpAttempt>? diagnostics = null, string? correlationId = null) { _diagnostics = attempt => { Interlocked.Increment(ref _requestCount); diagnostics?.Invoke(attempt); }; return this; }
        public async Task<IReadOnlyList<RemoteGitHubRepository>> GetInstallationRepositoriesAsync(CancellationToken cancellationToken)
        {
            RepositoryListRequests++;
            _diagnostics?.Invoke(new("ListInstallationRepositories", null, "GET", IsOffline ? null : 200, 3, 1, IsOffline ? "Failed" : "Succeeded", IsOffline ? GitHubSyncErrorCategory.NetworkError : null, IsOffline ? "No se pudo establecer conexión con GitHub." : null, "test-request-1", null, null, null, null, null, null));
            RepositoryListEntered.TrySetResult();
            if (RepositoryListGate is not null) await RepositoryListGate.Task.WaitAsync(cancellationToken);
            if (IsOffline) throw new GitHubRemoteException(GitHubConnectionState.Offline, "simulated offline", category: GitHubSyncErrorCategory.NetworkError, operation: "ListInstallationRepositories");
            var repositories = RepositoryCount == 1
                ? [new RemoteGitHubRepository(44, "octo", "private-renamed", "octo/private-renamed", true, "main", DateTimeOffset.UtcNow)]
                : Enumerable.Range(0, RepositoryCount).Select(index => new RemoteGitHubRepository(10_000 + index, "octo", $"repo-{index:000}", $"octo/repo-{index:000}", true, "main", DateTimeOffset.UtcNow)).ToArray();
            return repositories.Where(repository => !ExcludedRepositoryIds.Contains(repository.Id)).Select(repository =>
            {
                if (!RemoteNames.TryGetValue(repository.Id, out var fullName)) return repository with { IsArchived = repository.Id % 2 == 0, HtmlUrl = $"https://github.com/{repository.FullName}", CreatedAtUtc = DateTimeOffset.UtcNow.AddYears(-2), PushedAtUtc = DateTimeOffset.UtcNow };
                var parts = fullName.Split('/', 2);
                return repository with { Owner = parts[0], Name = parts[^1], FullName = fullName, IsArchived = repository.Id % 2 == 0, HtmlUrl = $"https://github.com/{fullName}" };
            }).ToArray();
        }
        public async Task<IReadOnlyList<RemoteGitHubItem>> GetRepositoryItemsAsync(string owner, string repository, CancellationToken cancellationToken, long? gitHubRepositoryId = null)
        {
            var active = Interlocked.Increment(ref _activeRepositoryReads);
            InterlockedExtensions.Max(ref _maxConcurrentRepositoryReads, active);
            try
            {
            if (RepositoryItemsDelay > TimeSpan.Zero) await Task.Delay(RepositoryItemsDelay, cancellationToken);
            RepositoryItemsEntered.TrySetResult();
            if (RepositoryItemsGate is not null) await RepositoryItemsGate.Task.WaitAsync(cancellationToken);
            if (gitHubRepositoryId is { } requestedId) lock (_requestedIdsLock) RequestedRepositoryIds.Add(requestedId);
            var shouldFail = IsOffline || FailRepositoryItems || (gitHubRepositoryId is { } id && FailRepositoryIds.Contains(id));
            _diagnostics?.Invoke(new("GetRepositoryItems", gitHubRepositoryId, "GET", shouldFail ? null : 200, 3, 1, shouldFail ? "Failed" : "Succeeded", shouldFail ? GitHubSyncErrorCategory.NetworkError : null, shouldFail ? "No se pudo establecer conexión con GitHub." : null, "test-request-2", null, null, null, null, null, null));
            if (shouldFail) throw new GitHubRemoteException(GitHubConnectionState.Offline, "simulated offline", category: GitHubSyncErrorCategory.NetworkError, operation: "GetRepositoryItems");
            return new[] {
                new RemoteGitHubItem(GitHubItemKind.WorkflowRun, "99", "CI token=ghp_aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa", "in_progress", "abc", "main", "https://github.com/octo/private-renamed/actions/runs/99", DateTimeOffset.UtcNow),
                new RemoteGitHubItem(GitHubItemKind.Branch, "ABC-123-feature", "ABC-123-feature", null, "abc", "ABC-123-feature", null, DateTimeOffset.UtcNow),
                new RemoteGitHubItem(GitHubItemKind.PullRequest, "100", "ABC-123: implement", "open", "abc", "ABC-123-feature", null, DateTimeOffset.UtcNow)
            }.Concat(AdditionalItems).ToArray();
            }
            finally { Interlocked.Decrement(ref _activeRepositoryReads); }
        }
    }

    private static class InterlockedExtensions
    {
        public static void Max(ref int location, int value)
        {
            var current = Volatile.Read(ref location);
            while (value > current)
            {
                var observed = Interlocked.CompareExchange(ref location, value, current);
                if (observed == current) return;
                current = observed;
            }
        }
        public static void Max(ref long location, long value)
        {
            var current = Volatile.Read(ref location);
            while (value > current)
            {
                var observed = Interlocked.CompareExchange(ref location, value, current);
                if (observed == current) return;
                current = observed;
            }
        }
    }

    private sealed class TestClock(DateTimeOffset now) : TimeProvider
    {
        private DateTimeOffset _now = now;
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan delta) => _now += delta;
    }
}
