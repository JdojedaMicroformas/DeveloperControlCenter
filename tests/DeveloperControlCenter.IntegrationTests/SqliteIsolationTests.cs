using DeveloperControlCenter.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace DeveloperControlCenter.IntegrationTests;

public sealed class SqliteIsolationTests
{
    [Fact]
    public void Missing_profile_and_ambiguous_test_paths_fail_closed()
    {
        Assert.Throws<SqliteDatabaseConfigurationException>(() => SqliteDatabasePathResolver.Resolve(null, "Testing", Directory.GetCurrentDirectory()));
        Assert.Throws<SqliteDatabaseConfigurationException>(() => SqliteDatabasePathResolver.Resolve("Testing", "Testing", Directory.GetCurrentDirectory()));
        Assert.Throws<SqliteDatabaseConfigurationException>(() => SqliteDatabasePathResolver.Resolve("Personal", "Development", Directory.GetCurrentDirectory()));
        Assert.Throws<SqliteDatabaseConfigurationException>(() => SqliteDatabasePathResolver.Resolve("Development", "Production", Directory.GetCurrentDirectory()));

        var root = TestingSqliteDatabase.CreateRoot("dcc-isolation-relative");
        try
        {
            Assert.Throws<SqliteDatabaseConfigurationException>(() => SqliteDatabasePathResolver.Resolve(
                "Testing", "Testing", Directory.GetCurrentDirectory(), testingPath: ".\\personal.db", testingRoot: root));
            Assert.Throws<SqliteDatabaseConfigurationException>(() => SqliteDatabasePathResolver.Resolve(
                "Development", "Testing", Directory.GetCurrentDirectory(), developmentPath: "dev.db", testingPath: Path.Combine(root, "test.db"), testingRoot: root));
            var ambiguousRoot = Path.Combine(Path.GetTempPath(), $"dcc-test-root-{Guid.NewGuid():N}-invalid");
            Directory.CreateDirectory(ambiguousRoot);
            Assert.Throws<SqliteDatabaseConfigurationException>(() => SqliteDatabasePathResolver.Resolve(
                "Testing", "Testing", Directory.GetCurrentDirectory(), testingPath: Path.Combine(ambiguousRoot, "test.db"), testingRoot: ambiguousRoot));
            Directory.Delete(ambiguousRoot);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void Misconfigured_testing_host_fails_before_creating_or_migrating_any_database()
    {
        var root = TestingSqliteDatabase.CreateRoot("dcc-isolation-host");
        var forbidden = Path.Combine(root, "must-not-be-created.db");
        try
        {
            using var factory = new MisconfiguredTestFactory(forbidden);
            var exception = Record.Exception(() => factory.CreateClient());
            Assert.NotNull(exception);
            var messages = new List<string>();
            for (var current = exception; current is not null; current = current.InnerException) messages.Add(current.Message);
            Assert.Contains(messages, message => message.Contains("Testing environment requires Database:Profile=Testing", StringComparison.Ordinal));
            Assert.False(File.Exists(forbidden));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void Testing_database_cannot_alias_personal_or_development_database()
    {
        var root = TestingSqliteDatabase.CreateRoot("dcc-isolation-alias");
        try
        {
            var personal = Path.Combine(root, "personal.db");
            var development = Path.Combine(root, "development.db");
            Assert.Throws<SqliteDatabaseConfigurationException>(() => SqliteDatabasePathResolver.Resolve(
                "Testing", "Testing", Directory.GetCurrentDirectory(), personalPath: personal,
                developmentPath: development, testingPath: personal, testingRoot: root));
            Assert.Throws<SqliteDatabaseConfigurationException>(() => SqliteDatabasePathResolver.Resolve(
                "Testing", "Testing", Directory.GetCurrentDirectory(), personalPath: personal,
                developmentPath: development, testingPath: development, testingRoot: root));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void Testing_database_rejects_a_symlink_or_junction_in_its_path()
    {
        var root = TestingSqliteDatabase.CreateRoot("dcc-isolation-reparse");
        var target = TestingSqliteDatabase.CreateRoot("dcc-isolation-target");
        var link = Path.Combine(root, "linked");
        try
        {
            try { Directory.CreateSymbolicLink(link, target); }
            catch (Exception exception) when (exception is UnauthorizedAccessException or IOException or PlatformNotSupportedException)
            {
                System.Diagnostics.Trace.WriteLine($"Real symlink check not executed: Windows denied creation ({exception.GetType().Name}). Synthetic path rejection remains covered separately.");
                return;
            }
            Assert.Throws<SqliteDatabaseConfigurationException>(() => SqliteDatabasePathResolver.Resolve(
                "Testing", "Testing", Directory.GetCurrentDirectory(),
                testingPath: Path.Combine(link, "test.db"), testingRoot: root));
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
            if (Directory.Exists(target)) Directory.Delete(target, recursive: true);
        }
    }

    [Fact]
    public async Task Sqlite_backup_includes_committed_wal_data_and_restores_cleanly()
    {
        var root = TestingSqliteDatabase.CreateRoot("dcc-sqlite-backup");
        var source = Path.Combine(root, "source.db");
        var backup = Path.Combine(root, "backup.db");
        var restored = Path.Combine(root, "restored.db");
        try
        {
            var builder = new SqliteConnectionStringBuilder { DataSource = source, Mode = SqliteOpenMode.ReadWriteCreate, Pooling = false };
            await using (var live = new SqliteConnection(builder.ToString()))
            {
                await live.OpenAsync();
                await using (var setup = live.CreateCommand())
                {
                    setup.CommandText = "PRAGMA journal_mode=WAL; CREATE TABLE sample(id INTEGER PRIMARY KEY, value TEXT NOT NULL);";
                    await setup.ExecuteNonQueryAsync();
                }
                await using (var insert = live.CreateCommand())
                {
                    insert.CommandText = "INSERT INTO sample(value) VALUES ('committed while WAL is active');";
                    await insert.ExecuteNonQueryAsync();
                }
                Assert.True(File.Exists(source + "-wal"));
                await SqliteDatabaseBackup.CreateConsistentBackupAsync(source, backup);
            }
            await SqliteDatabaseBackup.CreateConsistentBackupAsync(backup, restored);
            await using var verify = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = restored, Mode = SqliteOpenMode.ReadOnly }.ToString());
            await verify.OpenAsync();
            await using var command = verify.CreateCommand();
            command.CommandText = "SELECT value FROM sample;";
            Assert.Equal("committed while WAL is active", await command.ExecuteScalarAsync());
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    private sealed class MisconfiguredTestFactory(string personalDatabasePath) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Testing");
            builder.ConfigureLogging(logging => logging.ClearProviders());
            builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
                new Dictionary<string, string?> { ["Database:PersonalPath"] = personalDatabasePath }));
        }
    }
}
