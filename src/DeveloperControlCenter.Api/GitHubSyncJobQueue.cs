using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using DeveloperControlCenter.Application.GitHub;
using DeveloperControlCenter.Domain;
using DeveloperControlCenter.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace DeveloperControlCenter.Api;

public sealed record GitHubSyncJobRequest(Guid InstallationId, string Mode, IReadOnlyList<long>? RepositoryIds = null, Guid? ProjectId = null);
public sealed record GitHubSyncJobView(Guid JobId, Guid InstallationId, Guid? RunId, string Mode, string State,
    DateTimeOffset RequestedAtUtc, DateTimeOffset? StartedAtUtc, DateTimeOffset? CompletedAtUtc,
    GitHubRecoveryResult? Result, string? Message, int RepositoriesDiscovered = 0, int RepositoriesPending = 0, int RepositoriesInProgress = 0, int RepositoriesSucceeded = 0,
    int RepositoriesFailed = 0, int RepositoriesSkipped = 0, int RepositoriesCancelled = 0, int HttpRequestCount = 0, int ItemsProcessed = 0,
    DateTimeOffset? LastProgressAtUtc = null, DateTimeOffset? RateLimitResetAtUtc = null,
    long? CurrentRepositoryId = null, string? CurrentOperation = null, string? FailureKind = null);

