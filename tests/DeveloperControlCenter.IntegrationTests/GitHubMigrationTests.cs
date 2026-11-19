using DeveloperControlCenter.Domain;
using DeveloperControlCenter.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace DeveloperControlCenter.IntegrationTests;

public sealed class GitHubMigrationTests
{
    [Fact]
    public async Task Incremental_migration_of_a_consistent_isolated_copy_preserves_existing_records()
    {
        var directory = TestingSqliteDatabase.CreateRoot("dcc-incremental-copy");
        var sourcePath = Path.Combine(directory, "legacy.db");
        var copyPath = Path.Combine(directory, "migration-copy.db");
        try
        {
            var sourceOptions = new DbContextOptionsBuilder<ControlCenterDbContext>()
                .UseSqlite(TestingSqliteDatabase.ConnectionString(sourcePath)).Options;
            Guid projectId;
            await using (var source = new ControlCenterDbContext(sourceOptions))
            {
                await source.GetService<IMigrator>().MigrateAsync("20261118161742_JiraIntegration");
                var project = new Project { Name = "Isolated legacy project" };
                source.Projects.Add(project);
                await source.SaveChangesAsync();
                projectId = project.Id;
            }

            await SqliteDatabaseBackup.CreateConsistentBackupAsync(sourcePath, copyPath);
            var copyOptions = new DbContextOptionsBuilder<ControlCenterDbContext>()
                .UseSqlite(TestingSqliteDatabase.ConnectionString(copyPath)).Options;
            await using (var upgraded = new ControlCenterDbContext(copyOptions))
            {
                await upgraded.Database.MigrateAsync();
                await upgraded.Database.OpenConnectionAsync();
                Assert.Equal("Isolated legacy project", await upgraded.Projects.Where(x => x.Id == projectId).Select(x => x.Name).SingleAsync());
                var appliedMigrations = (await upgraded.Database.GetAppliedMigrationsAsync()).ToArray();
                Assert.Equal(upgraded.Database.GetMigrations().Count(), appliedMigrations.Length);
                Assert.Contains("20261120120000_AlertHistoryAppendOnly", appliedMigrations);
                await using var integrity = upgraded.Database.GetDbConnection().CreateCommand();
                integrity.CommandText = "PRAGMA integrity_check;";
                Assert.Equal("ok", Convert.ToString(await integrity.ExecuteScalarAsync()));
            }
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }

    [Fact]
    public async Task MigrationBackfillsLegacyRemoteWithoutChangingRepositoryOrProjectIdentity()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"dcc-github-migration-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var databasePath = Path.Combine(directory, "state.db");
        try
        {
            var options = new DbContextOptionsBuilder<ControlCenterDbContext>().UseSqlite(TestingSqliteDatabase.ConnectionString(databasePath)).Options;
            Guid projectId; Guid repositoryId;
            await using (var database = new ControlCenterDbContext(options))
            {
                var migrator = database.GetService<IMigrator>();
                await migrator.MigrateAsync("20261118161742_JiraIntegration");
                var project = new Project { Name = "Legacy project" };
                var repository = new Repository { Project = project, Path = Path.Combine(directory, "repo"), RemoteUrl = "https://github.com/example/legacy.git" };
                database.AddRange(project, repository);
                await database.SaveChangesAsync();
                projectId = project.Id; repositoryId = repository.Id;
                await migrator.MigrateAsync();
                var recovered = await database.Repositories.Include(x => x.Remotes).SingleAsync(x => x.Id == repositoryId);
                Assert.Equal(projectId, recovered.ProjectId);
                Assert.Equal("https://github.com/example/legacy.git", recovered.RemoteUrl);
                var remote = Assert.Single(recovered.Remotes);
                Assert.Equal("origin", remote.Name);
                Assert.Equal(recovered.RemoteUrl, remote.Url);
                Assert.True(remote.IsFetch);
                Assert.True(remote.IsPush);
            }
            await using (var restarted = new ControlCenterDbContext(options))
            {
                Assert.Equal(1, await restarted.RepositoryRemotes.CountAsync());
                Assert.Equal("Legacy project", await restarted.Projects.Where(x => x.Id == projectId).Select(x => x.Name).SingleAsync());
            }
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (Directory.Exists(directory)) Directory.Delete(directory, recursive: true);
        }
    }
}
