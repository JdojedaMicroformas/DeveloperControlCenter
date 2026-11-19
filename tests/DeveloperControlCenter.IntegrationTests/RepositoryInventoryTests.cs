using System.Diagnostics;
using System.Text.Json;
using DeveloperControlCenter.Application.Inventory;
using DeveloperControlCenter.Domain;
using DeveloperControlCenter.Infrastructure.Inventory;
using DeveloperControlCenter.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace DeveloperControlCenter.IntegrationTests;

public sealed class RepositoryInventoryTests
{
    [Fact]
    public async Task Discovers_normal_repository_remote_branch_and_commit()
    {
        await using var harness = await InventoryHarness.CreateAsync();
        var repositoryPath = await harness.CreateRepositoryAsync("normal");
        RunGit(repositoryPath, "remote", "add", "origin", "https://builder:secret@example.invalid/team/normal.git?access_token=private&view=tree");

        await harness.ScanAsync();

        var repository = Assert.Single(await harness.GetRepositoriesAsync());
        Assert.Equal(Path.GetFullPath(repositoryPath), repository.Path, StringComparer.OrdinalIgnoreCase);
        Assert.Equal("https://example.invalid/team/normal.git?view=tree", repository.RemoteUrl);
        Assert.Equal("main", repository.CurrentBranch);
        Assert.NotNull(repository.LastCommitSha);
        Assert.Equal(RepositoryStatus.Clean, repository.Status);
        Assert.Equal(RepositoryKind.Normal, repository.Kind);
    }

    [Fact]
    public async Task Inventory_persists_multiple_remotes_and_preserves_them_on_repeated_scan()
    {
        await using var harness = await InventoryHarness.CreateAsync();
        var repositoryPath = await harness.CreateRepositoryAsync("multiple-remotes");
        RunGit(repositoryPath, "remote", "add", "origin", "https://github.com/acme/app.git");
        RunGit(repositoryPath, "remote", "add", "upstream", "git@github.com:upstream/app.git");

        await harness.ScanAsync();
        await harness.ScanAsync();

        var repository = Assert.Single(await harness.GetRepositoriesAsync());
        Assert.Equal(2, repository.Remotes.Count);
        Assert.Contains(repository.Remotes, remote => remote.Name == "origin" && remote.Url == "https://github.com/acme/app.git" && remote.IsFetch && remote.IsPush);
        Assert.Contains(repository.Remotes, remote => remote.Name == "upstream" && remote.Url == "git@github.com:upstream/app.git" && remote.IsFetch && remote.IsPush);
    }

    [Fact]
    public async Task Discovers_repository_without_remote_and_reports_uncommitted_changes()
    {
        await using var harness = await InventoryHarness.CreateAsync();
        var repositoryPath = await harness.CreateRepositoryAsync("dirty");
        await File.WriteAllTextAsync(Path.Combine(repositoryPath, "uncommitted.txt"), "local change");

        await harness.ScanAsync();

        var repository = Assert.Single(await harness.GetRepositoriesAsync());
        Assert.Null(repository.RemoteUrl);
        Assert.Equal(RepositoryStatus.Dirty, repository.Status);
    }

    [Fact]
    public async Task Discovers_nested_repositories_and_worktrees()
    {
        await using var harness = await InventoryHarness.CreateAsync();
        var outerPath = await harness.CreateRepositoryAsync("outer");
        var nestedPath = Path.Combine(outerPath, "nested");
        Directory.CreateDirectory(nestedPath);
        await harness.InitializeRepositoryAsync(nestedPath);
        var worktreePath = Path.Combine(harness.RootPath, "linked-worktree");
        RunGit(outerPath, "worktree", "add", "-b", "inventory-test", worktreePath);

        await harness.ScanAsync();

        var repositories = await harness.GetRepositoriesAsync();
        Assert.Equal(3, repositories.Count);
        Assert.Contains(repositories, repository => repository.Kind == RepositoryKind.Worktree && string.Equals(repository.Path, worktreePath, StringComparison.OrdinalIgnoreCase));
        Assert.Contains(repositories, repository => string.Equals(repository.Path, nestedPath, StringComparison.OrdinalIgnoreCase));
        RunGit(outerPath, "worktree", "remove", "--force", worktreePath);
    }

