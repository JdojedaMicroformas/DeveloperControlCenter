namespace DeveloperControlCenter.Application.GitHub;

/// <summary>Test-only synchronization barriers. Production uses a no-op implementation.</summary>
public enum GitHubSyncJobTestPoint
{
    JobPersistedBeforeEnqueue,
    WorkerReadyBeforeRead,
    RepositoryFetchedBeforePersistence,
    ResultsPersistedBeforeTerminalJobUpdate,
    CancellationSignalledBeforePersistence,
    PersistenceCancellationObserved,
    WorkerCancellationObserved,
    QueueStoppingBeforeDrain,
    CancellationPersistenceRetry,
    CancellationFinalizationDeferred
}

public interface IGitHubSyncJobTestHook
{
    Task ReachAsync(GitHubSyncJobTestPoint point, Guid jobId, CancellationToken cancellationToken);
}