/// <summary>Durably admits jobs in SQLite before returning them to HTTP callers.</summary>
public sealed class GitHubSyncJobQueue : BackgroundService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly Channel<Guid> _channel;
    private readonly SemaphoreSlim _queueSlots;
    private readonly SemaphoreSlim _admission = new(1, 1);
    private readonly IDbContextFactory<ControlCenterDbContext> _databases;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly HostReadiness _readiness;
    private readonly TimeProvider _clock;
    private readonly ILogger<GitHubSyncJobQueue> _logger;
    private readonly IGitHubSyncJobTestHook? _testHook;
    private readonly ConcurrentDictionary<Guid, CancellationTokenSource> _cancellations = new();
    private readonly ConcurrentDictionary<Guid, Guid> _activeInstallations = new();
    private readonly int _parallelJobs;
    private int _stopStarted;
    private int _isStopping;

    public GitHubSyncJobQueue(IDbContextFactory<ControlCenterDbContext> databases, IServiceScopeFactory scopeFactory,
        HostReadiness readiness, IConfiguration configuration, TimeProvider clock, ILogger<GitHubSyncJobQueue> logger,
        IGitHubSyncJobTestHook? testHook = null)
    {
        _databases = databases;
        _scopeFactory = scopeFactory;
        _readiness = readiness;
        _clock = clock;
        _logger = logger;
        _testHook = testHook;
        var capacity = Math.Clamp(configuration.GetValue("GitHubSync:QueueCapacity", 8), 1, 64);
        _parallelJobs = Math.Clamp(configuration.GetValue("GitHubSync:ParallelJobs", 2), 1, 5);
        _queueSlots = new SemaphoreSlim(capacity, capacity);
        _channel = Channel.CreateBounded<Guid>(new BoundedChannelOptions(capacity)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = false,
            SingleWriter = false,
            AllowSynchronousContinuations = false
        });
    }

    public async Task<GitHubSyncJobView> EnqueueAsync(GitHubSyncJobRequest request, string? idempotencyKey, CancellationToken cancellationToken)
    {
        var normalized = Normalize(request);
        var key = NormalizeIdempotencyKey(idempotencyKey);
        var scopeJson = JsonSerializer.Serialize(normalized, JsonOptions);
        var payloadHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(scopeJson)));
        await _admission.WaitAsync(cancellationToken);
        try
        {
            if (Volatile.Read(ref _isStopping) != 0)
                throw new GitHubSyncQueueFullException("La aplicación está cerrando y no admite sincronizaciones nuevas.");
            await using var database = await _databases.CreateDbContextAsync(cancellationToken);
            var duplicate = await database.GitHubSyncJobs.AsNoTracking()
                .SingleOrDefaultAsync(job => job.InstallationId == normalized.InstallationId && job.IdempotencyKey == key, cancellationToken);
            if (duplicate is not null)
            {
                if (!string.Equals(duplicate.PayloadHash, payloadHash, StringComparison.Ordinal))
                    throw new GitHubSyncIdempotencyConflictException();
                return ToView(duplicate);
            }
            if (!await database.GitHubInstallations.AnyAsync(installation => installation.Id == normalized.InstallationId, cancellationToken))
                throw new KeyNotFoundException("La instalación GitHub no existe.");
            if (normalized.ProjectId is { } projectId && !await database.Projects.AnyAsync(project => project.Id == projectId, cancellationToken))
                throw new KeyNotFoundException("El proyecto no existe.");

            var alreadyActive = await database.GitHubSyncJobs.AnyAsync(job => job.InstallationId == normalized.InstallationId &&
                (job.State == GitHubSyncJobState.Queued || job.State == GitHubSyncJobState.Running || job.State == GitHubSyncJobState.CancelRequested), cancellationToken);
            if (alreadyActive || _activeInstallations.ContainsKey(normalized.InstallationId)) throw new GitHubSyncConflictException();
            if (!_queueSlots.Wait(0)) throw new GitHubSyncQueueFullException();

            var jobId = Guid.NewGuid();
            if (!_activeInstallations.TryAdd(normalized.InstallationId, jobId))
            {
                _queueSlots.Release();
                throw new GitHubSyncConflictException();
            }

            var job = new GitHubSyncJob
            {
                Id = jobId,
                InstallationId = normalized.InstallationId,
                Mode = normalized.Mode,
                ScopeJson = scopeJson,
                IdempotencyKey = key,
                PayloadHash = payloadHash,
                RequestedAtUtc = _clock.GetUtcNow(),
                State = GitHubSyncJobState.Queued
            };
            database.GitHubSyncJobs.Add(job);
            try
            {
                await database.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException)
            {
                database.ChangeTracker.Clear();
                ReleaseAdmission(normalized.InstallationId, jobId);
                var sameKey = await database.GitHubSyncJobs.AsNoTracking()
                    .SingleOrDefaultAsync(existing => existing.InstallationId == normalized.InstallationId && existing.IdempotencyKey == key, cancellationToken);
                if (sameKey is not null && sameKey.PayloadHash == payloadHash) return ToView(sameKey);
                if (await database.GitHubSyncJobs.AnyAsync(existing => existing.InstallationId == normalized.InstallationId &&
                    (existing.State == GitHubSyncJobState.Queued || existing.State == GitHubSyncJobState.Running || existing.State == GitHubSyncJobState.CancelRequested), cancellationToken))
                    throw new GitHubSyncConflictException();
                throw;
            }

            if (_testHook is not null) await _testHook.ReachAsync(GitHubSyncJobTestPoint.JobPersistedBeforeEnqueue, jobId, cancellationToken);

            var cancellation = new CancellationTokenSource();
            _cancellations[jobId] = cancellation;
            if (!_channel.Writer.TryWrite(jobId))
            {
                job.State = GitHubSyncJobState.Interrupted;
                job.CompletedAtUtc = _clock.GetUtcNow();
                job.SafeMessage = "El trabajo quedó registrado, pero el host dejó de admitir ejecuciones antes de encolarlo.";
                await database.SaveChangesAsync(CancellationToken.None);
                _cancellations.TryRemove(jobId, out _);
                cancellation.Dispose();
                ReleaseAdmission(normalized.InstallationId, jobId);
                throw new GitHubSyncQueueFullException();
            }
            return ToView(job);
        }
        finally { _admission.Release(); }
    }

    public async Task<GitHubSyncJobView?> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        await using var database = await _databases.CreateDbContextAsync(cancellationToken);
        var job = await database.GitHubSyncJobs.AsNoTracking().SingleOrDefaultAsync(item => item.Id == id, cancellationToken);
        return job is null ? null : ToView(job);
    }

    public async Task<GitHubSyncJobView?> GetActiveAsync(Guid installationId, CancellationToken cancellationToken)
    {
        await using var database = await _databases.CreateDbContextAsync(cancellationToken);
        var job = await database.GitHubSyncJobs.AsNoTracking().Where(item => item.InstallationId == installationId &&
                (item.State == GitHubSyncJobState.Queued || item.State == GitHubSyncJobState.Running || item.State == GitHubSyncJobState.CancelRequested))
            .FirstOrDefaultAsync(cancellationToken);
        return job is null ? null : ToView(job);
    }

    public async Task<GitHubSyncJobView?> GetLatestAsync(Guid installationId, CancellationToken cancellationToken)
    {
        await using var database = await _databases.CreateDbContextAsync(cancellationToken);
        var job = await database.GitHubSyncJobs.FromSqlInterpolated($"SELECT * FROM \"GitHubSyncJobs\" WHERE \"InstallationId\" = {installationId} ORDER BY \"RequestedAtUtc\" DESC LIMIT 1")
            .AsNoTracking().FirstOrDefaultAsync(cancellationToken);
        return job is null ? null : ToView(job);
    }

    public async Task<bool> CancelAsync(Guid id, CancellationToken cancellationToken)
    {
        await using var database = await _databases.CreateDbContextAsync(cancellationToken);
        var job = await database.GitHubSyncJobs.SingleOrDefaultAsync(item => item.Id == id, cancellationToken);
        if (job is null) return false;
        var now = _clock.GetUtcNow();
        if (job.State == GitHubSyncJobState.Queued)
        {
            var changed = await database.GitHubSyncJobs.Where(item => item.Id == id && item.State == GitHubSyncJobState.Queued)
                .ExecuteUpdateAsync(update => update.SetProperty(item => item.State, GitHubSyncJobState.Cancelled)
                    .SetProperty(item => item.CompletedAtUtc, now).SetProperty(item => item.CancellationRequestedAtUtc, now)
                    .SetProperty(item => item.SafeMessage, "La ejecución fue cancelada antes de iniciar."), cancellationToken);
            if (changed == 0) return false;
            ReleaseAdmission(job.InstallationId, id);
            return true;
        }
        if (job.State != GitHubSyncJobState.Running) return false;
        // The run may already be durably terminal while this queue row is still being
        // finalized. In that case cancellation is too late and must not be acknowledged.
        if (job.StartedAtUtc is { } startedAt && await database.GitHubSyncRuns.AnyAsync(run =>
                run.InstallationId == job.InstallationId && run.StartedAtUtc >= startedAt &&
                run.State != GitHubSyncRunState.Running, cancellationToken))
            return false;
        var cancellation = _cancellations.GetOrAdd(id, static _ => new CancellationTokenSource());
        await cancellation.CancelAsync();
        if (_testHook is not null) await _testHook.ReachAsync(GitHubSyncJobTestPoint.CancellationSignalledBeforePersistence, id, cancellationToken);
        var updated = await database.GitHubSyncJobs.Where(item => item.Id == id && item.State == GitHubSyncJobState.Running)
            .ExecuteUpdateAsync(update => update.SetProperty(item => item.State, GitHubSyncJobState.CancelRequested)
                .SetProperty(item => item.CancellationRequestedAtUtc, now)
                .SetProperty(item => item.LastProgressAtUtc, now), cancellationToken);
        if (updated != 0) return true;
        var terminal = await database.GitHubSyncJobs.AsNoTracking().Where(item => item.Id == id)
            .Select(item => item.State).SingleOrDefaultAsync(cancellationToken);
        return terminal is GitHubSyncJobState.Cancelled or GitHubSyncJobState.Interrupted;
    }

    public async Task<GitHubSyncJobView> RetryAsync(Guid id, string? idempotencyKey, CancellationToken cancellationToken)
    {
        GitHubSyncJobRequest request;
        await using (var database = await _databases.CreateDbContextAsync(cancellationToken))
        {
            var prior = await database.GitHubSyncJobs.AsNoTracking().SingleOrDefaultAsync(job => job.Id == id, cancellationToken)
                ?? throw new KeyNotFoundException();
            if (prior.State is GitHubSyncJobState.Queued or GitHubSyncJobState.Running or GitHubSyncJobState.CancelRequested or GitHubSyncJobState.Succeeded)
                throw new GitHubSyncConflictException();
            request = JsonSerializer.Deserialize<GitHubSyncJobRequest>(prior.ScopeJson, JsonOptions)
                ?? throw new InvalidOperationException("No se pudo recuperar el alcance almacenado de la ejecución.");
        }
        return await EnqueueAsync(request, idempotencyKey, cancellationToken);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!await _readiness.WaitUntilReadyAsync(stoppingToken)) return;
        var workers = Enumerable.Range(0, _parallelJobs).Select(_ => ConsumeAsync(stoppingToken)).ToArray();
        await Task.WhenAll(workers);
    }

    private async Task ConsumeAsync(CancellationToken stoppingToken)
    {
        try
        {
            if (_testHook is not null) await _testHook.ReachAsync(GitHubSyncJobTestPoint.WorkerReadyBeforeRead, Guid.Empty, stoppingToken);
            await foreach (var jobId in _channel.Reader.ReadAllAsync(stoppingToken))
            {
                _queueSlots.Release();
                await ProcessAsync(jobId, stoppingToken);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
    }

    private async Task ProcessAsync(Guid jobId, CancellationToken stoppingToken)
    {
        await using var database = await _databases.CreateDbContextAsync(stoppingToken);
        var job = await database.GitHubSyncJobs.SingleOrDefaultAsync(item => item.Id == jobId, stoppingToken);
        if (job is null || job.State != GitHubSyncJobState.Queued)
        {
            if (job is not null) ReleaseAdmission(job.InstallationId, job.Id);
            if (_cancellations.TryRemove(jobId, out var skippedCancellation)) skippedCancellation.Dispose();
            return;
        }

        var startedAt = _clock.GetUtcNow();
        var transitioned = await database.GitHubSyncJobs.Where(item => item.Id == jobId && item.State == GitHubSyncJobState.Queued)
            .ExecuteUpdateAsync(update => update.SetProperty(item => item.State, GitHubSyncJobState.Running)
                .SetProperty(item => item.StartedAtUtc, startedAt).SetProperty(item => item.LastProgressAtUtc, startedAt), stoppingToken);
        if (transitioned == 0) { ReleaseAdmission(job.InstallationId, job.Id); if (_cancellations.TryRemove(jobId, out var unstartedCancellation)) unstartedCancellation.Dispose(); return; }
        await database.Entry(job).ReloadAsync(stoppingToken);

        using var cancellation = _cancellations.GetOrAdd(jobId, static _ => new CancellationTokenSource());
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken, cancellation.Token);
        try
        {
            var request = JsonSerializer.Deserialize<GitHubSyncJobRequest>(job.ScopeJson, JsonOptions)
                ?? throw new InvalidOperationException("El alcance almacenado de la sincronización no es válido.");
            using var scope = _scopeFactory.CreateScope();
            var service = scope.ServiceProvider.GetRequiredService<IGitHubApplicationService>();
            var result = await ExecuteAsync(service, request, linked.Token);
            if (_testHook is not null) await _testHook.ReachAsync(GitHubSyncJobTestPoint.ResultsPersistedBeforeTerminalJobUpdate, jobId, CancellationToken.None);
            await using var progressDb = await _databases.CreateDbContextAsync(CancellationToken.None);
            var persistedJob = await progressDb.GitHubSyncJobs.SingleAsync(item => item.Id == jobId, CancellationToken.None);
            var run = result.RunId != Guid.Empty
                ? await progressDb.GitHubSyncRuns.AsNoTracking().SingleOrDefaultAsync(item => item.Id == result.RunId, CancellationToken.None)
                : await progressDb.GitHubSyncRuns.AsNoTracking().Where(item => item.InstallationId == job.InstallationId && item.StartedAtUtc >= startedAt)
                    .OrderByDescending(item => item.StartedAtUtc).FirstOrDefaultAsync(CancellationToken.None);
            persistedJob.RunId = run?.Id;
            persistedJob.State = MapState(run?.State.ToString() ?? result.State);
            persistedJob.CompletedAtUtc = _clock.GetUtcNow();
            persistedJob.RepositoriesDiscovered = run?.RepositoriesDiscovered ?? result.RepositoriesRequested;
            persistedJob.RepositoriesPending = run?.RepositoriesPending ?? 0;
            persistedJob.RepositoriesInProgress = run?.RepositoriesInProgress ?? 0;
            persistedJob.RepositoriesSucceeded = run?.RepositoriesSucceeded ?? result.RepositoriesSucceeded;
            persistedJob.RepositoriesFailed = run?.RepositoriesFailed ?? result.RepositoriesFailed;
            persistedJob.RepositoriesSkipped = run?.RepositoriesSkipped ?? 0;
            persistedJob.RepositoriesCancelled = run?.RepositoriesCancelled ?? 0;
            persistedJob.HttpRequestCount = run?.HttpRequestCount ?? 0;
            persistedJob.ItemsProcessed = run?.ItemsProcessed ?? result.ItemsProcessed;
            persistedJob.LastProgressAtUtc = persistedJob.CompletedAtUtc;
            persistedJob.RateLimitResetAtUtc = run?.RateLimitResetAtUtc;
            persistedJob.CurrentRepositoryId = null;
            persistedJob.CurrentOperation = null;
            persistedJob.RateLimitResetAtUtc = run is null ? null : await progressDb.GitHubInstallations.AsNoTracking()
                .Where(item => item.Id == run.InstallationId).Select(item => item.RateLimitResetAtUtc).SingleOrDefaultAsync(CancellationToken.None);
            persistedJob.SafeMessage = run?.SafeMessage ?? result.Message;
            persistedJob.FailureKind = null;
            await progressDb.SaveChangesAsync(CancellationToken.None);
        }
        catch (OperationCanceledException) when (linked.IsCancellationRequested)
        {
            if (_testHook is not null)
                await _testHook.ReachAsync(GitHubSyncJobTestPoint.WorkerCancellationObserved, jobId, CancellationToken.None);
            var interrupted = Volatile.Read(ref _isStopping) != 0;
            await CompleteFromRunAsync(jobId, interrupted ? GitHubSyncJobState.Interrupted : GitHubSyncJobState.Cancelled,
                interrupted ? "La aplicación se cerró durante la ejecución." : "La sincronización fue cancelada.",
                interrupted ? "Interrupted" : "Cancelled");
        }
        catch (Exception exception)
        {
            var failureKind = FailureKind(exception);
            var safeMessage = exception is KeyNotFoundException
                ? "La instalación o el alcance ya no está disponible."
                : exception is GitHubRateLimitActiveException rateLimitException
                    ? rateLimitException.Message
                    : exception is GitHubRemoteException remoteException
                        ? remoteException.PublicMessage
                        : exception is ArgumentException argumentException
                            ? argumentException.Message
                            : "La sincronización no pudo iniciarse; consulta el historial local.";
            await CompleteFromRunAsync(jobId, GitHubSyncJobState.Failed, safeMessage, failureKind);
            _logger.LogWarning("GitHub background job failed; job {JobId}, exception type {ExceptionType}. Sensitive details omitted.", jobId, exception.GetType().Name);
        }
        finally
        {
            _cancellations.TryRemove(jobId, out _);
            ReleaseAdmission(job.InstallationId, jobId);
        }
    }

    private async Task CompleteFromRunAsync(Guid jobId, GitHubSyncJobState state, string message, string failureKind)
    {
        await using var database = await _databases.CreateDbContextAsync(CancellationToken.None);
        var job = await database.GitHubSyncJobs.SingleOrDefaultAsync(item => item.Id == jobId, CancellationToken.None);
        if (job is null) return;
        var run = await database.GitHubSyncRuns.AsNoTracking().Where(item => item.InstallationId == job.InstallationId &&
                item.StartedAtUtc >= (job.StartedAtUtc ?? job.RequestedAtUtc))
            .OrderByDescending(item => item.StartedAtUtc).FirstOrDefaultAsync(CancellationToken.None);
        if (run is not null)
        {
            job.RunId = run.Id;
            job.RepositoriesDiscovered = run.RepositoriesDiscovered;
            job.RepositoriesPending = run.RepositoriesPending;
            job.RepositoriesInProgress = run.RepositoriesInProgress;
            job.RepositoriesSucceeded = run.RepositoriesSucceeded;
            job.RepositoriesFailed = run.RepositoriesFailed;
            job.RepositoriesSkipped = run.RepositoriesSkipped;
            job.RepositoriesCancelled = run.RepositoriesCancelled;
            job.HttpRequestCount = run.HttpRequestCount;
            job.ItemsProcessed = run.ItemsProcessed;
            job.CurrentRepositoryId = run.CurrentRepositoryId;
            job.CurrentOperation = run.CurrentOperation;
            job.RateLimitResetAtUtc = run.RateLimitResetAtUtc;
        }
        job.State = state;
        job.CompletedAtUtc = _clock.GetUtcNow();
        job.LastProgressAtUtc = job.CompletedAtUtc;
        job.SafeMessage = message;
        job.FailureKind = failureKind;
        await database.SaveChangesAsync(CancellationToken.None);
    }

    private void ReleaseAdmission(Guid installationId, Guid jobId)
    {
        if (_activeInstallations.TryGetValue(installationId, out var activeId) && activeId == jobId)
            _activeInstallations.TryRemove(installationId, out _);
    }

    private static GitHubSyncJobRequest Normalize(GitHubSyncJobRequest request)
    {
        var allowed = new[] { "Full", "Discovery", "Monitored", "Selected", "RetrySelected", "RetryStale", "Project", "RetrySingle" };
        if (!allowed.Contains(request.Mode, StringComparer.Ordinal)) throw new ArgumentException("Modo de sincronización no válido.");
        var ids = request.RepositoryIds?.Distinct().Order().ToArray();
        if (request.Mode is "Selected" or "RetrySelected" or "RetrySingle" && (ids is null || ids.Length is 0 or > 300 || ids.Any(id => id <= 0)))
            throw new ArgumentException("El alcance de repositorios no es válido.");
        if (request.Mode == "Project" && request.ProjectId is null) throw new ArgumentException("El proyecto es obligatorio para este alcance.");
        return request with { RepositoryIds = ids };
    }

    private static string NormalizeIdempotencyKey(string? key)
    {
        if (string.IsNullOrWhiteSpace(key)) return Guid.NewGuid().ToString("N");
        var normalized = key.Trim();
        if (normalized.Length > 128 || normalized.Any(character => !(char.IsAsciiLetterOrDigit(character) || character is '-' or '_' or '.' or ':')))
            throw new ArgumentException("La clave de idempotencia no es válida.");
        return normalized;
    }

    private static GitHubSyncJobState MapState(string state) => state switch
    {
        "Succeeded" => GitHubSyncJobState.Succeeded,
        "PartialSuccess" => GitHubSyncJobState.PartialSuccess,
        "Cancelled" => GitHubSyncJobState.Cancelled,
        "Interrupted" => GitHubSyncJobState.Interrupted,
        "Failed" => GitHubSyncJobState.Failed,
        _ => GitHubSyncJobState.Failed
    };

    private static GitHubSyncJobView ToView(GitHubSyncJob job) => new(job.Id, job.InstallationId, job.RunId, job.Mode,
        job.State.ToString(), job.RequestedAtUtc, job.StartedAtUtc, job.CompletedAtUtc, null, job.SafeMessage,
        job.RepositoriesDiscovered, job.RepositoriesPending, job.RepositoriesInProgress, job.RepositoriesSucceeded, job.RepositoriesFailed, job.RepositoriesSkipped,
        job.RepositoriesCancelled, job.HttpRequestCount, job.ItemsProcessed, job.LastProgressAtUtc, job.RateLimitResetAtUtc,
        job.CurrentRepositoryId, job.CurrentOperation, job.FailureKind);

    private static string FailureKind(Exception exception) => exception switch
    {
        GitHubRateLimitActiveException => "RateLimited",
        GitHubRemoteException remote => remote.State.ToString(),
        KeyNotFoundException => "NotFound",
        ArgumentException => "InvalidRequest",
        DbUpdateException => "Persistence",
        HttpRequestException => "Network",
        TimeoutException => "Timeout",
        _ => "Unexpected"
    };

    private static async Task<GitHubRecoveryResult> ExecuteAsync(IGitHubApplicationService service, GitHubSyncJobRequest request, CancellationToken ct) => request.Mode switch
    {
        "Full" => ToRecovery(await service.SynchronizeAsync(request.InstallationId, ct)),
        "Discovery" => ToRecovery(await service.DiscoverRepositoriesAsync(request.InstallationId, ct)),
        "Monitored" => await service.SynchronizeMonitoredAsync(request.InstallationId, ct),
        "Selected" => await service.SynchronizeSelectedAsync(request.InstallationId, request.RepositoryIds ?? [], ct),
        "RetrySelected" => await service.RetryRepositoriesAsync(request.InstallationId, request.RepositoryIds ?? [], ct),
        "RetrySingle" when request.RepositoryIds is { Count: > 0 } => await service.RetryRepositoryAsync(request.InstallationId, request.RepositoryIds[0], ct),
        "RetryStale" => await service.RetryStaleRepositoriesAsync(request.InstallationId, ct),
        "Project" when request.ProjectId is Guid projectId => await service.SynchronizeProjectAsync(request.InstallationId, projectId, ct),
        _ => throw new ArgumentException("Unsupported GitHub sync mode.")
    };

    private static GitHubRecoveryResult ToRecovery(GitHubSyncResult result) => new(result.InstallationId, Guid.Empty, "Succeeded", result.Repositories, result.Repositories, 0, result.Items, result.IsStale, result.CompletedAtUtc, result.Message);
    private static GitHubRecoveryResult ToRecovery(GitHubDiscoveryResult result) => new(result.InstallationId, result.RunId, result.State, result.RepositoriesAvailable + result.RepositoriesUnavailable, result.RepositoriesAvailable, 0, 0, false, result.CompletedAtUtc, result.Message);

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        if (Interlocked.Exchange(ref _stopStarted, 1) != 0) return;
        Volatile.Write(ref _isStopping, 1);
        if (_testHook is not null)
            await _testHook.ReachAsync(GitHubSyncJobTestPoint.QueueStoppingBeforeDrain, Guid.Empty, cancellationToken);
        _channel.Writer.TryComplete();
        foreach (var cancellation in _cancellations.Values) await cancellation.CancelAsync();
        if (_readiness.IsReady)
        {
            await using var database = await _databases.CreateDbContextAsync(CancellationToken.None);
            var now = _clock.GetUtcNow();
            await database.GitHubSyncJobs.Where(job => job.State == GitHubSyncJobState.Queued)
                .ExecuteUpdateAsync(update => update.SetProperty(job => job.State, GitHubSyncJobState.Interrupted)
                    .SetProperty(job => job.CompletedAtUtc, now).SetProperty(job => job.LastProgressAtUtc, now)
                    .SetProperty(job => job.SafeMessage, "La aplicación se cerró antes de completar esta sincronización."), CancellationToken.None);
        }
        else
        {
            _logger.LogInformation("GitHub sync queue skipped shutdown persistence because the host did not reach database readiness.");
        }
        await base.StopAsync(cancellationToken);
    }
}

public sealed class GitHubSyncQueueFullException(string message = "La cola local de sincronización está llena; inténtalo más tarde.") : Exception(message);
public sealed class GitHubSyncIdempotencyConflictException() : Exception("La clave de idempotencia ya se usó con un contenido diferente.");