    [Fact]
    public async Task Repeated_scans_do_not_duplicate_and_sqlite_recovers_after_restart()
    {
        var harness = await InventoryHarness.CreateAsync();
        var repositoryPath = await harness.CreateRepositoryAsync("repeat");
        await harness.ScanAsync();
        await harness.ScanAsync();
        var repositoryId = await harness.GetRepositoryIdAsync(repositoryPath);
        var rootId = harness.RootId;
        await harness.CloseAsync();

        await using var restarted = await InventoryHarness.ReopenAsync(harness.BasePath, rootId);
        var recovered = await restarted.GetRepositoryAsync(repositoryId);

        Assert.Equal(Path.GetFullPath(repositoryPath), recovered.Path, StringComparer.OrdinalIgnoreCase);
        Assert.Equal(RepositoryStatus.Clean, recovered.Status);
        Assert.Single(await restarted.GetRepositoriesAsync());
    }

    [Fact]
    public async Task Concurrent_scans_of_a_root_are_serialized_without_duplicates()
    {
        await using var harness = await InventoryHarness.CreateAsync();
        await harness.CreateRepositoryAsync("concurrent");
        var first = harness.StartScan();
        var second = harness.StartScan();

        var firstResult = await WaitForCompletionAsync(harness.Coordinator, first.Id);
        var secondResult = await WaitForCompletionAsync(harness.Coordinator, second.Id);

        Assert.Equal("completed", firstResult.Status);
        Assert.Equal("completed", secondResult.Status);
        Assert.Single(await harness.GetRepositoriesAsync());
    }

    [Fact]
    public async Task Inaccessible_root_does_not_remove_previously_discovered_data()
    {
        await using var harness = await InventoryHarness.CreateAsync();
        var repositoryPath = await harness.CreateRepositoryAsync("preserved");
        await harness.ScanAsync();
        var movedRoot = harness.RootPath + "-offline";
        Directory.Move(harness.RootPath, movedRoot);

        var job = await harness.ScanAsync();
        var repository = await harness.GetRepositoryAsync(repositoryPath);
        var root = await harness.GetRootAsync();

        Assert.Equal("failed", job.Status);
        Assert.False(root.IsAccessible);
        Assert.True(repository.IsAccessible);
        Assert.Equal(RepositoryStatus.Clean, repository.Status);
    }

    [Fact]
    public async Task Moved_repository_is_kept_as_missing_and_added_at_its_new_path()
    {
        await using var harness = await InventoryHarness.CreateAsync();
        var oldPath = await harness.CreateRepositoryAsync("before-move");
        await harness.ScanAsync();
        var newPath = Path.Combine(harness.RootPath, "after-move");
        Directory.Move(oldPath, newPath);

        await harness.ScanAsync();

        var repositories = await harness.GetRepositoriesAsync();
        Assert.Equal(2, repositories.Count);
        Assert.Contains(repositories, repository => string.Equals(repository.Path, oldPath, StringComparison.OrdinalIgnoreCase) && repository.Status == RepositoryStatus.Missing);
        Assert.Contains(repositories, repository => string.Equals(repository.Path, newPath, StringComparison.OrdinalIgnoreCase) && repository.IsAccessible);
    }

    [Fact]
    public async Task Detects_technology_configuration_without_running_scripts()
    {
        await using var harness = await InventoryHarness.CreateAsync();
        var repositoryPath = await harness.CreateRepositoryAsync("package");
        var marker = Path.Combine(harness.BasePath, "postinstall-ran.txt");
        var package = JsonSerializer.Serialize(new { scripts = new { postinstall = $"echo executed > {marker.Replace("\\", "/")}" }, dependencies = new { react = "19.0.0" } });
        await File.WriteAllTextAsync(Path.Combine(repositoryPath, "package.json"), package);

        await harness.ScanAsync();

        var repository = Assert.Single(await harness.GetRepositoriesAsync());
        Assert.Contains(repository.Technologies, technology => technology.Name == "Node.js");
        Assert.Contains(repository.Technologies, technology => technology.Name == "React");
        Assert.False(File.Exists(marker));
    }

    [Fact]
    public async Task Missing_or_inaccessible_directory_is_reported_without_throwing()
    {
        await using var harness = await InventoryHarness.CreateAsync();
        var missing = harness.RootPath + "-missing";
        var result = await new RepositoryDiscoveryService().ScanAsync(new ScanRoot { Path = missing }, CancellationToken.None);

        Assert.False(result.RootAccessible);
        Assert.NotEmpty(result.Issues);
    }

