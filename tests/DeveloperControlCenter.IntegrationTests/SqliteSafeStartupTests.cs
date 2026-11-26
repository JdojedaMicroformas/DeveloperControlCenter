using DeveloperControlCenter.Api;
using DeveloperControlCenter.Domain;
using DeveloperControlCenter.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using System.Data.Common;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;

namespace DeveloperControlCenter.IntegrationTests;

public sealed class SqliteSafeStartupTests
{
    [Fact]
    public async Task NewDatabaseIsMigratedAndLockIsReleasedOnStop()
    {
        using var temp = new TemporaryDirectory();
        var location = CreateLocation(temp.DatabasePath);
        var service = CreateService(location);

        await StartServiceAsync(service);
        Assert.True(File.Exists(location.AbsolutePath));
        Assert.Throws<SqliteDatabaseLockException>(() => SqliteDatabaseLock.Acquire(location));
        await service.StopAsync(CancellationToken.None);
        using var reacquired = SqliteDatabaseLock.Acquire(location);

        await using var context = CreateContext(location.AbsolutePath);
        Assert.Equal(19, (await context.Database.GetAppliedMigrationsAsync()).Count());
    }

    [Fact]
    public async Task MissingParentIsCreatedAndUpdatedDatabaseDoesNotCreateBackup()
    {
        using var temp = new TemporaryDirectory();
        var location = CreateLocation(Path.Combine(temp.Path, "PersonalData", "personal.db"));
        var firstStart = CreateService(location);
        await StartServiceAsync(firstStart);
        await firstStart.StopAsync(CancellationToken.None);

        var secondStart = CreateService(location);
        await StartServiceAsync(secondStart);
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
        await StartServiceAsync(first);

        await Assert.ThrowsAsync<InvalidOperationException>(() => StartServiceAsync(CreateService(location)));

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
        await StartServiceAsync(service);
        var backups = Directory.GetFiles(temp.Path, "*.backup-*.db");
        Assert.Single(backups);
        Assert.NotEqual(originalHash, SHA256.HashData(await File.ReadAllBytesAsync(location.AbsolutePath)));
        await service.StopAsync(CancellationToken.None);
        await using var migrated = CreateContext(location.AbsolutePath);
        Assert.Equal("preserve-me", (await migrated.Projects.SingleAsync()).Name);
        Assert.Equal(19, (await migrated.Database.GetAppliedMigrationsAsync()).Count());
    }

    [Theory]
    [InlineData("20261120120000_AlertHistoryAppendOnly", 14)]
    [InlineData("20261124233711_GitHubSelectiveRecovery", 16)]
    [InlineData("20261125012059_GitHubRepositoryMonitoring", 17)]
    public async Task RepositoryMonitoringMigrationPreservesDataAndLeavesExistingRepositoriesUnmonitored(string priorMigration, int priorCount)
    {
        using var temp = new TemporaryDirectory();
        var location = CreateLocation(temp.DatabasePath);
        var projectId = Guid.NewGuid();
        var localRepositoryId = Guid.NewGuid();
        var installationId = Guid.NewGuid();
        await using (var prior = CreateContext(location.AbsolutePath))
        {
            await prior.Database.MigrateAsync(priorMigration);
            Assert.Equal(priorCount, (await prior.Database.GetAppliedMigrationsAsync()).Count());
            var capturedAt = DateTimeOffset.UtcNow.ToString("O");
            var localRepository = new Repository { Id = localRepositoryId, Path = "fixture/repository/path" };
            var installation = new GitHubInstallation { Id = installationId, Name = "migration fixture", AppId = 45, InstallationId = 87 };
            prior.Projects.Add(new Project { Id = projectId, Name = "preserve-before-monitoring-migration", Description = FixtureProjectDescription, Repositories = [localRepository] });
            prior.GitHubInstallations.Add(installation);
            await prior.SaveChangesAsync();
            for (var index = 0; index < 276; index++)
            {
                var githubId = 70_000L + index;
                var repositoryName = $"repo-{index:000}";
                var fullName = $"fixture/{repositoryName}";
                await prior.Database.ExecuteSqlInterpolatedAsync($"INSERT INTO GitHubRepositories (GitHubId, InstallationId, OwnerLogin, Name, FullName, IsPrivate, SyncedAtUtc) VALUES ({githubId}, (SELECT Id FROM GitHubInstallations WHERE InstallationId = {87L}), {"fixture"}, {repositoryName}, {fullName}, {true}, {capturedAt});");
            }
            prior.RepositoryGitHubLinks.Add(new RepositoryGitHubLink { RepositoryId = localRepositoryId, GitHubRepositoryId = 70_000, IsManuallyConfirmed = true, LinkedAtUtc = DateTimeOffset.UtcNow });
            prior.GitHubItems.Add(new GitHubItem { GitHubRepositoryId = 70_000, Kind = GitHubItemKind.Branch, ExternalKey = "main", Title = "main", SyncedAtUtc = DateTimeOffset.UtcNow });
            await prior.SaveChangesAsync();
            await prior.Database.ExecuteSqlRawAsync("PRAGMA wal_checkpoint(TRUNCATE);");
            await prior.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=DELETE;");
        }

        var service = CreateService(location);
        await StartServiceAsync(service);
        await service.StopAsync(CancellationToken.None);
        await using var migrated = CreateContext(location.AbsolutePath);
        Assert.Equal("preserve-before-monitoring-migration", (await migrated.Projects.SingleAsync(project => project.Id == projectId)).Name);
        Assert.Equal(19, (await migrated.Database.GetAppliedMigrationsAsync()).Count());
        Assert.Equal(276, await migrated.GitHubRepositories.CountAsync(repository => repository.InstallationId == installationId));
        Assert.Equal(0, await migrated.GitHubRepositories.CountAsync(repository => repository.InstallationId == installationId && repository.IsMonitored));
        Assert.Equal(276, await migrated.GitHubRepositories.CountAsync(repository => repository.InstallationId == installationId && repository.IsAvailableInInstallation));
        Assert.True(await migrated.RepositoryGitHubLinks.AnyAsync(link => link.RepositoryId == localRepositoryId && link.IsManuallyConfirmed));
        Assert.Single(await migrated.GitHubItems.ToListAsync());
        await ValidateAndReadMigrationCountAsync(location.AbsolutePath, "preserve-before-monitoring-migration", 19);
    }

