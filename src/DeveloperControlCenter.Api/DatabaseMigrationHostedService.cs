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
            var root = exception.GetBaseException();
            var sqlite = FindSqliteException(exception);
            logger.LogError("SQLite startup stopped at stage {Stage}; failure type {FailureType}, HResult {HResult}, SQLite code {SqliteErrorCode}, extended code {SqliteExtendedErrorCode}. Sensitive details were omitted.",
                stage, root.GetType().Name, $"0x{root.HResult:X8}", sqlite?.SqliteErrorCode, sqlite?.SqliteExtendedErrorCode);
            throw new InvalidOperationException($"SQLite startup stopped safely at stage {stage}. The active database was not automatically restored.", exception);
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

            setStage("Promotion.PrepareStaging");
            await faultInjector.ReachAsync(SqliteStartupFaultPoint.AfterStagingValidation, cancellationToken);
            await PrepareForPromotionAsync(stagingPath, "staging", setStage, cancellationToken);
            if (existed)
            {
                await faultInjector.ReachAsync(SqliteStartupFaultPoint.BeforeActiveDatabasePreparation, cancellationToken);
                await PrepareForPromotionAsync(livePath, "active", setStage, cancellationToken);
                setStage("Promotion.FileReplace");
                await faultInjector.ReachAsync(SqliteStartupFaultPoint.BeforeFileReplace, cancellationToken);
                if (!OperatingSystem.IsWindows())
                    throw new PlatformNotSupportedException("Atomic promotion of an existing SQLite database is enabled only on validated Windows runtime builds.");
                File.Replace(stagingPath, livePath, null, ignoreMetadataErrors: false);
                logger.LogInformation("SQLite migration promotion replaced the active database atomically; active path details omitted.");
                await faultInjector.ReachAsync(SqliteStartupFaultPoint.AfterFileReplace, cancellationToken);
                setStage("Promotion.PostValidation");
                await faultInjector.ReachAsync(SqliteStartupFaultPoint.DuringPostPromotionValidation, cancellationToken);
                await ValidatePromotedDatabaseAsync(livePath, cancellationToken);
                logger.LogInformation("SQLite promoted database passed integrity and migration-history validation.");
            }
            else
            {
                setStage("Promotion.FileMove");
                await faultInjector.ReachAsync(SqliteStartupFaultPoint.BeforeFileReplace, cancellationToken);
                File.Move(stagingPath, livePath);
                logger.LogInformation("SQLite initial database was moved into place; active path details omitted.");
                setStage("Promotion.PostValidation");
                await faultInjector.ReachAsync(SqliteStartupFaultPoint.DuringPostPromotionValidation, cancellationToken);
                await ValidatePromotedDatabaseAsync(livePath, cancellationToken);
                logger.LogInformation("New SQLite database passed integrity and migration-history validation.");
            }
        }
        catch
        {
            // Keep successful backups and staging files for diagnosis/recovery. Never restore automatically.
            throw;
        }
    }

    private async Task PrepareForPromotionAsync(string path, string databaseRole, Action<string> setStage, CancellationToken cancellationToken)
    {
        var operation = $"Promotion.{databaseRole}.Open";
        setStage(operation);
        var connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = SqliteOpenMode.ReadWrite,
            Cache = SqliteCacheMode.Private,
            Pooling = false,
            ForeignKeys = true,
            DefaultTimeout = 0
        }.ToString();

        try
        {
            await using (var connection = new SqliteConnection(connectionString))
            {
                await connection.OpenAsync(cancellationToken);

                operation = $"Promotion.{databaseRole}.BusyTimeout";
                setStage(operation);
                await ExecuteNonQueryAsync(connection, "PRAGMA busy_timeout=0;", cancellationToken);

                operation = $"Promotion.{databaseRole}.Checkpoint";
                setStage(operation);
                var (busy, logFrames, checkpointedFrames) = await CheckpointAsync(connection, cancellationToken);
                logger.LogInformation("SQLite promotion checkpoint completed for {DatabaseRole}: mode {CheckpointMode}, busy {Busy}, log frames {LogFrames}, checkpointed frames {CheckpointedFrames}.",
                    databaseRole, "TRUNCATE", busy, logFrames, checkpointedFrames);
                if (busy != 0 || (logFrames >= 0 && checkpointedFrames < logFrames))
                    throw new IOException("SQLite WAL checkpoint was busy or incomplete; promotion was refused.");

                operation = $"Promotion.{databaseRole}.JournalMode";
                setStage(operation);
                var effectiveJournalMode = await ExecuteScalarTextAsync(connection, "PRAGMA journal_mode=DELETE;", cancellationToken);
                logger.LogInformation("SQLite promotion journal mode transition for {DatabaseRole} acquired database-level exclusion: requested {RequestedJournalMode}, effective {EffectiveJournalMode}.",
                    databaseRole, "DELETE", effectiveJournalMode);
                if (!string.Equals(effectiveJournalMode, "delete", StringComparison.OrdinalIgnoreCase))
                    throw new IOException("SQLite did not enter DELETE journal mode; promotion was refused.");

                operation = $"Promotion.{databaseRole}.Integrity";
                setStage(operation);
                await ValidateDatabaseAsync(connection, cancellationToken);
            }

            var wal = InspectSidecar(path + "-wal");
            var shm = InspectSidecar(path + "-shm");
            operation = $"Promotion.{databaseRole}.ExclusiveFileCheck";
            setStage(operation);
            var mainExclusive = CanOpenWithoutSharing(path);
            var walExclusive = !wal.Exists || CanOpenWithoutSharing(path + "-wal");
            var shmExclusive = !shm.Exists || CanOpenWithoutSharing(path + "-shm");
            logger.LogInformation("SQLite promotion resources checked for {DatabaseRole}: main exclusive {MainExclusive}, WAL present {WalPresent}, WAL bytes {WalBytes}, WAL exclusive {WalExclusive}, SHM present {ShmPresent}, SHM bytes {ShmBytes}, SHM exclusive {ShmExclusive}.",
                databaseRole, mainExclusive, wal.Exists, wal.Length, walExclusive, shm.Exists, shm.Length, shmExclusive);
            if (!mainExclusive || !walExclusive || !shmExclusive)
                throw new IOException("SQLite files are still held by another process; safe promotion cannot be guaranteed.");
        }
        catch (Exception exception)
        {
            var sqlite = FindSqliteException(exception);
            logger.LogError("SQLite promotion preparation failed at {Operation} for {DatabaseRole}; type {FailureType}, HResult {HResult}, SQLite code {SqliteErrorCode}, extended code {SqliteExtendedErrorCode}. Sensitive details were omitted.",
                operation, databaseRole, exception.GetBaseException().GetType().Name, $"0x{exception.GetBaseException().HResult:X8}", sqlite?.SqliteErrorCode, sqlite?.SqliteExtendedErrorCode);
            throw;
        }
    }

    private static async Task<(long Busy, long LogFrames, long CheckpointedFrames)> CheckpointAsync(SqliteConnection connection, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA wal_checkpoint(TRUNCATE);";
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        if (!await reader.ReadAsync(cancellationToken))
            throw new InvalidDataException("SQLite did not return a WAL checkpoint result.");
        return (reader.GetInt64(0), reader.GetInt64(1), reader.GetInt64(2));
    }

    private static async Task<string> ExecuteScalarTextAsync(SqliteConnection connection, string commandText, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = commandText;
        return Convert.ToString(await command.ExecuteScalarAsync(cancellationToken)) ?? string.Empty;
    }

    private static async Task ExecuteNonQueryAsync(SqliteConnection connection, string commandText, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.CommandText = commandText;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static (bool Exists, long Length) InspectSidecar(string path)
    {
        SqliteDatabasePathResolver.EnsureNoReparsePoints(path);
        try
        {
            var attributes = File.GetAttributes(path);
            if ((attributes & FileAttributes.Directory) != 0)
                throw new IOException("A SQLite sidecar path unexpectedly refers to a directory.");
            return (true, new FileInfo(path).Length);
        }
        catch (FileNotFoundException)
        {
            return (false, 0);
        }
        catch (DirectoryNotFoundException)
        {
            return (false, 0);
        }
    }

    private static bool CanOpenWithoutSharing(string path)
    {
        try
        {
            using var handle = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
            return true;
        }
        catch (FileNotFoundException)
        {
            return !PathExistsStrict(path);
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static bool PathExistsStrict(string path)
    {
        try
        {
            _ = File.GetAttributes(path);
            return true;
        }
        catch (FileNotFoundException) { return false; }
        catch (DirectoryNotFoundException) { return false; }
    }

    private async Task ValidatePromotedDatabaseAsync(string path, CancellationToken cancellationToken)
    {
        await ValidateDatabaseAsync(path, cancellationToken);
        // Read migration history only after the atomic replacement; no automatic rollback is attempted.
        var (applied, known) = await ReadMigrationStateAsync(path, cancellationToken);
        if (applied.Count != known.Count || applied.Except(known, StringComparer.Ordinal).Any())
            throw new InvalidDataException("The promoted SQLite database does not have the expected migration history.");
    }

    private static async Task ValidateDatabaseAsync(SqliteConnection connection, CancellationToken cancellationToken)
    {
        await using (var integrity = connection.CreateCommand())
        {
            integrity.CommandText = "PRAGMA integrity_check";
            var result = Convert.ToString(await integrity.ExecuteScalarAsync(cancellationToken));
            if (!string.Equals(result, "ok", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("SQLite integrity validation failed.");
        }
        await using (var foreignKeys = connection.CreateCommand())
        {
            foreignKeys.CommandText = "PRAGMA foreign_key_check";
            await using var reader = await foreignKeys.ExecuteReaderAsync(cancellationToken);
            if (await reader.ReadAsync(cancellationToken)) throw new InvalidDataException("SQLite foreign key validation failed.");
        }
    }

    private static SqliteException? FindSqliteException(Exception exception)
    {
        for (var current = exception; current is not null; current = current.InnerException!)
            if (current is SqliteException sqlite) return sqlite;
        return null;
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
        await ValidateDatabaseAsync(connection, ct);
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