    [Fact]
    public async Task Partially_inaccessible_repository_is_identified_without_removing_its_record()
    {
        await using var harness = await InventoryHarness.CreateAsync(new PartialDiscovery());
        var repositoryPath = Path.Combine(harness.RootPath, "inaccessible-repo");
        Directory.CreateDirectory(repositoryPath);
        await harness.AddRepositoryAsync(repositoryPath);

        var scan = await harness.ScanAsync();
        var repository = await harness.GetRepositoryAsync(repositoryPath);

        Assert.Equal("partial", scan.Status);
        Assert.False(repository.IsAccessible);
        Assert.Equal(RepositoryStatus.Unavailable, repository.Status);
        Assert.Single(await harness.GetRepositoriesAsync());
    }

    [Fact]
    public async Task Configured_directory_limit_stops_the_walk_and_marks_scan_partial()
    {
        await using var harness = await InventoryHarness.CreateAsync(maxDirectories: 1);
        await harness.CreateRepositoryAsync("nested");

        var scan = await harness.ScanAsync();

        Assert.Equal("partial", scan.Status);
        Assert.Contains(scan.Issues, issue => issue.Message.Contains("límite", StringComparison.OrdinalIgnoreCase));
        Assert.Empty(await harness.GetRepositoriesAsync());
    }