    [Fact]
    public async Task NewerSchemaIsRejectedWithoutChangingOriginal()
    {
        using var temp = new TemporaryDirectory();
        var location = CreateLocation(temp.DatabasePath);
        var service = CreateService(location);
        await StartServiceAsync(service);
        await service.StopAsync(CancellationToken.None);
        await using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = location.AbsolutePath, Pooling = false }.ToString()))
        {
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = "INSERT INTO __EFMigrationsHistory (MigrationId, ProductVersion) VALUES ('99999999999999_Future', '99.0.0')";
            await command.ExecuteNonQueryAsync();
        }
        var before = SHA256.HashData(await File.ReadAllBytesAsync(location.AbsolutePath));

        await Assert.ThrowsAsync<InvalidOperationException>(() => StartServiceAsync(CreateService(location)));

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

        await Assert.ThrowsAsync<InvalidOperationException>(() => StartServiceAsync(CreateService(location)));

        Assert.Equal(before, SHA256.HashData(await File.ReadAllBytesAsync(location.AbsolutePath)));
        Assert.Single(Directory.GetFiles(temp.Path, "*.backup-*.db"));
        Assert.Single(Directory.GetFiles(temp.Path, "*.staging-*.db"));
    }

    [Theory]
    [InlineData(SqliteStartupFaultPoint.BeforeBackup)]
    [InlineData(SqliteStartupFaultPoint.DuringBackup)]
    [InlineData(SqliteStartupFaultPoint.DuringMigration)]
    [InlineData(SqliteStartupFaultPoint.AfterStagingValidation)]
    [InlineData(SqliteStartupFaultPoint.BeforeFileReplace)]
    [InlineData(SqliteStartupFaultPoint.AfterFileReplace)]
    [InlineData(SqliteStartupFaultPoint.DuringPostPromotionValidation)]
    public async Task ControlledFailureLeavesAValidatedRecoverableState(SqliteStartupFaultPoint point)
    {
        using var temp = new TemporaryDirectory();
        var location = CreateLocation(temp.DatabasePath);
        await CreateLegacyDatabaseAsync(location.AbsolutePath);
        var originalHash = SHA256.HashData(await File.ReadAllBytesAsync(location.AbsolutePath));

        await Assert.ThrowsAsync<InvalidOperationException>(() => StartServiceAsync(CreateService(location, new ThrowAtFault(point))));

        var wasPromoted = point is SqliteStartupFaultPoint.AfterFileReplace or SqliteStartupFaultPoint.DuringPostPromotionValidation;
            Assert.Equal(wasPromoted ? 19 : 2, await ValidateAndReadMigrationCountAsync(location.AbsolutePath, expectedProject: "fixture-project"));
        if (wasPromoted)
            Assert.NotEqual(originalHash, SHA256.HashData(await File.ReadAllBytesAsync(location.AbsolutePath)));
        else
            Assert.Equal(originalHash, SHA256.HashData(await File.ReadAllBytesAsync(location.AbsolutePath)));

        var backups = Directory.GetFiles(temp.Path, "*.backup-*.db");
        Assert.Equal(point is SqliteStartupFaultPoint.BeforeBackup or SqliteStartupFaultPoint.DuringBackup ? 0 : 1, backups.Length);
        if (backups.Length == 1)
            Assert.Equal(2, await ValidateAndReadMigrationCountAsync(backups[0], expectedProject: "fixture-project"));

        var staging = Directory.GetFiles(temp.Path, "*.staging-*.db");
        Assert.Equal(point is SqliteStartupFaultPoint.DuringMigration or SqliteStartupFaultPoint.AfterStagingValidation or SqliteStartupFaultPoint.BeforeFileReplace ? 1 : 0, staging.Length);
        if (staging.Length == 1)
        {
            int? expectedStageMigrations = point == SqliteStartupFaultPoint.DuringMigration ? null : 19;
            await ValidateAndReadMigrationCountAsync(staging[0], expectedProject: "fixture-project", expectedCount: expectedStageMigrations);
        }

        var backupCountBeforeRestart = backups.Length;
        using (var api = new IsolatedApiFactory(location.AbsolutePath))
        using (var client = api.CreateClient())
        {
            var health = await client.GetAsync("/health");
            health.EnsureSuccessStatusCode();
            Assert.Contains("Healthy", await health.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        }
        Assert.Equal(19, await ValidateAndReadMigrationCountAsync(location.AbsolutePath, expectedProject: "fixture-project"));
        if (wasPromoted) Assert.Equal(backupCountBeforeRestart, Directory.GetFiles(temp.Path, "*.backup-*.db").Length);
    }

    [Fact]
    public async Task FailedPostPromotionIntegrityValidationKeepsBackupAndDoesNotRestoreAutomatically()
    {
        using var temp = new TemporaryDirectory();
        var location = CreateLocation(temp.DatabasePath);
        await CreateLegacyDatabaseAsync(location.AbsolutePath);
        var injector = new CorruptPromotedDatabaseAtPoint(location.AbsolutePath);

        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => StartServiceAsync(CreateService(location, injector)));

        Assert.Contains("Promotion.PostValidation", failure.Message, StringComparison.Ordinal);
        var backup = Assert.Single(Directory.GetFiles(temp.Path, "*.backup-*.db"));
        Assert.Equal(2, await ValidateAndReadMigrationCountAsync(backup, "fixture-project", 2));
        Assert.Equal(256, new FileInfo(location.AbsolutePath).Length);
        Assert.Empty(Directory.GetFiles(temp.Path, "*.staging-*.db"));
    }

    [Fact]
    public async Task FileReplaceFailureKeepsOriginalBackupAndValidatedStaging()
    {
        using var temp = new TemporaryDirectory();
        var location = CreateLocation(temp.DatabasePath);
        await CreateLegacyDatabaseAsync(location.AbsolutePath);
        await using var injector = new FileHandleAtReplace(location.AbsolutePath);

        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => StartServiceAsync(CreateService(location, injector)));

        Assert.Contains("Promotion.FileReplace", failure.Message, StringComparison.Ordinal);
        Assert.IsType<IOException>(failure.GetBaseException());
        await injector.DisposeAsync();
        Assert.Equal(2, await ValidateAndReadMigrationCountAsync(location.AbsolutePath, "fixture-project", 2));
        Assert.Equal(19, await ValidateAndReadMigrationCountAsync(Assert.Single(Directory.GetFiles(temp.Path, "*.staging-*.db")), "fixture-project", 19));
        Assert.Equal(2, await ValidateAndReadMigrationCountAsync(Assert.Single(Directory.GetFiles(temp.Path, "*.backup-*.db")), "fixture-project", 2));
    }

    [Theory]
    [InlineData(SqliteStartupFaultPoint.BeforeBackup)]
    [InlineData(SqliteStartupFaultPoint.DuringBackup)]
    [InlineData(SqliteStartupFaultPoint.DuringMigration)]
    [InlineData(SqliteStartupFaultPoint.AfterStagingValidation)]
    [InlineData(SqliteStartupFaultPoint.BeforeFileReplace)]
    [InlineData(SqliteStartupFaultPoint.AfterFileReplace)]
    [InlineData(SqliteStartupFaultPoint.DuringPostPromotionValidation)]
    public async Task AbruptChildTerminationLeavesRecoverableFilesAndHostCanRestart(SqliteStartupFaultPoint point)
    {
        using var temp = new TemporaryDirectory();
        var location = CreateLocation(temp.DatabasePath);
        await CreateLegacyDatabaseAsync(location.AbsolutePath);
        var originalHash = SHA256.HashData(await File.ReadAllBytesAsync(location.AbsolutePath));
        var signalPath = location.AbsolutePath + "." + point + ".signal";
        using var child = StartFaultingApiProcess(temp.Path, location.AbsolutePath, point);
        try
        {
            await WaitForSignalOrExitAsync(child, signalPath);
        }
        finally
        {
            if (!child.HasExited) child.Kill(entireProcessTree: true);
            await child.WaitForExitAsync();
        }

        var wasPromoted = point is SqliteStartupFaultPoint.AfterFileReplace or SqliteStartupFaultPoint.DuringPostPromotionValidation;
        Assert.Equal(wasPromoted ? 19 : 2, await ValidateAndReadMigrationCountAsync(location.AbsolutePath, expectedProject: "fixture-project"));
        if (wasPromoted)
            Assert.NotEqual(originalHash, SHA256.HashData(await File.ReadAllBytesAsync(location.AbsolutePath)));
        else
            Assert.Equal(originalHash, SHA256.HashData(await File.ReadAllBytesAsync(location.AbsolutePath)));

        var backups = Directory.GetFiles(temp.Path, "*.backup-*.db");
        Assert.Equal(point == SqliteStartupFaultPoint.BeforeBackup ? 0 : 1, backups.Length);
        if (point == SqliteStartupFaultPoint.DuringBackup)
            Assert.Equal(0, new FileInfo(backups[0]).Length);
        if (point is not SqliteStartupFaultPoint.BeforeBackup and not SqliteStartupFaultPoint.DuringBackup)
            Assert.Equal(2, await ValidateAndReadMigrationCountAsync(backups[0], expectedProject: "fixture-project"));

        var staging = Directory.GetFiles(temp.Path, "*.staging-*.db");
        Assert.Equal(point is SqliteStartupFaultPoint.DuringMigration or SqliteStartupFaultPoint.AfterStagingValidation or SqliteStartupFaultPoint.BeforeFileReplace ? 1 : 0, staging.Length);
        if (staging.Length == 1)
        {
            int? expectedStageMigrations = point == SqliteStartupFaultPoint.DuringMigration ? null : 19;
            await ValidateAndReadMigrationCountAsync(staging[0], expectedProject: "fixture-project", expectedCount: expectedStageMigrations);
        }

        var recovery = CreateService(location);
        await StartServiceAsync(recovery);
        await recovery.StopAsync(CancellationToken.None);
        Assert.Equal(19, await ValidateAndReadMigrationCountAsync(location.AbsolutePath, expectedProject: "fixture-project"));
    }

    [Fact]
    public async Task CorruptDatabaseIsRejectedWithoutChangingOriginal()
    {
        using var temp = new TemporaryDirectory();
        var location = CreateLocation(temp.DatabasePath);
        var contents = RandomNumberGenerator.GetBytes(256);
        await File.WriteAllBytesAsync(location.AbsolutePath, contents);

        await Assert.ThrowsAnyAsync<Exception>(() => StartServiceAsync(CreateService(location)));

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
    public async Task PendingMigrationWithActiveWalConnectionStopsBeforePromotionAndRetriesAfterRelease()
    {
        using var temp = new TemporaryDirectory();
        var location = CreateLocation(temp.DatabasePath);
        await using (var old = CreateContext(location.AbsolutePath))
        {
            await old.Database.MigrateAsync("20261118023917_InventoryFoundation");
            old.Projects.Add(new Project
            {
                Name = "wal-preserved",
                Description = FixtureProjectDescription,
                Repositories = [new Repository { Path = "fixture/repository/path" }]
            });
            await old.SaveChangesAsync();
            await old.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL;");
        }

        await using (var committed = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = location.AbsolutePath, Pooling = false }.ToString()))
        {
            await committed.OpenAsync();
            await using var write = committed.CreateCommand();
            write.CommandText = "PRAGMA wal_autocheckpoint=0; INSERT INTO Projects (Id, Name, CreatedAtUtc, UpdatedAtUtc) VALUES ($id, 'committed-wal-row', $now, $now)";
            write.Parameters.AddWithValue("$id", Guid.NewGuid().ToString());
            write.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToString("O"));
            await write.ExecuteNonQueryAsync();
        }
        await using var external = new OpenConnectionAtPoint(location.AbsolutePath, SqliteStartupFaultPoint.BeforeActiveDatabasePreparation);
        var originalCount = await Assert.ThrowsAsync<InvalidOperationException>(() => StartServiceAsync(CreateService(location, external)));
        Assert.Contains("safely", originalCount.Message, StringComparison.OrdinalIgnoreCase);
        Assert.IsType<IOException>(originalCount.GetBaseException());

        Assert.Single(Directory.GetFiles(temp.Path, "*.backup-*.db"));
        var independentStaging = Assert.Single(Directory.GetFiles(temp.Path, "*.staging-*.db"));
        Assert.Equal(19, await ValidateAndReadMigrationCountAsync(independentStaging, expectedProject: "wal-preserved", expectedCount: 19));
        await external.DisposeAsync();
        var retry = CreateService(location);
        await StartServiceAsync(retry);
        await retry.StopAsync(CancellationToken.None);
        Assert.Equal(19, await ValidateAndReadMigrationCountAsync(location.AbsolutePath, expectedProject: "wal-preserved", expectedCount: 19));
        await using var check = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = location.AbsolutePath, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
        await check.OpenAsync();
        await using var rowCheck = check.CreateCommand();
        rowCheck.CommandText = "SELECT COUNT(*) FROM Projects WHERE Name='committed-wal-row'";
        Assert.Equal(1L, Convert.ToInt64(await rowCheck.ExecuteScalarAsync()));
    }

    [Fact]
    public async Task WalDatabaseWithCommittedRowsIsPreparedAndPromotedWithoutLosingData()
    {
        using var temp = new TemporaryDirectory();
        var location = CreateLocation(temp.DatabasePath);
        await using (var prior = CreateContext(location.AbsolutePath))
        {
            await prior.Database.MigrateAsync("20261118023917_InventoryFoundation");
            prior.Projects.Add(new Project
            {
                Name = "wal-committed-fixture",
                Description = FixtureProjectDescription,
                Repositories = [new Repository { Path = "fixture/repository/path" }]
            });
            await prior.SaveChangesAsync();
            await prior.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL;");
        }

        await using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = location.AbsolutePath, Pooling = false, ForeignKeys = true
        }.ToString()))
        {
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA wal_autocheckpoint=0; INSERT INTO Projects (Id, Name, CreatedAtUtc, UpdatedAtUtc) VALUES ($id, 'committed-before-promotion', $now, $now);";
            command.Parameters.AddWithValue("$id", Guid.NewGuid().ToString());
            command.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToString("O"));
            await command.ExecuteNonQueryAsync();
        }

        var observation = new PromotionSidecarObservation(Path.GetDirectoryName(location.AbsolutePath)!, Path.GetFileName(location.AbsolutePath));
        var service = CreateService(location, observation);
        await StartServiceAsync(service);
        await service.StopAsync(CancellationToken.None);

        Assert.Equal(19, await ValidateAndReadMigrationCountAsync(location.AbsolutePath, "wal-committed-fixture", 19));
        Assert.True(observation.WalExists);
        Assert.Equal(0, observation.WalBytes);
        Assert.True(observation.ShmExists);
        Assert.True(observation.ShmBytes > 0);
        await using var verified = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = location.AbsolutePath, Mode = SqliteOpenMode.ReadOnly, Pooling = false
        }.ToString());
        await verified.OpenAsync();
        await using var rowCount = verified.CreateCommand();
        rowCount.CommandText = "SELECT COUNT(*) FROM Projects WHERE Name='committed-before-promotion'";
        Assert.Equal(1L, Convert.ToInt64(await rowCount.ExecuteScalarAsync()));
        rowCount.CommandText = "PRAGMA journal_mode;";
        Assert.Equal("delete", Convert.ToString(await rowCount.ExecuteScalarAsync()), ignoreCase: true);
    }

    [Fact]
    public async Task CheckpointBusyFromExternalWriterFailsClosedAndKeepsOriginalData()
    {
        using var temp = new TemporaryDirectory();
        var location = CreateLocation(temp.DatabasePath);
        await CreateLegacyDatabaseAsync(location.AbsolutePath);
        await using (var wal = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = location.AbsolutePath, Pooling = false }.ToString()))
        {
            await wal.OpenAsync();
            await using var journalMode = wal.CreateCommand();
            journalMode.CommandText = "PRAGMA journal_mode=WAL;";
            Assert.Equal("wal", Convert.ToString(await journalMode.ExecuteScalarAsync()), ignoreCase: true);
        }
        var originalCount = await ValidateAndReadMigrationCountAsync(location.AbsolutePath, "fixture-project", 2);
        await using var injector = new ActiveWriterAtPoint(location.AbsolutePath, SqliteStartupFaultPoint.BeforeActiveDatabasePreparation);
        var failure = await Assert.ThrowsAsync<InvalidOperationException>(() => StartServiceAsync(CreateService(location, injector)));
        Assert.Contains("safely", failure.Message, StringComparison.OrdinalIgnoreCase);
        var checkpointFailure = Assert.IsType<IOException>(failure.GetBaseException());
        Assert.Contains("checkpoint", checkpointFailure.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Single(Directory.GetFiles(temp.Path, "*.backup-*.db"));
        Assert.Single(Directory.GetFiles(temp.Path, "*.staging-*.db"));
        await injector.DisposeAsync();
        Assert.Equal(originalCount, await ValidateAndReadMigrationCountAsync(location.AbsolutePath, "fixture-project", 2));
        await using var verify = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = location.AbsolutePath, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
        await verify.OpenAsync();
        await using var query = verify.CreateCommand();
        query.CommandText = "SELECT COUNT(*) FROM Projects WHERE Name='promotion-blocker-uncommitted'";
        Assert.Equal(0L, Convert.ToInt64(await query.ExecuteScalarAsync()));
    }

    [Fact]
    public async Task GitHubQueueShutdownDoesNotQueryDurabilityTablesWhenStartupNeverReachedReadiness()
    {
        using var temp = new TemporaryDirectory();
        var location = CreateLocation(temp.DatabasePath);
        await using (var legacy = CreateContext(location.AbsolutePath))
            await legacy.Database.MigrateAsync("20261120120000_AlertHistoryAppendOnly");

        var options = new DbContextOptionsBuilder<ControlCenterDbContext>().UseSqlite(location.ConnectionString).Options;
        var readiness = new HostReadiness();
        readiness.MarkFailed();
        await using var services = new ServiceCollection().BuildServiceProvider();
        var queue = new GitHubSyncJobQueue(new TestContextFactory(options), services.GetRequiredService<IServiceScopeFactory>(),
            readiness, new ConfigurationBuilder().Build(), TimeProvider.System, NullLogger<GitHubSyncJobQueue>.Instance);

        await queue.StopAsync(CancellationToken.None);

        await using var verify = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = location.AbsolutePath, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
        await verify.OpenAsync();
        await using var table = verify.CreateCommand();
        table.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='GitHubSyncJobs'";
        Assert.Equal(0L, Convert.ToInt64(await table.ExecuteScalarAsync()));
        table.CommandText = "SELECT COUNT(*) FROM __EFMigrationsHistory";
        Assert.Equal(14L, Convert.ToInt64(await table.ExecuteScalarAsync()));
    }

    [Fact]
    public async Task MigrationPreparationDoesNotClearPoolsForAnIndependentDatabase()
    {
        using var temp = new TemporaryDirectory();
        var migrating = CreateLocation(Path.Combine(temp.Path, "upgrade.db"));
        var independentPath = Path.Combine(temp.Path, "independent.db");
        await CreateLegacyDatabaseAsync(migrating.AbsolutePath);
        var independentService = CreateService(CreateLocation(independentPath));
        await StartServiceAsync(independentService);
        await independentService.StopAsync(CancellationToken.None);

        await using var pooled = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = independentPath, Pooling = true }.ToString());
        await pooled.OpenAsync();
        await using (var probe = pooled.CreateCommand())
        {
            probe.CommandText = "SELECT COUNT(*) FROM Projects";
            await probe.ExecuteScalarAsync();
        }

        var migration = CreateService(migrating);
        await StartServiceAsync(migration);
        await migration.StopAsync(CancellationToken.None);

        await using var after = pooled.CreateCommand();
        after.CommandText = "SELECT COUNT(*) FROM Projects";
        Assert.Equal(0L, Convert.ToInt64(await after.ExecuteScalarAsync()));
        Assert.Equal(19, await ValidateAndReadMigrationCountAsync(migrating.AbsolutePath, "fixture-project", 19));
        await pooled.DisposeAsync();
        SqliteConnection.ClearPool(pooled);
    }

    private sealed class ActiveWriterAtPoint(string databasePath, SqliteStartupFaultPoint point) : ISqliteStartupFaultInjector, IAsyncDisposable
    {
        private SqliteConnection? _connection;
        private SqliteTransaction? _transaction;

        public async Task ReachAsync(SqliteStartupFaultPoint reached, CancellationToken cancellationToken)
        {
            if (reached != point) return;
            _connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = databasePath, Pooling = false }.ToString());
            await _connection.OpenAsync(cancellationToken);
            _transaction = (SqliteTransaction)await _connection.BeginTransactionAsync(cancellationToken);
            await using var write = _connection.CreateCommand();
            write.Transaction = _transaction;
            write.CommandText = "INSERT INTO Projects (Id, Name, CreatedAtUtc, UpdatedAtUtc) VALUES ($id, 'promotion-blocker-uncommitted', $now, $now)";
            write.Parameters.AddWithValue("$id", Guid.NewGuid().ToString());
            write.Parameters.AddWithValue("$now", DateTimeOffset.UtcNow.ToString("O"));
            await write.ExecuteNonQueryAsync(cancellationToken);
        }

        public IInterceptor? CreateMigrationInterceptor() => null;

        public async ValueTask DisposeAsync()
        {
            if (_transaction is not null) await _transaction.DisposeAsync();
            if (_connection is not null) await _connection.DisposeAsync();
        }
    }

    private sealed class OpenConnectionAtPoint(string databasePath, SqliteStartupFaultPoint point) : ISqliteStartupFaultInjector, IAsyncDisposable
    {
        private SqliteConnection? _connection;

        public async Task ReachAsync(SqliteStartupFaultPoint reached, CancellationToken cancellationToken)
        {
            if (reached != point) return;
            _connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = databasePath, Pooling = false }.ToString());
            await _connection.OpenAsync(cancellationToken);
        }

        public IInterceptor? CreateMigrationInterceptor() => null;

        public async ValueTask DisposeAsync()
        {
            if (_connection is not null) await _connection.DisposeAsync();
        }
    }

    private sealed class PromotionSidecarObservation(string directory, string databaseFileName) : ISqliteStartupFaultInjector
    {
        public bool WalExists { get; private set; }
        public long WalBytes { get; private set; }
        public bool ShmExists { get; private set; }
        public long ShmBytes { get; private set; }

        public Task ReachAsync(SqliteStartupFaultPoint reached, CancellationToken cancellationToken)
        {
            if (reached != SqliteStartupFaultPoint.AfterStagingValidation) return Task.CompletedTask;
            var staging = Assert.Single(Directory.GetFiles(directory, $"{databaseFileName}.staging-*.db"));
            var wal = new FileInfo(staging + "-wal");
            var shm = new FileInfo(staging + "-shm");
            WalExists = wal.Exists;
            WalBytes = wal.Exists ? wal.Length : 0;
            ShmExists = shm.Exists;
            ShmBytes = shm.Exists ? shm.Length : 0;
            return Task.CompletedTask;
        }

        public IInterceptor? CreateMigrationInterceptor() => null;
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

    private static DatabaseMigrationHostedService CreateService(SqliteDatabaseLocation location, ISqliteStartupFaultInjector? injector = null)
    {
        var options = new DbContextOptionsBuilder<ControlCenterDbContext>().UseSqlite(location.ConnectionString).Options;
        IDbContextFactory<ControlCenterDbContext> contextFactory = new TestContextFactory(options);
        return new(location, NullLogger<DatabaseMigrationHostedService>.Instance, injector ?? new NoopSqliteStartupFaultInjector(), new HostReadiness(), contextFactory, TimeProvider.System);
    }

    private sealed class TestContextFactory(DbContextOptions<ControlCenterDbContext> options) : IDbContextFactory<ControlCenterDbContext>
    {
        public ControlCenterDbContext CreateDbContext() => new(options);
        public Task<ControlCenterDbContext> CreateDbContextAsync(CancellationToken cancellationToken = default) => Task.FromResult(CreateDbContext());
    }

    private static async Task StartServiceAsync(DatabaseMigrationHostedService service)
    {
        await service.StartingAsync(CancellationToken.None);
        await service.StartAsync(CancellationToken.None);
        await service.StartedAsync(CancellationToken.None);
    }

    private const string FixtureProjectDescription = "Synthetic STAB-02A.1 payload for content hash verification.";

    private static async Task CreateLegacyDatabaseAsync(string path)
    {
        await using var context = CreateContext(path);
        await context.Database.MigrateAsync("20261118023917_InventoryFoundation");
        context.Projects.Add(new Project
        {
            Name = "fixture-project",
            Description = FixtureProjectDescription,
            Repositories = [new Repository { Path = "fixture/repository/path" }]
        });
        await context.SaveChangesAsync();
        await context.Database.ExecuteSqlRawAsync("PRAGMA wal_checkpoint(TRUNCATE);");
        await context.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=DELETE;");
    }

    private static async Task<int> ValidateAndReadMigrationCountAsync(string path, string expectedProject, int? expectedCount = null)
    {
        await using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadOnly,
            Pooling = false,
            ForeignKeys = true
        }.ToString());
        await connection.OpenAsync();
        await using (var integrity = connection.CreateCommand())
        {
            integrity.CommandText = "PRAGMA integrity_check";
            Assert.Equal("ok", Convert.ToString(await integrity.ExecuteScalarAsync()));
        }
        await using (var foreignKeys = connection.CreateCommand())
        {
            foreignKeys.CommandText = "PRAGMA foreign_key_check";
            await using var reader = await foreignKeys.ExecuteReaderAsync();
            Assert.False(await reader.ReadAsync());
        }
        await using (var content = connection.CreateCommand())
        {
            content.CommandText = "SELECT Description FROM Projects WHERE Name=$name";
            content.Parameters.AddWithValue("$name", expectedProject);
            var description = Convert.ToString(await content.ExecuteScalarAsync());
            Assert.Equal(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(FixtureProjectDescription))),
                Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(description ?? string.Empty))));
        }
        await using (var relation = connection.CreateCommand())
        {
            relation.CommandText = "SELECT COUNT(*) FROM Repositories r JOIN Projects p ON p.Id=r.ProjectId WHERE p.Name=$name AND r.Path='fixture/repository/path'";
            relation.Parameters.AddWithValue("$name", expectedProject);
            Assert.Equal(1L, Convert.ToInt64(await relation.ExecuteScalarAsync()));
        }
        await using var migrationCount = connection.CreateCommand();
        migrationCount.CommandText = "SELECT COUNT(*) FROM __EFMigrationsHistory";
        var count = Convert.ToInt32(await migrationCount.ExecuteScalarAsync());
        if (expectedCount.HasValue) Assert.Equal(expectedCount.Value, count);
        return count;
    }

    private static Process StartFaultingApiProcess(string testingRoot, string databasePath, SqliteStartupFaultPoint point)
    {
        var repositoryRoot = FindRepositoryRoot();
        var apiAssembly = Path.Combine(repositoryRoot, "src", "DeveloperControlCenter.Api", "bin", "Release", "net10.0", "DeveloperControlCenter.Api.dll");
        Assert.True(File.Exists(apiAssembly), "Build the API in Release before child-process recovery certification.");
        var process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = "dotnet",
                WorkingDirectory = repositoryRoot,
                UseShellExecute = false,
                CreateNoWindow = true
            }
        };
        process.StartInfo.ArgumentList.Add(apiAssembly);
        process.StartInfo.Environment["ASPNETCORE_ENVIRONMENT"] = "Testing";
        process.StartInfo.Environment["ASPNETCORE_URLS"] = "http://127.0.0.1:0";
        process.StartInfo.Environment["Database__Profile"] = "Testing";
        process.StartInfo.Environment["Database__TestingRoot"] = testingRoot;
        process.StartInfo.Environment["Database__TestingPath"] = databasePath;
        process.StartInfo.Environment["Database__TestingFailurePoint"] = point.ToString();
        process.StartInfo.Environment["Database__TestingFailureMode"] = "Pause";
        Assert.True(process.Start());
        return process;
    }

    private static async Task WaitForSignalOrExitAsync(Process process, string signalPath)
    {
        var deadline = DateTimeOffset.UtcNow.AddSeconds(30);
        while (DateTimeOffset.UtcNow < deadline)
        {
            if (File.Exists(signalPath)) return;
            if (process.HasExited) throw new InvalidOperationException($"Fault-injection child exited before its signal (code {process.ExitCode}).");
            await Task.Delay(50);
        }
        throw new TimeoutException("Fault-injection child did not reach the requested interruption point.");
    }

    private static string FindRepositoryRoot()
    {
        for (var current = new DirectoryInfo(AppContext.BaseDirectory); current is not null; current = current.Parent)
            if (File.Exists(Path.Combine(current.FullName, "DeveloperControlCenter.sln"))) return current.FullName;
        throw new DirectoryNotFoundException("Repository root could not be located for the isolated child process.");
    }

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

    private sealed class ThrowAtFault(SqliteStartupFaultPoint point) : ISqliteStartupFaultInjector
    {
        public Task ReachAsync(SqliteStartupFaultPoint reached, CancellationToken cancellationToken) =>
            reached == point ? Task.FromException(new InvalidOperationException("Controlled test interruption.")) : Task.CompletedTask;

        public IInterceptor? CreateMigrationInterceptor() => point == SqliteStartupFaultPoint.DuringMigration
            ? new MigrationMutationInterceptor(this)
            : null;

        private sealed class MigrationMutationInterceptor(ThrowAtFault owner) : DbCommandInterceptor
        {
            private int _triggered;
            public override async ValueTask<int> NonQueryExecutedAsync(DbCommand command, CommandExecutedEventData eventData, int result, CancellationToken cancellationToken = default)
            {
                if ((command.CommandText.Contains("ALTER TABLE", StringComparison.OrdinalIgnoreCase) ||
                     command.CommandText.Contains("CREATE TABLE", StringComparison.OrdinalIgnoreCase) ||
                     command.CommandText.Contains("DROP TABLE", StringComparison.OrdinalIgnoreCase)) &&
                    Interlocked.Exchange(ref _triggered, 1) == 0)
                    await owner.ReachAsync(SqliteStartupFaultPoint.DuringMigration, cancellationToken);
                return result;
            }
        }
    }

    private sealed class CorruptPromotedDatabaseAtPoint(string databasePath) : ISqliteStartupFaultInjector
    {
        private int _triggered;

        public Task ReachAsync(SqliteStartupFaultPoint point, CancellationToken cancellationToken)
        {
            if (point == SqliteStartupFaultPoint.DuringPostPromotionValidation && Interlocked.Exchange(ref _triggered, 1) == 0)
                File.WriteAllBytes(databasePath, RandomNumberGenerator.GetBytes(256));
            return Task.CompletedTask;
        }

        public IInterceptor? CreateMigrationInterceptor() => null;
    }

    private sealed class FileHandleAtReplace(string databasePath) : ISqliteStartupFaultInjector, IAsyncDisposable
    {
        private FileStream? _handle;

        public Task ReachAsync(SqliteStartupFaultPoint point, CancellationToken cancellationToken)
        {
            if (point == SqliteStartupFaultPoint.BeforeFileReplace)
                _handle = new FileStream(databasePath, FileMode.Open, FileAccess.Read, FileShare.Read);
            return Task.CompletedTask;
        }

        public IInterceptor? CreateMigrationInterceptor() => null;

        public async ValueTask DisposeAsync()
        {
            if (_handle is not null) await _handle.DisposeAsync();
        }
    }
}
