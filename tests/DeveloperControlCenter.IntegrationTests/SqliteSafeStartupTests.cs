using DeveloperControlCenter.Api;
using DeveloperControlCenter.Domain;
using DeveloperControlCenter.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Logging.Abstractions;
using System.Diagnostics;
using System.Security.Cryptography;

namespace DeveloperControlCenter.IntegrationTests;

public sealed class SqliteSafeStartupTests
{
    [Fact]
    public async Task NewDatabaseIsMigratedAndLockIsReleasedOnStop()
    {
        using var temp = new TemporaryDirectory();
        var location = CreateLocation(temp.DatabasePath);
        var service = CreateService(location);

        await service.StartAsync(CancellationToken.None);
        Assert.True(File.Exists(location.AbsolutePath));
        Assert.Throws<SqliteDatabaseLockException>(() => SqliteDatabaseLock.Acquire(location));
        await service.StopAsync(CancellationToken.None);
        using var reacquired = SqliteDatabaseLock.Acquire(location);

        await using var context = CreateContext(location.AbsolutePath);
        Assert.Equal(14, (await context.Database.GetAppliedMigrationsAsync()).Count());
    }

    [Fact]
    public async Task MissingParentIsCreatedAndUpdatedDatabaseDoesNotCreateBackup()
    {
        using var temp = new TemporaryDirectory();
        var location = CreateLocation(Path.Combine(temp.Path, "PersonalData", "personal.db"));
        var firstStart = CreateService(location);
        await firstStart.StartAsync(CancellationToken.None);
        await firstStart.StopAsync(CancellationToken.None);

        var secondStart = CreateService(location);
        await secondStart.StartAsync(CancellationToken.None);
        await secondStart.StopAsync(CancellationToken.None);

        Assert.True(Directory.Exists(Path.GetDirectoryName(location.AbsolutePath)!));
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(location.AbsolutePath)!, "*.backup-*.db"));
    }

    [Fact]
    public void PersonalProfileUsesExistingFilenameUnderIsolatedLocalAppDataAndOnlyPreparesDirectory()
    {
        using var temp = new TemporaryDirectory();
        var isolatedLocalAppData = Path.Combine(temp.Path, "LocalAppData");
        var location = SqliteDatabasePathResolver.Resolve("Personal", "Production", temp.Path,
            localApplicationDataPath: isolatedLocalAppData);

        Assert.Equal(Path.Combine(isolatedLocalAppData, "DeveloperControlCenter", "personal.db"), location.AbsolutePath);
        SqliteDatabasePathResolver.PrepareDatabaseDirectory(location);

        Assert.True(Directory.Exists(Path.GetDirectoryName(location.AbsolutePath)!));
        Assert.False(File.Exists(location.AbsolutePath));
    }

    [Fact]
    public void UnwritableOrInvalidParentFailsBeforeCreatingDatabase()
    {
        using var temp = new TemporaryDirectory();
        var fileInsteadOfDirectory = Path.Combine(temp.Path, "not-a-folder");
        File.WriteAllText(fileInsteadOfDirectory, "fixture");
        var location = CreateLocation(Path.Combine(fileInsteadOfDirectory, "data.db"));

        Assert.Throws<SqliteDatabaseConfigurationException>(() => SqliteDatabasePathResolver.PrepareDatabaseDirectory(location));
        Assert.Equal("fixture", File.ReadAllText(fileInsteadOfDirectory));
    }

    [Fact]
    public async Task SecondHostCannotStartOnSameDatabase()
    {
        using var temp = new TemporaryDirectory();
        var location = CreateLocation(temp.DatabasePath);
        var first = CreateService(location);
        await first.StartAsync(CancellationToken.None);

        await Assert.ThrowsAsync<InvalidOperationException>(() => CreateService(location).StartAsync(CancellationToken.None));

        await first.StopAsync(CancellationToken.None);
    }

    [Fact]
    public void DirectApiStartupRejectsSecondHostForSameTestingDatabase()
    {
        var root = TestingSqliteDatabase.CreateRoot("dcc-direct-api-lock");
        var path = Path.Combine(root, "state.db");
        try
        {
            using (var first = new IsolatedApiFactory(path))
            using (var second = new IsolatedApiFactory(path))
            {
                using var client = first.CreateClient();
                Assert.ThrowsAny<Exception>(() => second.CreateClient());
            }
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task PendingMigrationIsStagedBackedUpAndPreservesExistingRows()
    {
        using var temp = new TemporaryDirectory();
        var location = CreateLocation(temp.DatabasePath);
        await using (var old = CreateContext(location.AbsolutePath))
        {
            await old.Database.MigrateAsync("20261118023917_InventoryFoundation");
            old.Projects.Add(new Project { Name = "preserve-me" });
            await old.SaveChangesAsync();
            await old.Database.ExecuteSqlRawAsync("PRAGMA wal_checkpoint(TRUNCATE);");
            await old.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=DELETE;");
        }
        var originalHash = SHA256.HashData(await File.ReadAllBytesAsync(location.AbsolutePath));

        var service = CreateService(location);
        await service.StartAsync(CancellationToken.None);
        var backups = Directory.GetFiles(temp.Path, "*.backup-*.db");
        Assert.Single(backups);
        Assert.NotEqual(originalHash, SHA256.HashData(await File.ReadAllBytesAsync(location.AbsolutePath)));
        await service.StopAsync(CancellationToken.None);
        await using var migrated = CreateContext(location.AbsolutePath);
        Assert.Equal("preserve-me", (await migrated.Projects.SingleAsync()).Name);
        Assert.Equal(14, (await migrated.Database.GetAppliedMigrationsAsync()).Count());
    }

    [Fact]
    public async Task NewerSchemaIsRejectedWithoutChangingOriginal()
    {
        using var temp = new TemporaryDirectory();
        var location = CreateLocation(temp.DatabasePath);
        var service = CreateService(location);
        await service.StartAsync(CancellationToken.None);
        await service.StopAsync(CancellationToken.None);
        await using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = location.AbsolutePath, Pooling = false }.ToString()))
        {
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = "INSERT INTO __EFMigrationsHistory (MigrationId, ProductVersion) VALUES ('99999999999999_Future', '99.0.0')";
            await command.ExecuteNonQueryAsync();
        }
        var before = SHA256.HashData(await File.ReadAllBytesAsync(location.AbsolutePath));

        await Assert.ThrowsAsync<InvalidOperationException>(() => CreateService(location).StartAsync(CancellationToken.None));

        Assert.Equal(before, SHA256.HashData(await File.ReadAllBytesAsync(location.AbsolutePath)));
    }

    [Fact]
    public async Task FailedStagedMigrationLeavesOriginalAndBackupUntouched()
    {
        using var temp = new TemporaryDirectory();
        var location = CreateLocation(temp.DatabasePath);
        await using (var old = CreateContext(location.AbsolutePath))
        {
            await old.Database.MigrateAsync("20261118023917_InventoryFoundation");
            await old.Database.ExecuteSqlRawAsync("ALTER TABLE ScanRoots ADD COLUMN MaxDirectories INTEGER NOT NULL DEFAULT 5000;");
            await old.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=DELETE;");
        }
        var before = SHA256.HashData(await File.ReadAllBytesAsync(location.AbsolutePath));

        await Assert.ThrowsAsync<InvalidOperationException>(() => CreateService(location).StartAsync(CancellationToken.None));

        Assert.Equal(before, SHA256.HashData(await File.ReadAllBytesAsync(location.AbsolutePath)));
        Assert.Single(Directory.GetFiles(temp.Path, "*.backup-*.db"));
        Assert.Single(Directory.GetFiles(temp.Path, "*.staging-*.db"));
    }

    [Fact]
    public async Task CorruptDatabaseIsRejectedWithoutChangingOriginal()
    {
        using var temp = new TemporaryDirectory();
        var location = CreateLocation(temp.DatabasePath);
        var contents = RandomNumberGenerator.GetBytes(256);
        await File.WriteAllBytesAsync(location.AbsolutePath, contents);

        await Assert.ThrowsAnyAsync<Exception>(() => CreateService(location).StartAsync(CancellationToken.None));

        Assert.Equal(contents, await File.ReadAllBytesAsync(location.AbsolutePath));
        Assert.Empty(Directory.GetFiles(temp.Path, "*.backup-*.db"));
    }

    [Fact]
    public async Task OnlineBackupIncludesCommittedWalTransactions()
    {
        using var temp = new TemporaryDirectory();
        var source = Path.Combine(temp.Path, "wal-source.db");
        var backup = Path.Combine(temp.Path, "wal-backup.db");
        await using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = source, Pooling = false }.ToString()))
        {
            await connection.OpenAsync();
            await using (var setup = connection.CreateCommand())
            {
                setup.CommandText = "PRAGMA journal_mode=WAL; PRAGMA wal_autocheckpoint=0; CREATE TABLE Probe (Value TEXT NOT NULL); INSERT INTO Probe VALUES ('committed-in-wal');";
                await setup.ExecuteNonQueryAsync();
            }
            Assert.True(File.Exists(source + "-wal"));
            await SqliteDatabaseBackup.CreateConsistentBackupAsync(source, backup);
            await using var copied = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = backup, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
            await copied.OpenAsync();
            await using var query = copied.CreateCommand();
            query.CommandText = "SELECT Value FROM Probe";
            Assert.Equal("committed-in-wal", await query.ExecuteScalarAsync());
        }
    }

    [Fact]
    public async Task FailedBackupDoesNotOverwriteDestinationOrModifySource()
    {
        using var temp = new TemporaryDirectory();
        var source = Path.Combine(temp.Path, "source.db");
        var destination = Path.Combine(temp.Path, "existing-backup.db");
        await using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = source, Pooling = false }.ToString()))
        {
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = "CREATE TABLE Probe (Value TEXT NOT NULL); INSERT INTO Probe VALUES ('source');";
            await command.ExecuteNonQueryAsync();
        }
        var destinationBytes = RandomNumberGenerator.GetBytes(32);
        await File.WriteAllBytesAsync(destination, destinationBytes);
        var sourceHash = SHA256.HashData(await File.ReadAllBytesAsync(source));

        await Assert.ThrowsAsync<IOException>(() => SqliteDatabaseBackup.CreateConsistentBackupAsync(source, destination));

        Assert.Equal(sourceHash, SHA256.HashData(await File.ReadAllBytesAsync(source)));
        Assert.Equal(destinationBytes, await File.ReadAllBytesAsync(destination));
    }

    [Fact]
    public async Task PendingMigrationWithOpenWalSidecarsStopsBeforePromotion()
    {
        using var temp = new TemporaryDirectory();
        var location = CreateLocation(temp.DatabasePath);
        await using (var old = CreateContext(location.AbsolutePath))
        {
            await old.Database.MigrateAsync("20261118023917_InventoryFoundation");
            old.Projects.Add(new Project { Name = "wal-preserved" });
            await old.SaveChangesAsync();
            await old.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL;");
        }

        await using var external = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = location.AbsolutePath, Pooling = false }.ToString());
        await external.OpenAsync();
        await using (var write = external.CreateCommand())
        {
            write.CommandText = "PRAGMA wal_autocheckpoint=0; INSERT INTO Projects (Id, Name, CreatedAtUtc, UpdatedAtUtc) VALUES ($id, $name, $created, $updated)";
            write.Parameters.AddWithValue("$id", Guid.NewGuid().ToString());
            write.Parameters.AddWithValue("$name", "committed-wal-row");
            write.Parameters.AddWithValue("$created", DateTimeOffset.UtcNow.ToString("O"));
            write.Parameters.AddWithValue("$updated", DateTimeOffset.UtcNow.ToString("O"));
            await write.ExecuteNonQueryAsync();
        }
        await Assert.ThrowsAsync<InvalidOperationException>(() => CreateService(location).StartAsync(CancellationToken.None));

        Assert.Single(Directory.GetFiles(temp.Path, "*.backup-*.db"));
        await using var check = external.CreateCommand();
        check.CommandText = "SELECT COUNT(*) FROM Projects WHERE Name='committed-wal-row'";
        Assert.Equal(1L, Convert.ToInt64(await check.ExecuteScalarAsync()));
        check.CommandText = "SELECT COUNT(*) FROM __EFMigrationsHistory";
        Assert.True(Convert.ToInt64(await check.ExecuteScalarAsync()) < 14);
    }

    [Fact]
    public async Task DistinctDatabasePathsDoNotShareLocks()
    {
        using var temp = new TemporaryDirectory();
        var first = CreateLocation(Path.Combine(temp.Path, "one.db"));
        var second = CreateLocation(Path.Combine(temp.Path, "two.db"));
        using var firstLock = SqliteDatabaseLock.Acquire(first);
        using var secondLock = SqliteDatabaseLock.Acquire(second);
        await Task.CompletedTask;
    }

    [Fact]
    public async Task OperatingSystemReleasesLockWhenOwningProcessIsKilled()
    {
        Assert.True(OperatingSystem.IsWindows());
        using var temp = new TemporaryDirectory();
        var location = CreateLocation(temp.DatabasePath);
        var lockPath = SqliteDatabaseLock.GetLockFilePath(location);
        var powershell = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "WindowsPowerShell", "v1.0", "powershell.exe");
        var quotedPath = lockPath.Replace("'", "''", StringComparison.Ordinal);
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = powershell,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                CreateNoWindow = true
            }
        };
        process.StartInfo.ArgumentList.Add("-NoProfile");
        process.StartInfo.ArgumentList.Add("-NonInteractive");
        process.StartInfo.ArgumentList.Add("-Command");
        process.StartInfo.ArgumentList.Add($"$h=[IO.File]::Open('{quotedPath}',[IO.FileMode]::OpenOrCreate,[IO.FileAccess]::ReadWrite,[IO.FileShare]::None); [Console]::WriteLine('READY'); Start-Sleep -Seconds 60");

        Assert.True(process.Start());
        try
        {
            Assert.Equal("READY", await process.StandardOutput.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(10)));
            Assert.Throws<SqliteDatabaseLockException>(() => SqliteDatabaseLock.Acquire(location));
        }
        finally
        {
            if (!process.HasExited) process.Kill(entireProcessTree: true);
            await process.WaitForExitAsync();
        }

        using var recovered = SqliteDatabaseLock.Acquire(location);
    }

    private static DatabaseMigrationHostedService CreateService(SqliteDatabaseLocation location) =>
        new(location, NullLogger<DatabaseMigrationHostedService>.Instance);

    private static SqliteDatabaseLocation CreateLocation(string path) => new("Testing", Path.GetFullPath(path),
        new SqliteConnectionStringBuilder { DataSource = Path.GetFullPath(path), Mode = SqliteOpenMode.ReadWriteCreate, Pooling = false, ForeignKeys = true }.ToString());

    private static ControlCenterDbContext CreateContext(string path) => new(new DbContextOptionsBuilder<ControlCenterDbContext>()
        .UseSqlite(new SqliteConnectionStringBuilder { DataSource = path, Pooling = false, ForeignKeys = true }.ToString()).Options);

    private sealed class TemporaryDirectory : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "dcc-stab02a-" + Guid.NewGuid().ToString("N"));
        public string DatabasePath => System.IO.Path.Combine(Path, "data.db");
        public TemporaryDirectory() => Directory.CreateDirectory(Path);
        public void Dispose() => Directory.Delete(Path, recursive: true);
    }

    private sealed class IsolatedApiFactory(string databasePath) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder) => TestingSqliteDatabase.ConfigureHost(builder, databasePath);
        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        }
    }
}
