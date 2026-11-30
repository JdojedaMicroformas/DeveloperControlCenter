using DeveloperControlCenter.Application.GitHub;
using DeveloperControlCenter.Domain;
using DeveloperControlCenter.Infrastructure.GitHub;
using DeveloperControlCenter.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace DeveloperControlCenter.Api;

public sealed partial class GitHubSyncJobQueue
{
    private const int CancellationWriteAttempts = 3;
    private const int CancellationCommandTimeoutSeconds = 1;
    private static readonly TimeSpan CancellationWriteBudget = TimeSpan.FromSeconds(5);

    public async Task<bool> CancelAsync(Guid id, CancellationToken cancellationToken)
    {
        var requestedAt = _clock.GetUtcNow();
        var job = await ReadCancellableJobAsync(id, cancellationToken);
        if (job?.State == GitHubSyncJobState.Queued)
        {
            var cancelledWhileQueued = await WriteJobStateAsync(async (database, token) =>
            {
                var changed = await database.GitHubSyncJobs.Where(item => item.Id == id && item.State == GitHubSyncJobState.Queued)
                    .ExecuteUpdateAsync(update => update.SetProperty(item => item.State, GitHubSyncJobState.Cancelled)
                        .SetProperty(item => item.CompletedAtUtc, requestedAt).SetProperty(item => item.CancellationRequestedAtUtc, requestedAt)
                        .SetProperty(item => item.LastProgressAtUtc, requestedAt)
                        .SetProperty(item => item.SafeMessage, "La ejecución fue cancelada antes de iniciar."), token);
                return changed != 0;
            }, id, cancellationToken);
            if (cancelledWhileQueued)
            {
                ReleaseAdmission(job.InstallationId, id);
                return true;
            }

            job = await ReadCancellableJobAsync(id, cancellationToken);
        }

        if (job?.State == GitHubSyncJobState.CancelRequested) return true;
        if (job?.State != GitHubSyncJobState.Running) return false;

        // Signal before taking a SQLite write reservation. The worker may still own the cache
        // transaction and needs the signal to roll it back.
        if (_cancellations.TryGetValue(id, out var cancellation))
        {
            try { await cancellation.CancelAsync(); }
            catch (ObjectDisposedException) { return false; }
        }
        else
        {
            return false;
        }
        if (_testHook is not null)
            await _testHook.ReachAsync(GitHubSyncJobTestPoint.CancellationSignalledBeforePersistence, id, cancellationToken);

        return await WriteJobStateAsync(async (database, token) =>
        {
            var current = await database.GitHubSyncJobs.SingleOrDefaultAsync(item => item.Id == id, token);
            if (current is null) return false;
            if (current.State is GitHubSyncJobState.CancelRequested or GitHubSyncJobState.Cancelled) return true;
            if (current.State == GitHubSyncJobState.Interrupted) return current.CancellationRequestedAtUtc is not null;
            if (current.State != GitHubSyncJobState.Running || await HasTerminalRunAsync(database, current, token)) return false;
            current.State = GitHubSyncJobState.CancelRequested;
            current.CancellationRequestedAtUtc = requestedAt;
            current.LastProgressAtUtc = requestedAt;
            await database.SaveChangesAsync(token);
            return true;
        }, id, cancellationToken);
    }

    private async Task<GitHubSyncJob?> ReadCancellableJobAsync(Guid id, CancellationToken token)
    {
        await using var database = await _databases.CreateDbContextAsync(token);
        database.Database.SetCommandTimeout(CancellationCommandTimeoutSeconds);
        try
        {
            var job = await database.GitHubSyncJobs.AsNoTracking().SingleOrDefaultAsync(item => item.Id == id, token);
            return job?.State == GitHubSyncJobState.Running && await HasTerminalRunAsync(database, job, token) ? null : job;
        }
        catch (SqliteException exception) when (exception.SqliteErrorCode is 5 or 6)
        {
            throw new GitHubSyncStatePersistenceException(exception);
        }
    }

    private static Task<bool> HasTerminalRunAsync(ControlCenterDbContext database, GitHubSyncJob job, CancellationToken token) =>
        database.GitHubSyncRuns.AnyAsync(run => run.InstallationId == job.InstallationId &&
            (job.RunId != null ? run.Id == job.RunId : run.StartedAtUtc >= (job.StartedAtUtc ?? job.RequestedAtUtc)) &&
            run.State != GitHubSyncRunState.Running, token);

