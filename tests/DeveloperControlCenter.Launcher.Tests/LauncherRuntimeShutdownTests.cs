using System.Security.Cryptography;
using DeveloperControlCenter.Api;
using DeveloperControlCenter.Application.GitHub;
using DeveloperControlCenter.Domain;
using DeveloperControlCenter.Infrastructure.GitHub;
using DeveloperControlCenter.Infrastructure.Persistence;
using DeveloperControlCenter.Launcher;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace DeveloperControlCenter.Launcher.Tests;

public sealed class LauncherRuntimeShutdownTests
{
    [Fact]
    public async Task RuntimeExitStopsActiveGitHubWorkerReleasesDatabaseLockAndRestartsWithoutResume()
    {
        var root = Path.Combine(Path.GetTempPath(), "dcc-launcher-cancel-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        var dbPath = Path.Combine(root, "launcher-test.db");
        var remote = new BlockingGitHubRemote();
        var keys = new TemporaryGitHubKeyStore();
        var shutdownBarrier = new RuntimeShutdownBarrier();
        var config = new Dictionary<string, string?>
        {
            ["Database:Profile"] = "Testing",
            ["Database:TestingPath"] = dbPath,
            ["Database:TestingRoot"] = root,
            ["GitHubSync:ParallelJobs"] = "1"
        };
        ApiHostOptions Options(BlockingGitHubRemote selectedRemote) => new(
            LauncherMode: true,
            LoopbackPort: 0,
            ContentRootPath: AppContext.BaseDirectory,
            EnvironmentName: "Testing",
            ConfigurationOverrides: config,
            ConfigureTestingServices: services =>
            {
                services.AddSingleton<IGitHubPrivateKeyStore>(keys);
                services.AddSingleton<IGitHubRemoteClientFactory>(selectedRemote);
                services.AddSingleton<IGitHubSyncJobTestHook>(shutdownBarrier);
            });

        var runtime = new LauncherRuntime(Options(remote), startInstancePipe: false);
        try
        {
            await runtime.StartAsync("", CancellationToken.None);
            Assert.True(runtime.HostStarted);
            Assert.True(runtime.HostReady);
            Assert.Contains(runtime.ListenerAddresses, address => address.StartsWith("http://127.0.0.1:", StringComparison.Ordinal));
            var services = Assert.IsAssignableFrom<IServiceProvider>(runtime.Services);
            var location = services.GetRequiredService<SqliteDatabaseLocation>();
            Assert.Equal(Path.GetFullPath(dbPath), location.AbsolutePath);

            using var rsa = RSA.Create(2048);
            GitHubInstallationView installation;
            using (var scope = services.CreateScope())
                installation = await scope.ServiceProvider.GetRequiredService<IGitHubApplicationService>()
                    .SaveInstallationAsync(new GitHubInstallationInput("Runtime shutdown test", 1, 887001, rsa.ExportRSAPrivateKeyPem()), CancellationToken.None);
            var queue = services.GetRequiredService<GitHubSyncJobQueue>();
            var job = await queue.EnqueueAsync(new GitHubSyncJobRequest(installation.Id, "Full"), null, CancellationToken.None);
            await remote.RepositoriesRequested.Task.WaitAsync(TimeSpan.FromSeconds(15));

            var stop = runtime.StopAsync();
            await shutdownBarrier.Reached.Task.WaitAsync(TimeSpan.FromSeconds(15));
            await Assert.ThrowsAsync<GitHubSyncQueueFullException>(() => queue.EnqueueAsync(
                new GitHubSyncJobRequest(installation.Id, "Full"), null, CancellationToken.None));
            shutdownBarrier.Release.TrySetResult();
            await stop.WaitAsync(TimeSpan.FromSeconds(15));
            Assert.False(runtime.HostStarted);
            Assert.False(runtime.DatabaseLockHeld);
            using (SqliteDatabaseLock.Acquire(location)) { }
            Assert.Equal(1, remote.RepositoryListRequests);

            var restarted = new LauncherRuntime(Options(new BlockingGitHubRemote()), startInstancePipe: false);
            await restarted.StartAsync("", CancellationToken.None);
            try
            {
                var restartedServices = Assert.IsAssignableFrom<IServiceProvider>(restarted.Services);
                var factory = restartedServices.GetRequiredService<IDbContextFactory<ControlCenterDbContext>>();
                await using var db = await factory.CreateDbContextAsync();
                var persisted = await db.GitHubSyncJobs.SingleAsync(item => item.Id == job.JobId);
                Assert.Contains(persisted.State, new[] { GitHubSyncJobState.Cancelled, GitHubSyncJobState.Interrupted });
                Assert.Equal(0, await db.GitHubSyncJobs.CountAsync(item => new[] { GitHubSyncJobState.Queued, GitHubSyncJobState.Running, GitHubSyncJobState.CancelRequested }.Contains(item.State)));
                Assert.Equal(0, await db.GitHubSyncRuns.CountAsync(item => item.State == GitHubSyncRunState.Running));
            }
            finally { await restarted.StopAsync(); }

            await using var checkConnection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = dbPath, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
            await checkConnection.OpenAsync();
            await using var check = checkConnection.CreateCommand();
            check.CommandText = "PRAGMA integrity_check";
            Assert.Equal("ok", Convert.ToString(await check.ExecuteScalarAsync()));
            check.CommandText = "PRAGMA foreign_key_check";
            await using var reader = await check.ExecuteReaderAsync();
            Assert.False(await reader.ReadAsync());
        }
        finally
        {
            await runtime.StopAsync();
            SqliteConnection.ClearAllPools();
            // The test runner may retain a native SQLite handle until process teardown on Windows.
            // Keep this synthetic database rather than turning a completed shutdown assertion into a cleanup failure.
        }
    }

    private sealed class TemporaryGitHubKeyStore : IGitHubPrivateKeyStore
    {
        private readonly Dictionary<Guid, string> _values = [];
        public Task StoreAsync(Guid installationId, string privateKeyPem, CancellationToken cancellationToken) { _values[installationId] = privateKeyPem; return Task.CompletedTask; }
        public Task<string?> ReadAsync(Guid installationId, CancellationToken cancellationToken) => Task.FromResult(_values.GetValueOrDefault(installationId));
        public Task DeleteAsync(Guid installationId, CancellationToken cancellationToken) { _values.Remove(installationId); return Task.CompletedTask; }
    }

    private sealed class RuntimeShutdownBarrier : IGitHubSyncJobTestHook
    {
        public TaskCompletionSource Reached { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async Task ReachAsync(GitHubSyncJobTestPoint point, Guid jobId, CancellationToken cancellationToken)
        {
            if (point != GitHubSyncJobTestPoint.QueueStoppingBeforeDrain) return;
            Reached.TrySetResult();
            await Release.Task.WaitAsync(cancellationToken);
        }
    }

    private sealed class BlockingGitHubRemote : IGitHubRemoteClientFactory, IGitHubRemoteClient
    {
        public TaskCompletionSource RepositoriesRequested { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int RepositoryListRequests { get; private set; }
        public IGitHubRemoteClient Create(long appId, long installationId, string privateKeyPem, Action<GitHubHttpAttempt>? diagnostics = null, string? correlationId = null) => this;
        public async Task<IReadOnlyList<RemoteGitHubRepository>> GetInstallationRepositoriesAsync(CancellationToken cancellationToken)
        {
            RepositoryListRequests++;
            RepositoriesRequested.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return [];
        }
        public Task<IReadOnlyList<RemoteGitHubItem>> GetRepositoryItemsAsync(string owner, string repository, CancellationToken cancellationToken, long? gitHubRepositoryId = null) => Task.FromResult<IReadOnlyList<RemoteGitHubItem>>([]);
    }
}
