using DeveloperControlCenter.Domain;
using DeveloperControlCenter.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace DeveloperControlCenter.IntegrationTests;

public sealed class GitHubMigrationTests
{
    [Fact]
    public async Task MigrationBackfillsLegacyRemoteWithoutChangingRepositoryOrProjectIdentity()
    {
        var directory = Path.Combine(Path.GetTempPath(), $"dcc-github-migration-{Guid.NewGuid():N}");
        Directory.CreateDirectory(directory);
        var databasePath = Path.Combine(directory, "state.db");
        try
        {
            var options = new DbContextOptionsBuilder<ControlCenterDbContext>().UseSqlite($"Data Source={databasePath}").Options;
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