    private async Task FinalizeCancellationAsync(Guid jobId, GitHubSyncCancellation? cancellation)
    {
        try
        {
            if (_testHook is not null)
            {
                if (cancellation is not null)
                    await _testHook.ReachAsync(GitHubSyncJobTestPoint.PersistenceCancellationObserved, cancellation.RunId, CancellationToken.None);
                await _testHook.ReachAsync(GitHubSyncJobTestPoint.WorkerCancellationObserved, jobId, CancellationToken.None);
            }

            await WriteJobStateAsync(async (database, token) =>
            {
                var job = await database.GitHubSyncJobs.SingleAsync(item => item.Id == jobId, token);
                if (job.State is not (GitHubSyncJobState.Running or GitHubSyncJobState.CancelRequested)) return false;
                var runId = cancellation?.RunId ?? job.RunId;
                var run = await database.GitHubSyncRuns.Where(item => item.InstallationId == job.InstallationId &&
                        (runId != null ? item.Id == runId : item.StartedAtUtc >= (job.StartedAtUtc ?? job.RequestedAtUtc)))
                    .OrderByDescending(item => item.StartedAtUtc).FirstOrDefaultAsync(token);
                var now = _clock.GetUtcNow();
                var interrupted = Volatile.Read(ref _isStopping) != 0;
                var message = interrupted ? "La aplicación se cerró durante la ejecución." : "La sincronización fue cancelada.";
                if (run is not null)
                {
                    if (run.State == GitHubSyncRunState.Running)
                    {
                        run.State = interrupted ? GitHubSyncRunState.Interrupted : GitHubSyncRunState.Cancelled;
                        run.CompletedAtUtc = now;
                        run.DurationMilliseconds = Math.Max(0, (long)(now - run.StartedAtUtc).TotalMilliseconds);
                        run.LastProgressAtUtc = now;
                        run.RepositoriesCancelled = Math.Max(0, run.RepositoriesDiscovered - run.RepositoriesSucceeded - run.RepositoriesFailed - run.RepositoriesSkipped);
                        run.RepositoriesInProgress = 0;
                        run.RepositoriesPending = 0;
                        run.CurrentRepositoryId = null;
                        run.CurrentOperation = null;
                        run.SafeMessage = message;
                        if (run.Mode == GitHubSyncRunMode.Discovery && cancellation is not null)
                        {
                            run.HttpRequestCount = cancellation.RequestCount;
                            // EF can assign generated IDs before a failed commit. Keep the
                            // original snapshots detached and clone them for every attempt.
                            database.GitHubSyncOperationResults.AddRange(cancellation.Operations.Select(operation =>
                                (GitHubSyncOperationResult)database.Entry(operation).CurrentValues.ToObject()));
                        }
                    }

                    CopyRunProgress(job, run);
                }

                job.State = run is null ? (interrupted ? GitHubSyncJobState.Interrupted : GitHubSyncJobState.Cancelled) : MapState(run.State.ToString());
                if (job.State == GitHubSyncJobState.Cancelled) job.CancellationRequestedAtUtc ??= now;
                job.CompletedAtUtc = run?.CompletedAtUtc ?? now;
                job.LastProgressAtUtc = job.CompletedAtUtc;
                job.SafeMessage = run?.SafeMessage ?? message;
                job.FailureKind = job.State is GitHubSyncJobState.Cancelled or GitHubSyncJobState.Interrupted ? job.State.ToString() : null;
                await database.SaveChangesAsync(token);
                return true;
            }, jobId, CancellationToken.None);
        }
        catch (GitHubSyncStatePersistenceException exception)
        {
            // If storage cannot commit, leave the pair active for startup reconciliation.
            // Writing a terminal Job by itself would make the failed finalization permanent.
            var sqlite = exception.GetBaseException() as SqliteException;
            _logger.LogWarning("GitHub job {JobId} cancellation deferred to startup reconciliation. Failure type {FailureType}, SQLite code {Code}, extended code {ExtendedCode}.",
                jobId, exception.InnerException?.GetType().Name, sqlite?.SqliteErrorCode, sqlite?.SqliteExtendedErrorCode);
            if (_testHook is not null)
                await _testHook.ReachAsync(GitHubSyncJobTestPoint.CancellationFinalizationDeferred, jobId, CancellationToken.None);
        }
    }