    [Fact]
    public async Task Configured_depth_limit_stops_before_deeper_repositories()
    {
        await using var harness = await InventoryHarness.CreateAsync(maxDepth: 1);
        var outerPath = await harness.CreateRepositoryAsync("outer");
        var nestedPath = Path.Combine(outerPath, "nested");
        Directory.CreateDirectory(nestedPath);
        await harness.InitializeRepositoryAsync(nestedPath);

        await harness.ScanAsync();

        var repositories = await harness.GetRepositoriesAsync();
        Assert.Single(repositories);
        Assert.DoesNotContain(repositories, repository => string.Equals(repository.Path, nestedPath, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Does_not_traverse_a_directory_link_by_default()
    {
        await using var harness = await InventoryHarness.CreateAsync();
        var externalPath = Path.Combine(harness.BasePath, "external-repository");
        Directory.CreateDirectory(externalPath);
        await harness.InitializeRepositoryAsync(externalPath);
        var linkPath = Path.Combine(harness.RootPath, "external-link");
        try
        {
            Directory.CreateSymbolicLink(linkPath, externalPath);
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or IOException or PlatformNotSupportedException)
        {
            return; // Windows may not grant the current process permission to create links.
        }

        await harness.ScanAsync();

        Assert.Empty(await harness.GetRepositoriesAsync());
    }

    [Fact]
    public async Task Does_not_register_git_metadata_that_reports_a_root_outside_the_scan_candidate()
    {
        await using var harness = await InventoryHarness.CreateAsync();
        var outsideRepository = Path.Combine(harness.BasePath, "outside-repository");
        Directory.CreateDirectory(outsideRepository);
        await harness.InitializeRepositoryAsync(outsideRepository);
        RunGit(outsideRepository, "config", "core.worktree", outsideRepository);
        var redirectedPath = Path.Combine(harness.RootPath, "redirected");
        Directory.CreateDirectory(redirectedPath);
        await File.WriteAllTextAsync(Path.Combine(redirectedPath, ".git"), $"gitdir: {Path.Combine(outsideRepository, ".git")}");

        await harness.ScanAsync();

        Assert.Empty(await harness.GetRepositoriesAsync());
    }

    [Fact]
    public async Task Does_not_follow_a_symlink_used_as_a_git_metadata_directory()
    {
        await using var harness = await InventoryHarness.CreateAsync();
        var outsideRepository = Path.Combine(harness.BasePath, "outside-repository");
        Directory.CreateDirectory(outsideRepository);
        await harness.InitializeRepositoryAsync(outsideRepository);
        var redirectedPath = Path.Combine(harness.RootPath, "redirected");
        Directory.CreateDirectory(redirectedPath);
        try
        {
            Directory.CreateSymbolicLink(Path.Combine(redirectedPath, ".git"), Path.Combine(outsideRepository, ".git"));
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or IOException or PlatformNotSupportedException)
        {
            return;
        }

        await harness.ScanAsync();

        Assert.Empty(await harness.GetRepositoriesAsync());
    }

    [Fact]
    public async Task Cancelled_scan_reports_cancelled_state()
    {
        await using var harness = await InventoryHarness.CreateAsync(new BlockingDiscovery());
        var scan = harness.StartScan();
        await WaitForStatusAsync(harness.Coordinator, scan.Id, "running");

        Assert.True(harness.Coordinator.Cancel(scan.Id));
        var finished = await WaitForStatusAsync(harness.Coordinator, scan.Id, "cancelled");
        Assert.Equal("cancelled", finished.Status);
    }

    private static async Task<ScanJob> WaitForStatusAsync(RepositoryScanCoordinator coordinator, Guid id, string status)
    {
        for (var attempt = 0; attempt < 100; attempt++)
        {
            var job = coordinator.Get(id);
            if (job?.Status == status) return job;
            await Task.Delay(20);
        }
        throw new TimeoutException($"Scan did not reach status '{status}'.");
    }

    private static async Task<ScanJob> WaitForCompletionAsync(RepositoryScanCoordinator coordinator, Guid id)
    {
        for (var attempt = 0; attempt < 3000; attempt++)
        {
            var job = coordinator.Get(id)!;
            if (job.Status is "completed" or "partial" or "failed" or "cancelled") return job;
            await Task.Delay(20);
        }
        throw new TimeoutException("Scan did not finish.");
    }

    private static void RunGit(string workingDirectory, params string[] arguments)
    {
        var startInfo = new ProcessStartInfo("git") { WorkingDirectory = workingDirectory, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
        foreach (var argument in arguments) startInfo.ArgumentList.Add(argument);
        using var process = Process.Start(startInfo) ?? throw new InvalidOperationException("Could not start Git for the test fixture.");
        var stdout = process.StandardOutput.ReadToEnd();
        var stderr = process.StandardError.ReadToEnd();
        process.WaitForExit();
        if (process.ExitCode != 0) throw new InvalidOperationException($"git {string.Join(' ', arguments)} failed: {stderr}{stdout}");
    }

    private sealed class BlockingDiscovery : IRepositoryDiscovery
    {
        public async Task<DiscoveryResult> ScanAsync(ScanRoot root, CancellationToken cancellationToken)
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return new DiscoveryResult(true, [], []);
        }
    }

    private sealed class PartialDiscovery : IRepositoryDiscovery
    {
        public Task<DiscoveryResult> ScanAsync(ScanRoot root, CancellationToken cancellationToken) =>
            Task.FromResult(new DiscoveryResult(true, [], [new ScanIssue(Path.Combine(root.Path, "inaccessible-repo"), "Access denied in test fixture.")]));
    }

    private sealed class InventoryHarness : IAsyncDisposable
    {
        private readonly ServiceProvider _provider;
        private readonly string _databasePath;
        public string BasePath { get; }
        public string RootPath { get; }
        public Guid RootId { get; }
        public RepositoryScanCoordinator Coordinator => _provider.GetRequiredService<RepositoryScanCoordinator>();

        private InventoryHarness(string basePath, string databasePath, string rootPath, Guid rootId, ServiceProvider provider)
        {
            BasePath = basePath; _databasePath = databasePath; RootPath = rootPath; RootId = rootId; _provider = provider;
        }

        public static async Task<InventoryHarness> CreateAsync(IRepositoryDiscovery? discovery = null, int maxDirectories = 5000, int maxDepth = 8)
        {
            var basePath = Path.Combine(Path.GetTempPath(), $"dcc-inventory-{Guid.NewGuid():N}");
            var rootPath = Path.Combine(basePath, "repositories");
            Directory.CreateDirectory(rootPath);
            return await OpenAsync(basePath, rootPath, null, discovery, maxDirectories, maxDepth);
        }

        public static async Task<InventoryHarness> ReopenAsync(string basePath, Guid rootId) => await OpenAsync(basePath, Path.Combine(basePath, "repositories"), rootId, null, 5000, 8);

        private static async Task<InventoryHarness> OpenAsync(string basePath, string rootPath, Guid? existingRootId, IRepositoryDiscovery? discovery, int maxDirectories, int maxDepth)
        {
            var databasePath = Path.Combine(basePath, "inventory.db");
            var services = new ServiceCollection();
            services.AddDbContextFactory<ControlCenterDbContext>(options => options.UseSqlite(TestingSqliteDatabase.ConnectionString(databasePath)));
            services.AddSingleton<IRepositoryDiscovery>(discovery ?? new RepositoryDiscoveryService());
            services.AddSingleton<RepositoryScanCoordinator>();
            var provider = services.BuildServiceProvider();
            await using var scope = provider.CreateAsyncScope();
            var database = scope.ServiceProvider.GetRequiredService<ControlCenterDbContext>();
            await database.Database.MigrateAsync();
            Guid rootId;
            if (existingRootId is Guid id) rootId = id;
            else
            {
                var root = new ScanRoot { Path = rootPath, Name = "repositories", MaxDepth = maxDepth, MaxDirectories = maxDirectories };
                database.ScanRoots.Add(root);
                await database.SaveChangesAsync();
                rootId = root.Id;
            }
            return new InventoryHarness(basePath, databasePath, rootPath, rootId, provider);
        }

        public async Task<string> CreateRepositoryAsync(string name)
        {
            var path = Path.Combine(RootPath, name);
            Directory.CreateDirectory(path);
            await InitializeRepositoryAsync(path);
            return path;
        }

        public async Task AddRepositoryAsync(string path)
        {
            await using var scope = _provider.CreateAsyncScope();
            var database = scope.ServiceProvider.GetRequiredService<ControlCenterDbContext>();
            database.Repositories.Add(new Repository { Path = Path.GetFullPath(path), Status = RepositoryStatus.Clean, IsAccessible = true });
            await database.SaveChangesAsync();
        }

        public async Task InitializeRepositoryAsync(string path)
        {
            RunGit(path, "init", "--quiet", "--initial-branch=main");
            RunGit(path, "config", "user.name", "Inventory Test");
            RunGit(path, "config", "user.email", "inventory-test@example.invalid");
            await File.WriteAllTextAsync(Path.Combine(path, "README.md"), "inventory test repository");
            RunGit(path, "add", "README.md");
            RunGit(path, "commit", "--quiet", "-m", "initial commit");
        }

        public ScanJob StartScan() => Coordinator.Start(RootId);

        public async Task<ScanJob> ScanAsync()
        {
            var started = StartScan();
            for (var attempt = 0; attempt < 3000; attempt++)
            {
                var result = Coordinator.Get(started.Id)!;
                if (result.Status is "completed" or "partial" or "failed" or "cancelled") return result;
                await Task.Delay(20);
            }
            throw new TimeoutException("Scan did not finish.");
        }

        public async Task<Guid> GetRepositoryIdAsync(string path) => (await GetRepositoryAsync(path)).Id;
        public async Task<Repository> GetRepositoryAsync(string path)
        {
            await using var scope = _provider.CreateAsyncScope();
            var database = scope.ServiceProvider.GetRequiredService<ControlCenterDbContext>();
            var normalized = Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
            return await database.Repositories.Include(repository => repository.Technologies).SingleAsync(repository => repository.Path == normalized);
        }
        public async Task<Repository> GetRepositoryAsync(Guid id)
        {
            await using var scope = _provider.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<ControlCenterDbContext>().Repositories.SingleAsync(repository => repository.Id == id);
        }
        public async Task<List<Repository>> GetRepositoriesAsync()
        {
            await using var scope = _provider.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<ControlCenterDbContext>().Repositories.AsNoTracking().Include(repository => repository.Technologies).Include(repository => repository.Remotes).ToListAsync();
        }
        public async Task<ScanRoot> GetRootAsync()
        {
            await using var scope = _provider.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<ControlCenterDbContext>().ScanRoots.SingleAsync(root => root.Id == RootId);
        }

        public async ValueTask DisposeAsync()
        {
            await CloseAsync();
            if (Directory.Exists(BasePath))
            {
                for (var attempt = 0; attempt < 20; attempt++)
                {
                    try
                    {
                        var enumerationOptions = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = true };
                        foreach (var entry in Directory.EnumerateFileSystemEntries(BasePath, "*", enumerationOptions).Prepend(BasePath))
                        {
                            try { File.SetAttributes(entry, FileAttributes.Normal); } catch (IOException) { }
                        }
                        Directory.Delete(BasePath, recursive: true);
                        break;
                    }
                    catch (IOException) when (attempt < 19)
                    {
                        await Task.Delay(100);
                    }
                }
            }
        }

        public async ValueTask CloseAsync()
        {
            await _provider.DisposeAsync();
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        }
    }
}
