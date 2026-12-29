using System.Collections.Concurrent;
using DeveloperControlCenter.Application.Inventory;
using DeveloperControlCenter.Domain;
using DeveloperControlCenter.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace DeveloperControlCenter.Infrastructure.Inventory;

public sealed class RepositoryScanCoordinator(IServiceScopeFactory scopeFactory, IRepositoryDiscovery discovery)
{
    private readonly ConcurrentDictionary<Guid, JobState> _jobs = new();
    private readonly SemaphoreSlim _scanGate = new(1, 1);

    public ScanJob Start(Guid rootId)
    {
        var id = Guid.NewGuid();
        var state = new JobState(id, rootId, CancellationTokenSource.CreateLinkedTokenSource(CancellationToken.None));
        _jobs[id] = state;
        _ = RunAsync(state);
        return state.Snapshot;
    }

    public async Task<ScanJob> ScanRootAsync(Guid rootId, CancellationToken cancellationToken)
    {
        var id = Guid.NewGuid();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var state = new JobState(id, rootId, linked);
        _jobs[id] = state;
        try
        {
            await RunAsync(state);
            return state.Snapshot;
        }
        finally
        {
            _jobs.TryRemove(id, out _);
        }
    }

    public ScanJob? Get(Guid id) => _jobs.TryGetValue(id, out var state) ? state.Snapshot : null;

    public bool Cancel(Guid id)
    {
        if (!_jobs.TryGetValue(id, out var state) || state.Snapshot.Status is "completed" or "partial" or "failed" or "cancelled")
        {
            return false;
        }

        state.Cancellation.Cancel();
        return true;
    }

    public bool IsActiveForRoot(Guid rootId) => _jobs.Values.Any(state => state.RootId == rootId && state.Snapshot.Status is "queued" or "running");

    private async Task RunAsync(JobState state)
    {
        state.SetStatus("running");
        var acquiredGate = false;
        try
        {
            await _scanGate.WaitAsync(state.Cancellation.Token);
            acquiredGate = true;
            await using var scope = scopeFactory.CreateAsyncScope();
            var database = scope.ServiceProvider.GetRequiredService<ControlCenterDbContext>();
            var root = await database.ScanRoots.SingleOrDefaultAsync(item => item.Id == state.RootId, state.Cancellation.Token);
            if (root is null)
            {
                state.Finish("failed", [new ScanIssue(state.RootId.ToString(), "La raíz de escaneo ya no existe.")]);
                return;
            }

            var result = await discovery.ScanAsync(root, state.Cancellation.Token);
            if (!result.RootAccessible)
            {
                root.IsAccessible = false;
                root.LastError = string.Join(Environment.NewLine, result.Issues.Select(issue => issue.Message));
                await database.SaveChangesAsync(CancellationToken.None);
                state.Finish("failed", result.Issues);
                return;
            }

            var now = DateTimeOffset.UtcNow;
            root.IsAccessible = true;
            root.LastScannedAtUtc = now;
            root.LastError = result.Issues.Count == 0 ? null : string.Join(Environment.NewLine, result.Issues.Select(issue => $"{issue.Path}: {issue.Message}"));

            var knownRepositories = await database.Repositories.Include(repository => repository.Technologies).Include(repository => repository.Remotes).ToListAsync(state.Cancellation.Token);
            var byPath = knownRepositories.ToDictionary(repository => repository.Path, StringComparer.OrdinalIgnoreCase);
            var seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var snapshot in result.Repositories)
            {
                state.Cancellation.Token.ThrowIfCancellationRequested();
                var canonicalPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(snapshot.Path));
                seenPaths.Add(canonicalPath);
                if (!byPath.TryGetValue(canonicalPath, out var repository))
                {
                    repository = new Repository { Path = canonicalPath };
                    database.Repositories.Add(repository);
                    byPath[canonicalPath] = repository;
                }

                repository.RemoteUrl = snapshot.RemoteUrl;
                var desiredRemotes = snapshot.Remotes ?? (snapshot.RemoteUrl is null ? [] : [new RepositoryRemoteSnapshot("origin", snapshot.RemoteUrl, true, true)]);
                var remoteKeys = desiredRemotes.DistinctBy(item => (item.Name, item.Url, item.IsFetch, item.IsPush)).ToArray();
                foreach (var obsolete in repository.Remotes.Where(existing => !remoteKeys.Any(item => item.Name == existing.Name && item.Url == existing.Url && item.IsFetch == existing.IsFetch && item.IsPush == existing.IsPush)).ToArray())
                {
                    repository.Remotes.Remove(obsolete);
                    database.RepositoryRemotes.Remove(obsolete);
                }
                foreach (var remote in remoteKeys.Where(item => !repository.Remotes.Any(existing => existing.Name == item.Name && existing.Url == item.Url && existing.IsFetch == item.IsFetch && existing.IsPush == item.IsPush)))
                {
                    repository.Remotes.Add(new RepositoryRemote { Repository = repository, Name = remote.Name, Url = remote.Url, IsFetch = remote.IsFetch, IsPush = remote.IsPush });
                }
                repository.CurrentBranch = snapshot.CurrentBranch;
                repository.LastCommitSha = snapshot.LastCommitSha;
                repository.LastCommitMessage = snapshot.LastCommitMessage;
                repository.LastCommitAtUtc = snapshot.LastCommitAtUtc;
                repository.Status = snapshot.Status;
                repository.Kind = snapshot.Kind;
                repository.LastScannedAtUtc = now;
                repository.IsAccessible = true;
                repository.Technologies.Clear();
                foreach (var technology in snapshot.Technologies.Distinct(StringComparer.OrdinalIgnoreCase))
                {
                    repository.Technologies.Add(new RepositoryTechnology { Repository = repository, Name = technology });
                }
                state.SetFound(seenPaths.Count);
            }

