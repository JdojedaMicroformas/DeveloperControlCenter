using System.Collections.Concurrent;
using System.Threading.Channels;
using DeveloperControlCenter.Application.GitHub;

namespace DeveloperControlCenter.Api;

public sealed record GitHubSyncJobRequest(Guid InstallationId, string Mode, IReadOnlyList<long>? RepositoryIds = null, Guid? ProjectId = null);
public sealed record GitHubSyncJobView(Guid JobId, Guid InstallationId, Guid? RunId, string Mode, string State, DateTimeOffset RequestedAtUtc, DateTimeOffset? StartedAtUtc, DateTimeOffset? CompletedAtUtc, GitHubRecoveryResult? Result, string? Message);

/// <summary>Bounded in-process queue. Durable execution history remains in GitHubSyncRuns.</summary>
public sealed class GitHubSyncJobQueue : BackgroundService
{
    private readonly Channel<QueuedJob> _channel;
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly TimeProvider _clock;
    private readonly ILogger<GitHubSyncJobQueue> _logger;
    private readonly ConcurrentDictionary<Guid, JobEntry> _jobs = new();
    private readonly ConcurrentDictionary<Guid, Guid> _activeInstallations = new();
    private readonly int _parallelJobs;

    public GitHubSyncJobQueue(IServiceScopeFactory scopeFactory, IConfiguration configuration, TimeProvider clock, ILogger<GitHubSyncJobQueue> logger)
    {
        _scopeFactory = scopeFactory; _clock = clock; _logger = logger;
        var capacity = Math.Clamp(configuration.GetValue("GitHubSync:QueueCapacity", 8), 1, 64);
        _parallelJobs = Math.Clamp(configuration.GetValue("GitHubSync:ParallelJobs", 2), 1, 5);
        _channel = Channel.CreateBounded<QueuedJob>(new BoundedChannelOptions(capacity) { FullMode = BoundedChannelFullMode.Wait, SingleReader = false, SingleWriter = false, AllowSynchronousContinuations = false });
    }

    public GitHubSyncJobView Enqueue(GitHubSyncJobRequest request)
    {
        PruneCompletedEntries();
        if (_activeInstallations.ContainsKey(request.InstallationId)) throw new GitHubSyncConflictException();
        var id = Guid.NewGuid();
        var entry = new JobEntry(request, _clock.GetUtcNow());
        if (!_activeInstallations.TryAdd(request.InstallationId, id)) throw new GitHubSyncConflictException();
        _jobs[id] = entry;
        if (!_channel.Writer.TryWrite(new QueuedJob(id, entry)))
        {
            _jobs.TryRemove(id, out _); _activeInstallations.TryRemove(request.InstallationId, out _);
            throw new GitHubSyncQueueFullException();
        }
        return entry.View(id, request.InstallationId);
    }

    public bool TryGet(Guid id, out GitHubSyncJobView? view)
    {
        if (_jobs.TryGetValue(id, out var entry)) { view = entry.View(id, entry.Request.InstallationId); return true; }
        view = null; return false;
    }

    public GitHubSyncJobView? GetActive(Guid installationId) => _activeInstallations.TryGetValue(installationId, out var id) && TryGet(id, out var view) ? view : null;

    public bool Cancel(Guid id)
    {
        if (!_jobs.TryGetValue(id, out var entry) || entry.View(id, entry.Request.InstallationId).State is "Succeeded" or "PartialSuccess" or "Failed" or "Cancelled" or "Interrupted") return false;
        entry.Cancellation.Cancel();
        return true;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var workers = Enumerable.Range(0, _parallelJobs).Select(_ => ConsumeAsync(stoppingToken)).ToArray();
        await Task.WhenAll(workers);
    }

