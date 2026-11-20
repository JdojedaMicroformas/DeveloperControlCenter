using Microsoft.Data.Sqlite;

namespace DeveloperControlCenter.Infrastructure.Persistence;

/// <summary>Creates a transactionally consistent SQLite snapshot, including committed WAL content.</summary>
public static class SqliteDatabaseBackup
{
    public static async Task CreateConsistentBackupAsync(
        string sourcePath,
        string destinationPath,
        CancellationToken cancellationToken = default,
        Func<CancellationToken, Task>? afterDestinationCreated = null)
    {
        var source = CanonicalFilePath(sourcePath, "source");
        var destination = CanonicalFilePath(destinationPath, "destination");
        if (string.Equals(source, destination, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Backup source and destination must be different files.", nameof(destinationPath));
        if (!File.Exists(source)) throw new FileNotFoundException("SQLite backup source was not found.", source);
        if (File.Exists(destination)) throw new IOException("SQLite backup destination already exists; refusing to overwrite it.");
        var destinationDirectory = Path.GetDirectoryName(destination)!;
        if (!Directory.Exists(destinationDirectory)) throw new DirectoryNotFoundException("SQLite backup destination directory must already exist.");

        var sourceBuilder = new SqliteConnectionStringBuilder { DataSource = source, Mode = SqliteOpenMode.ReadOnly, Cache = SqliteCacheMode.Private, Pooling = false };
        var destinationBuilder = new SqliteConnectionStringBuilder { DataSource = destination, Mode = SqliteOpenMode.ReadWrite, Cache = SqliteCacheMode.Private, Pooling = false };
        var destinationCreated = false;
        try
        {
            using (new FileStream(destination, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
                destinationCreated = true;
            if (afterDestinationCreated is not null)
                await afterDestinationCreated(cancellationToken);
            await using var sourceConnection = new SqliteConnection(sourceBuilder.ToString());
            await using var destinationConnection = new SqliteConnection(destinationBuilder.ToString());
            await sourceConnection.OpenAsync(cancellationToken);
            await destinationConnection.OpenAsync(cancellationToken);
            sourceConnection.BackupDatabase(destinationConnection);
            await AssertHealthyAsync(destinationConnection, cancellationToken);
        }
        catch
        {
            SqliteConnection.ClearAllPools();
            if (destinationCreated && File.Exists(destination)) File.Delete(destination);
            throw;
        }
    }

    private static async Task AssertHealthyAsync(SqliteConnection connection, CancellationToken cancellationToken)
    {
        await using (var integrity = connection.CreateCommand())
        {
            integrity.CommandText = "PRAGMA integrity_check;";
            var result = Convert.ToString(await integrity.ExecuteScalarAsync(cancellationToken));
            if (!string.Equals(result, "ok", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The SQLite backup failed its integrity check.");
        }
        await using var foreignKeys = connection.CreateCommand();
        foreignKeys.CommandText = "PRAGMA foreign_key_check;";
        await using var reader = await foreignKeys.ExecuteReaderAsync(cancellationToken);
        if (await reader.ReadAsync(cancellationToken))
            throw new InvalidDataException("The SQLite backup contains foreign key violations.");
    }

    private static string CanonicalFilePath(string path, string label)
    {
        if (!Path.IsPathFullyQualified(path)) throw new ArgumentException($"SQLite backup {label} path must be absolute.", label);
        var canonical = Path.GetFullPath(path);
        SqliteDatabasePathResolver.EnsureNoReparsePoints(canonical);
        return canonical;
    }
}