    private async Task FinalizeResultAsync(Guid jobId, GitHubRecoveryResult result)
    {
        try
        {
            await WriteJobStateAsync(async (database, token) =>
            {
                var job = await database.GitHubSyncJobs.SingleAsync(item => item.Id == jobId, token);
                if (job.State is not (GitHubSyncJobState.Running or GitHubSyncJobState.CancelRequested)) return false;
                var run = await database.GitHubSyncRuns.AsNoTracking().Where(item => item.InstallationId == job.InstallationId &&
                        (result.RunId != Guid.Empty ? item.Id == result.RunId : item.StartedAtUtc >= (job.StartedAtUtc ?? job.RequestedAtUtc)))
                    .OrderByDescending(item => item.StartedAtUtc).FirstOrDefaultAsync(token);
                if (run is not null)
                {
                    CopyRunProgress(job, run);
                    job.RateLimitResetAtUtc = await database.GitHubInstallations.AsNoTracking()
                        .Where(item => item.Id == run.InstallationId).Select(item => item.RateLimitResetAtUtc).SingleOrDefaultAsync(token);
                }
                else
                {
                    job.RepositoriesDiscovered = result.RepositoriesRequested;
                    job.RepositoriesSucceeded = result.RepositoriesSucceeded;
                    job.RepositoriesFailed = result.RepositoriesFailed;
                    job.ItemsProcessed = result.ItemsProcessed;
                }
                job.State = MapState(run?.State.ToString() ?? result.State);
                job.CompletedAtUtc = _clock.GetUtcNow();
                job.LastProgressAtUtc = job.CompletedAtUtc;
                job.CurrentRepositoryId = null;
                job.CurrentOperation = null;
                job.SafeMessage = run?.SafeMessage ?? result.Message;
                job.FailureKind = null;
                await database.SaveChangesAsync(token);
                return true;
            }, null, CancellationToken.None);
        }
        catch (GitHubSyncStatePersistenceException exception)
        {
            // The run and cache may already be committed. Preserve that result and let startup
            // project the terminal run into the job instead of manufacturing a failed summary.
            var sqlite = exception.GetBaseException() as SqliteException;
            _logger.LogWarning("GitHub job {JobId} result summary deferred to startup reconciliation. Failure type {FailureType}, SQLite code {Code}, extended code {ExtendedCode}.",
                jobId, exception.InnerException?.GetType().Name, sqlite?.SqliteErrorCode, sqlite?.SqliteExtendedErrorCode);
        }
    }

    private async Task<bool> WriteJobStateAsync(
        Func<ControlCenterDbContext, CancellationToken, Task<bool>> write, Guid? cancellationJobId, CancellationToken caller)
    {
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(caller);
        budget.CancelAfter(CancellationWriteBudget);
        Exception? original = null;
        try
        {
            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    await using var database = await _databases.CreateDbContextAsync(budget.Token);
                    database.Database.SetCommandTimeout(CancellationCommandTimeoutSeconds);
                    var connection = (SqliteConnection)database.Database.GetDbConnection();
                    connection.DefaultTimeout = CancellationCommandTimeoutSeconds;
                    await database.Database.OpenConnectionAsync(budget.Token);
                    // Reserve the writer before reading state. A deferred read snapshot can
                    // fail its later write upgrade even if the competing writer is brief.
                    await using var transaction = await database.Database.BeginTransactionAsync(budget.Token);
                    var result = await write(database, budget.Token);
                    await transaction.CommitAsync(budget.Token);
                    return result;
                }
                catch (Exception exception) when (exception is SqliteException or DbUpdateException)
                {
                    original ??= exception;
                    if (attempt >= CancellationWriteAttempts || exception.GetBaseException() is not SqliteException { SqliteErrorCode: 5 })
                        throw new GitHubSyncStatePersistenceException(original);

                    if (_testHook is not null && cancellationJobId is { } jobId)
                        await _testHook.ReachAsync(GitHubSyncJobTestPoint.CancellationPersistenceRetry, jobId, budget.Token);
                    await Task.Delay(TimeSpan.FromMilliseconds(75 * attempt), budget.Token);
                }
            }
        }
        catch (OperationCanceledException exception) when (!caller.IsCancellationRequested)
        {
            throw new GitHubSyncStatePersistenceException(original ?? exception);
        }
    }
}

public sealed class GitHubSyncStatePersistenceException(Exception cause)
    : Exception("No se pudo confirmar el estado en el almacenamiento local.", cause);
