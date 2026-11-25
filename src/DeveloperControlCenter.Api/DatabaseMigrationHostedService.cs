using DeveloperControlCenter.Domain;
using DeveloperControlCenter.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace DeveloperControlCenter.Api;

/// <summary>Owns the database lease for the entire host lifetime and applies migrations without risking the active database.</summary>
public sealed class DatabaseMigrationHostedService(
    SqliteDatabaseLocation location,
    ILogger<DatabaseMigrationHostedService> logger,
    ISqliteStartupFaultInjector faultInjector,
    HostReadiness readiness,
    IDbContextFactory<ControlCenterDbContext> contextFactory,
    TimeProvider timeProvider) : IHostedLifecycleService, IDisposable
{
    private SqliteDatabaseLock? _databaseLock;

    public Task StartingAsync(CancellationToken cancellationToken)
    {
        var stage = "Directory";
        try
        {
            SqliteDatabasePathResolver.PrepareDatabaseDirectory(location);
            stage = "Lock";
            _databaseLock = SqliteDatabaseLock.Acquire(location);
            readiness.MarkDatabaseLockAcquired();
            return Task.CompletedTask;
        }
        catch (Exception exception)
        {
            _databaseLock?.Dispose();
            _databaseLock = null;
            readiness.MarkDatabaseLockReleased();
            readiness.MarkFailed();
            logger.LogError("SQLite startup stopped at stage {Stage}; failure type {FailureType}. Sensitive details were omitted.", stage, exception.GetType().Name);
            throw new InvalidOperationException($"SQLite startup stopped safely at stage {stage}. The active database was not automatically restored.", exception);
        }
    }

    public Task StartAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public async Task StartedAsync(CancellationToken cancellationToken)
    {
        var stage = "DatabaseInitialization";
        try
        {
            await InitializeSafelyAsync(cancellationToken, value => stage = value);
            await MarkInterruptedGitHubRunsAsync(cancellationToken);
            readiness.MarkReady();
        }
        catch (Exception exception)
        {
            _databaseLock?.Dispose();
            _databaseLock = null;
            readiness.MarkDatabaseLockReleased();
            readiness.MarkFailed();
            logger.LogError("SQLite startup stopped at stage {Stage}; failure type {FailureType}. Sensitive details were omitted.", stage, exception.GetType().Name);
            throw new InvalidOperationException($"SQLite startup stopped safely at stage {stage}. The active database was not automatically restored.");
        }
    }

    private async Task MarkInterruptedGitHubRunsAsync(CancellationToken cancellationToken)
    {
        await using var database = await contextFactory.CreateDbContextAsync(cancellationToken);
        var interruptedRuns = await database.GitHubSyncRuns.Where(run => run.State == GitHubSyncRunState.Running).ToListAsync(cancellationToken);
        var now = timeProvider.GetUtcNow();
        foreach (var run in interruptedRuns)
        {
            run.State = GitHubSyncRunState.Interrupted;
            run.CompletedAtUtc = now;
            run.DurationMilliseconds = Math.Max(0, (long)(now - run.StartedAtUtc).TotalMilliseconds);
            run.SafeMessage = "La aplicación se cerró antes de completar esta sincronización; revisa qué repositorios siguen stale.";

            if (run.Mode == GitHubSyncRunMode.Discovery) continue;
            var repositories = database.GitHubRepositories.Where(repository => repository.InstallationId == run.InstallationId);
            if (run.Mode != GitHubSyncRunMode.Full && run.TargetRepositoryIdsJson is not null)
            {
                var ids = System.Text.Json.JsonSerializer.Deserialize<long[]>(run.TargetRepositoryIdsJson) ?? [];
                repositories = repositories.Where(repository => ids.Contains(repository.GitHubId));
            }
            await repositories.ExecuteUpdateAsync(update => update.SetProperty(repository => repository.LastError, run.SafeMessage).SetProperty(repository => repository.LastErrorAtUtc, now), cancellationToken);
            var repositoryIds = await repositories.Select(repository => repository.GitHubId).ToArrayAsync(cancellationToken);
            await database.GitHubItems.Where(item => repositoryIds.Contains(item.GitHubRepositoryId)).ExecuteUpdateAsync(update => update.SetProperty(item => item.IsStale, true), cancellationToken);
        }
        var interruptedJobs = await database.GitHubSyncJobs.Where(job => job.State == GitHubSyncJobState.Queued ||
            job.State == GitHubSyncJobState.Running || job.State == GitHubSyncJobState.CancelRequested).ToListAsync(cancellationToken);
        foreach (var job in interruptedJobs)
        {
            if (job.RunId is null && job.StartedAtUtc is { } startedAt)
                job.RunId = await database.GitHubSyncRuns.AsNoTracking().Where(run => run.InstallationId == job.InstallationId && run.StartedAtUtc >= startedAt)
                    .OrderBy(run => run.StartedAtUtc).Select(run => (Guid?)run.Id).FirstOrDefaultAsync(cancellationToken);
            if (job.RunId is { } runId)
            {
                var run = await database.GitHubSyncRuns.AsNoTracking().SingleOrDefaultAsync(item => item.Id == runId, cancellationToken);
                if (run is not null)
                {
                    job.RepositoriesDiscovered = run.RepositoriesDiscovered;
                    job.RepositoriesPending = run.RepositoriesPending;
                    job.RepositoriesInProgress = run.RepositoriesInProgress;
                    job.RepositoriesSucceeded = run.RepositoriesSucceeded;
                    job.RepositoriesFailed = run.RepositoriesFailed;
                    job.RepositoriesSkipped = run.RepositoriesSkipped;
                    job.RepositoriesCancelled = run.RepositoriesCancelled;
                    job.HttpRequestCount = run.HttpRequestCount;
                    job.ItemsProcessed = run.ItemsProcessed;
                    job.RateLimitResetAtUtc = run.RateLimitResetAtUtc;
                    if (run.State is GitHubSyncRunState.Succeeded or GitHubSyncRunState.PartialSuccess or GitHubSyncRunState.Failed or GitHubSyncRunState.Cancelled)
                    {
                        job.State = run.State switch
                        {
                            GitHubSyncRunState.Succeeded => GitHubSyncJobState.Succeeded,
                            GitHubSyncRunState.PartialSuccess => GitHubSyncJobState.PartialSuccess,
                            GitHubSyncRunState.Cancelled => GitHubSyncJobState.Cancelled,
                            _ => GitHubSyncJobState.Failed
                        };
                        job.CompletedAtUtc = run.CompletedAtUtc ?? now;
                        job.LastProgressAtUtc = run.LastProgressAtUtc ?? job.CompletedAtUtc;
                        job.SafeMessage = run.SafeMessage;
                        continue;
                    }
                }
            }
            job.State = GitHubSyncJobState.Interrupted;
            job.CompletedAtUtc = now;
            job.LastProgressAtUtc = now;
            job.RepositoriesInProgress = 0;
            job.FailureKind ??= "Interrupted";
            job.SafeMessage = "DCC se reinició antes de completar este trabajo. El alcance quedó conservado; inicia otra ejecución explícitamente si deseas reintentar.";
        }
        await database.SaveChangesAsync(cancellationToken);
    }

    public Task StoppingAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task StopAsync(CancellationToken cancellationToken)
    {
        _databaseLock?.Dispose();
        _databaseLock = null;
        readiness.MarkDatabaseLockReleased();
        readiness.MarkFailed();
        return Task.CompletedTask;
    }

    public Task StoppedAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public void Dispose()
    {
        _databaseLock?.Dispose();
        _databaseLock = null;
        readiness.MarkDatabaseLockReleased();
        readiness.MarkFailed();
    }

    private async Task InitializeSafelyAsync(CancellationToken cancellationToken, Action<string> setStage)
    {
        var livePath = location.AbsolutePath;
        var existed = File.Exists(livePath);
        if (existed)
        {
            setStage("Integrity");
            await ValidateDatabaseAsync(livePath, cancellationToken);
            setStage("Schema");
            if (!await HasMigrationHistoryAsync(livePath, cancellationToken))
                throw new InvalidOperationException("An existing SQLite file has no recognized migration history.");
            var (applied, known) = await ReadMigrationStateAsync(livePath, cancellationToken);
            var unknown = applied.Except(known, StringComparer.Ordinal).ToArray();
            if (unknown.Length != 0)
                throw new InvalidOperationException("The SQLite database schema is newer than this application or contains unknown migrations.");
            if (applied.Count == known.Count) return;
        }

        var stamp = DateTimeOffset.UtcNow.ToString("yyyyMMddTHHmmssfffffffZ");
        var directory = Path.GetDirectoryName(livePath)!;
        var backupPath = Path.Combine(directory, $"{Path.GetFileName(livePath)}.backup-{stamp}-{Guid.NewGuid():N}.db");
        var stagingPath = Path.Combine(directory, $"{Path.GetFileName(livePath)}.staging-{Guid.NewGuid():N}.db");

        if (existed)
        {
            setStage("Backup");
            try
            {
                await faultInjector.ReachAsync(SqliteStartupFaultPoint.BeforeBackup, cancellationToken);
                await SqliteDatabaseBackup.CreateConsistentBackupAsync(
                    livePath,
                    backupPath,
                    cancellationToken,
                    token => faultInjector.ReachAsync(SqliteStartupFaultPoint.DuringBackup, token));
            }
            catch (Exception exception)
            {
                throw new InvalidOperationException("A validated online SQLite backup could not be created; the active database was left unchanged.", exception);
            }
            await SqliteDatabaseBackup.CreateConsistentBackupAsync(backupPath, stagingPath, cancellationToken);
        }

        try
        {
            setStage("Migration");
            var optionsBuilder = new DbContextOptionsBuilder<ControlCenterDbContext>().UseSqlite(CreateConnectionString(stagingPath));
            if (faultInjector.CreateMigrationInterceptor() is { } interceptor)
                optionsBuilder.AddInterceptors(interceptor);
            var options = optionsBuilder.Options;
            await using (var context = new ControlCenterDbContext(options))
                await context.Database.MigrateAsync(cancellationToken);

            setStage("Integrity");
            await ValidateDatabaseAsync(stagingPath, cancellationToken);
            var (stagedApplied, stagedKnown) = await ReadMigrationStateAsync(stagingPath, cancellationToken);
            if (stagedApplied.Count != stagedKnown.Count || stagedApplied.Except(stagedKnown, StringComparer.Ordinal).Any())
                throw new InvalidOperationException("The staged SQLite database did not reach the expected migration state.");
            if (existed) await EnsureDataPreservedAsync(backupPath, stagingPath, cancellationToken);

            SqliteConnection.ClearAllPools();
            setStage("Promotion");
            await faultInjector.ReachAsync(SqliteStartupFaultPoint.AfterStagingValidation, cancellationToken);
            if (existed)
            {
                await faultInjector.ReachAsync(SqliteStartupFaultPoint.BeforeFileReplace, cancellationToken);
                if (File.Exists(livePath + "-wal") || File.Exists(livePath + "-shm"))
                    throw new IOException("SQLite sidecar files remain open; safe promotion cannot be guaranteed.");
                if (!OperatingSystem.IsWindows())
                    throw new PlatformNotSupportedException("Atomic promotion of an existing SQLite database is enabled only on validated Windows runtime builds.");
                File.Replace(stagingPath, livePath, null, ignoreMetadataErrors: false);
                await faultInjector.ReachAsync(SqliteStartupFaultPoint.AfterFileReplace, cancellationToken);
            }
            else
            {
                File.Move(stagingPath, livePath);
            }
        }
        catch
        {
            SqliteConnection.ClearAllPools();
            // Keep successful backups and staging files for diagnosis/recovery. Never restore automatically.
            throw;
        }
    }

    private async Task<(HashSet<string> Applied, HashSet<string> Known)> ReadMigrationStateAsync(string path, CancellationToken ct)
    {
        var options = new DbContextOptionsBuilder<ControlCenterDbContext>().UseSqlite(CreateConnectionString(path)).Options;
        await using var context = new ControlCenterDbContext(options);
        var applied = (await context.Database.GetAppliedMigrationsAsync(ct)).ToHashSet(StringComparer.Ordinal);
        var known = context.Database.GetMigrations().ToHashSet(StringComparer.Ordinal);
        return (applied, known);
    }

    private static async Task<bool> HasMigrationHistoryAsync(string path, CancellationToken ct)
    {
        await using var connection = new SqliteConnection(CreateConnectionString(path, readOnly: true));
        await connection.OpenAsync(ct);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT EXISTS(SELECT 1 FROM sqlite_master WHERE type='table' AND name='__EFMigrationsHistory')";
        return Convert.ToInt64(await command.ExecuteScalarAsync(ct)) == 1;
    }

    private static async Task ValidateDatabaseAsync(string path, CancellationToken ct)
    {
        await using var connection = new SqliteConnection(CreateConnectionString(path, readOnly: true));
        await connection.OpenAsync(ct);
        await using (var integrity = connection.CreateCommand())
        {
            integrity.CommandText = "PRAGMA integrity_check";
            var result = Convert.ToString(await integrity.ExecuteScalarAsync(ct));
            if (!string.Equals(result, "ok", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("SQLite integrity validation failed.");
        }
        await using (var foreignKeys = connection.CreateCommand())
        {
            foreignKeys.CommandText = "PRAGMA foreign_key_check";
            await using var reader = await foreignKeys.ExecuteReaderAsync(ct);
            if (await reader.ReadAsync(ct)) throw new InvalidDataException("SQLite foreign key validation failed.");
        }
    }

    private static async Task EnsureDataPreservedAsync(string backupPath, string stagedPath, CancellationToken ct)
    {
        await using var before = new SqliteConnection(CreateConnectionString(backupPath, readOnly: true));
        await using var after = new SqliteConnection(CreateConnectionString(stagedPath, readOnly: true));
        await before.OpenAsync(ct);
        await after.OpenAsync(ct);
        var tables = new List<string>();
        await using (var command = before.CreateCommand())
        {
            command.CommandText = "SELECT name FROM sqlite_master WHERE type='table' AND name NOT LIKE 'sqlite_%' AND name <> '__EFMigrationsHistory'";
            await using var reader = await command.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct)) tables.Add(reader.GetString(0));
        }
        foreach (var table in tables)
        {
            await using var countBefore = before.CreateCommand();
            countBefore.CommandText = $"SELECT COUNT(*) FROM \"{table.Replace("\"", "\"\"")}\"";
            var oldCount = Convert.ToInt64(await countBefore.ExecuteScalarAsync(ct));
            await using var exists = after.CreateCommand();
            exists.CommandText = "SELECT EXISTS(SELECT 1 FROM sqlite_master WHERE type='table' AND name=$name)";
            exists.Parameters.AddWithValue("$name", table);
            if (Convert.ToInt64(await exists.ExecuteScalarAsync(ct)) != 1)
                throw new InvalidDataException("A table with existing records is missing from the staged database.");
            await using var countAfter = after.CreateCommand();
            countAfter.CommandText = $"SELECT COUNT(*) FROM \"{table.Replace("\"", "\"\"")}\"";
            if (Convert.ToInt64(await countAfter.ExecuteScalarAsync(ct)) < oldCount)
                throw new InvalidDataException("The staged migration reduced a table's existing record count.");
        }
    }

    private static string CreateConnectionString(string path, bool readOnly = false) => new SqliteConnectionStringBuilder
    {
        DataSource = path,
        Mode = readOnly ? SqliteOpenMode.ReadOnly : SqliteOpenMode.ReadWriteCreate,
        Cache = SqliteCacheMode.Private,
        Pooling = false,
        ForeignKeys = true
    }.ToString();
}