            // Only a complete walk can establish that unseen entries have moved or disappeared.
            if (result.Issues.Count == 0)
            {
                foreach (var repository in knownRepositories.Where(repository => IsWithin(root.Path, repository.Path) && !seenPaths.Contains(repository.Path)))
                {
                    repository.IsAccessible = false;
                    repository.Status = RepositoryStatus.Missing;
                }
            }
            else
            {
                foreach (var repository in knownRepositories.Where(repository => result.Issues.Any(issue => IsWithin(issue.Path, repository.Path))))
                {
                    repository.IsAccessible = false;
                    repository.Status = RepositoryStatus.Unavailable;
                }
            }

            await database.SaveChangesAsync(state.Cancellation.Token);
            state.Finish(result.Issues.Count == 0 ? "completed" : "partial", result.Issues);
        }
        catch (OperationCanceledException) when (state.Cancellation.IsCancellationRequested)
        {
            state.Finish("cancelled", []);
        }
        catch (Exception exception)
        {
            state.Finish("failed", [new ScanIssue(state.RootId.ToString(), exception.Message)]);
        }
        finally
        {
            if (acquiredGate) _scanGate.Release();
        }
    }

    private static bool IsWithin(string root, string candidate)
    {
        var normalizedRoot = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        var normalizedCandidate = Path.TrimEndingDirectorySeparator(Path.GetFullPath(candidate));
        var prefix = normalizedRoot.EndsWith(Path.DirectorySeparatorChar) ? normalizedRoot : normalizedRoot + Path.DirectorySeparatorChar;
        return string.Equals(normalizedRoot, normalizedCandidate, StringComparison.OrdinalIgnoreCase) || normalizedCandidate.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    private sealed class JobState(Guid id, Guid rootId, CancellationTokenSource cancellation)
    {
        private readonly object _gate = new();
        private ScanJob _snapshot = new(id, rootId, "queued", 0, [], DateTimeOffset.UtcNow, null);
        public CancellationTokenSource Cancellation { get; } = cancellation;
        public Guid RootId { get; } = rootId;
        public ScanJob Snapshot { get { lock (_gate) return _snapshot; } }
        public void SetStatus(string status) { lock (_gate) _snapshot = _snapshot with { Status = status }; }
        public void SetFound(int count) { lock (_gate) _snapshot = _snapshot with { RepositoriesFound = count }; }
        public void Finish(string status, IReadOnlyList<ScanIssue> issues) { lock (_gate) _snapshot = _snapshot with { Status = status, Issues = issues, CompletedAtUtc = DateTimeOffset.UtcNow }; }
    }
}