    private async Task ConsumeAsync(CancellationToken stoppingToken)
    {
        try
        {
            await foreach (var queued in _channel.Reader.ReadAllAsync(stoppingToken))
            {
                var entry = queued.Entry;
                if (entry.Cancellation.IsCancellationRequested) { entry.Complete("Cancelled", null, "La ejecución fue cancelada antes de iniciar."); _activeInstallations.TryRemove(entry.Request.InstallationId, out _); continue; }
                entry.StartedAtUtc = _clock.GetUtcNow(); entry.State = "Running";
                using var linked = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken, entry.Cancellation.Token);
                try
                {
                    using var scope = _scopeFactory.CreateScope();
                    var service = scope.ServiceProvider.GetRequiredService<IGitHubApplicationService>();
                    var result = await ExecuteAsync(service, entry.Request, linked.Token);
                    if (result.RunId == Guid.Empty)
                    {
                        var latestRun = (await service.GetSyncRunsAsync(entry.Request.InstallationId, 1, 1, CancellationToken.None)).FirstOrDefault();
                        if (latestRun is not null)
                            result = new GitHubRecoveryResult(latestRun.InstallationId, latestRun.Id, latestRun.State,
                                latestRun.RepositoriesDiscovered, latestRun.RepositoriesSucceeded, latestRun.RepositoriesFailed,
                                latestRun.ItemsProcessed, latestRun.RepositoriesFailed > 0, latestRun.CompletedAtUtc ?? _clock.GetUtcNow(), latestRun.SafeMessage);
                    }
                    entry.Complete(result.State, result, result.Message);
                }
                catch (OperationCanceledException) when (linked.IsCancellationRequested)
                {
                    entry.Complete(stoppingToken.IsCancellationRequested ? "Interrupted" : "Cancelled", null,
                        stoppingToken.IsCancellationRequested ? "La aplicación se cerró durante la ejecución." : "La sincronización fue cancelada.");
                }
                catch (Exception ex)
                {
                    entry.Complete("Failed", null, ex is KeyNotFoundException ? "La instalación o el alcance ya no está disponible." : "La sincronización no pudo iniciarse; consulta el historial local.");
                    _logger.LogWarning("GitHub background job failed; job {JobId}, exception type {ExceptionType}. Sensitive details omitted.", queued.Id, ex.GetType().Name);
                }
                finally { _activeInstallations.TryRemove(entry.Request.InstallationId, out _); }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { }
    }

    private static async Task<GitHubRecoveryResult> ExecuteAsync(IGitHubApplicationService service, GitHubSyncJobRequest request, CancellationToken ct) => request.Mode switch
    {
        "Full" => ToRecovery(await service.SynchronizeAsync(request.InstallationId, ct)),
        "Discovery" => ToRecovery(await service.DiscoverRepositoriesAsync(request.InstallationId, ct)),
        "Monitored" => await service.SynchronizeMonitoredAsync(request.InstallationId, ct),
        "Selected" => await service.SynchronizeSelectedAsync(request.InstallationId, request.RepositoryIds ?? [], ct),
        "RetrySelected" => await service.RetryRepositoriesAsync(request.InstallationId, request.RepositoryIds ?? [], ct),
        "RetryStale" => await service.RetryStaleRepositoriesAsync(request.InstallationId, ct),
        "Project" when request.ProjectId is Guid projectId => await service.SynchronizeProjectAsync(request.InstallationId, projectId, ct),
        _ => throw new ArgumentException("Unsupported GitHub sync mode.")
    };

    private static GitHubRecoveryResult ToRecovery(GitHubSyncResult result) => new(result.InstallationId, Guid.Empty, "Succeeded", result.Repositories, result.Repositories, 0, result.Items, result.IsStale, result.CompletedAtUtc, result.Message);
    private static GitHubRecoveryResult ToRecovery(GitHubDiscoveryResult result) => new(result.InstallationId, result.RunId, result.State, result.RepositoriesAvailable + result.RepositoriesUnavailable, result.RepositoriesAvailable, 0, 0, false, result.CompletedAtUtc, result.Message);

    private void PruneCompletedEntries()
    {
        var completed = _jobs.Where(pair => pair.Value.State is not ("Queued" or "Running"))
            .OrderByDescending(pair => pair.Value.CompletedAtUtc ?? pair.Value.RequestedAtUtc).ToArray();
        foreach (var old in completed.Skip(100)) _jobs.TryRemove(old.Key, out _);
    }

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        _channel.Writer.TryComplete();
        foreach (var job in _jobs.Values.Where(job => job.State == "Running")) job.Cancellation.Cancel();
        await base.StopAsync(cancellationToken);
        foreach (var job in _jobs.Values.Where(job => job.State is "Queued" or "Running")) job.Complete("Interrupted", null, "La aplicación se cerró antes de completar esta sincronización.");
    }

    private sealed record QueuedJob(Guid Id, JobEntry Entry);
    private sealed class JobEntry(GitHubSyncJobRequest request, DateTimeOffset requestedAtUtc)
    {
        public GitHubSyncJobRequest Request { get; } = request;
        public DateTimeOffset RequestedAtUtc { get; } = requestedAtUtc;
        public DateTimeOffset? StartedAtUtc { get; set; }
        public DateTimeOffset? CompletedAtUtc { get; private set; }
        public string State { get; set; } = "Queued";
        public GitHubRecoveryResult? Result { get; private set; }
        public string? Message { get; private set; }
        public CancellationTokenSource Cancellation { get; } = new();
        public void Complete(string state, GitHubRecoveryResult? result, string? message) { State = state; Result = result; Message = message; CompletedAtUtc = DateTimeOffset.UtcNow; }
        public GitHubSyncJobView View(Guid id, Guid installationId) => new(id, installationId, Result?.RunId is { } runId && runId != Guid.Empty ? runId : null, Request.Mode, State, RequestedAtUtc, StartedAtUtc, CompletedAtUtc, Result, Message);
    }
}

public sealed class GitHubSyncQueueFullException() : Exception("La cola local de sincronización está llena; inténtalo más tarde.");
