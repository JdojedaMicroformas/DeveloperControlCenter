using DeveloperControlCenter.Api;
using DeveloperControlCenter.Application.Inventory;
using DeveloperControlCenter.Domain;
using DeveloperControlCenter.Infrastructure.Inventory;
using DeveloperControlCenter.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;

namespace DeveloperControlCenter.IntegrationTests;

public sealed class InventoryAutoScanSchedulerTests
{
    [Fact]
    public void Configuration_rules_disable_auto_scan_in_testing_by_default_and_clamp_intervals()
    {
        var defaultConfig = new ConfigurationBuilder().Build();
        Assert.False(InventoryAutoScanScheduler.ShouldRun(defaultConfig, new FakeHostEnvironment("Testing")));
        Assert.True(InventoryAutoScanScheduler.ShouldRun(defaultConfig, new FakeHostEnvironment(Environments.Production)));
        Assert.True(InventoryAutoScanScheduler.ShouldRun(defaultConfig, new FakeHostEnvironment(Environments.Development)));

        var explicitEnableInTesting = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Automation:EnableInTesting"] = "true" })
            .Build();
        Assert.True(InventoryAutoScanScheduler.ShouldRun(explicitEnableInTesting, new FakeHostEnvironment("Testing")));

        var explicitDisable = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Automation:EnableLocalAutoScan"] = "false" })
            .Build();
        Assert.False(InventoryAutoScanScheduler.ShouldRun(explicitDisable, new FakeHostEnvironment(Environments.Production)));

        var clampedConfig = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Automation:LocalScanIntervalMinutes"] = "0",
                ["Automation:InitialScanDelaySeconds"] = "99999"
            })
            .Build();
        Assert.Equal(TimeSpan.FromMinutes(1), InventoryAutoScanScheduler.ResolveInterval(clampedConfig));
        Assert.Equal(TimeSpan.FromSeconds(3600), InventoryAutoScanScheduler.ResolveInitialDelay(clampedConfig));
    }

    [Fact]
    public async Task RunCycleAsync_scans_configured_roots_and_updates_inventory_without_manual_trigger()
    {
        var testPath = Path.Combine(Path.GetTempPath(), $"dcc-autoscan-{Guid.NewGuid():N}");
        var scanRootPath = Path.Combine(testPath, "workspace");
        var repoPath = Path.Combine(scanRootPath, "sample-repo");
        Directory.CreateDirectory(repoPath);

        var discovery = new FakeRepositoryDiscovery(repoPath);
        using var factory = new AutoScanApiFactory(Path.Combine(testPath, "autoscan.db"), discovery);
        using var client = factory.CreateClient();

        Guid rootId;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ControlCenterDbContext>();
            var root = new ScanRoot { Path = scanRootPath, Name = "workspace", IsAccessible = true };
            db.ScanRoots.Add(root);
            await db.SaveChangesAsync();
            rootId = root.Id;
        }

        var scheduler = factory.Services.GetServices<IHostedService>()
            .OfType<InventoryAutoScanScheduler>()
            .Single();

        var scannedRoots = await scheduler.RunCycleAsync(CancellationToken.None);

        Assert.Equal(1, scannedRoots);
        Assert.Equal(1, discovery.ScanCalls);

        await using (var verifyScope = factory.Services.CreateAsyncScope())
        {
            var db = verifyScope.ServiceProvider.GetRequiredService<ControlCenterDbContext>();
            var persistedRoot = await db.ScanRoots.SingleAsync(item => item.Id == rootId);
            Assert.NotNull(persistedRoot.LastScannedAtUtc);

            var persistedRepo = await db.Repositories.SingleAsync();
            Assert.Equal(Path.TrimEndingDirectorySeparator(Path.GetFullPath(repoPath)), persistedRepo.Path);
            Assert.Equal("main", persistedRepo.CurrentBranch);
            Assert.Equal(RepositoryStatus.Dirty, persistedRepo.Status);
        }

        client.Dispose();
        factory.Dispose();
        SqliteConnection.ClearAllPools();
        Directory.Delete(testPath, recursive: true);
    }

    private sealed class AutoScanApiFactory(string databasePath, IRepositoryDiscovery discovery) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            TestingSqliteDatabase.ConfigureHost(builder, databasePath);
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IRepositoryDiscovery>();
                services.AddSingleton(discovery);
            });
        }
    }

    private sealed class FakeRepositoryDiscovery(string repoPath) : IRepositoryDiscovery
    {
        public int ScanCalls { get; private set; }

        public Task<DiscoveryResult> ScanAsync(ScanRoot root, CancellationToken cancellationToken)
        {
            ScanCalls++;
            var snapshot = new RepositorySnapshot(
                Path: repoPath,
                RemoteUrl: "https://github.com/example/sample-repo.git",
                CurrentBranch: "main",
                LastCommitSha: "abc1234",
                LastCommitMessage: "test commit",
                LastCommitAtUtc: DateTimeOffset.UtcNow,
                Status: RepositoryStatus.Dirty,
                Kind: RepositoryKind.Normal,
                Technologies: [".NET"],
                Remotes: [new RepositoryRemoteSnapshot("origin", "https://github.com/example/sample-repo.git", true, true)]);
            return Task.FromResult(new DiscoveryResult(true, [snapshot], []));
        }
    }

    private sealed class FakeHostEnvironment(string environmentName) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = environmentName;
        public string ApplicationName { get; set; } = "DeveloperControlCenter.Api";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
