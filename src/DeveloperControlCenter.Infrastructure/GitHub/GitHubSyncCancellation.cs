using DeveloperControlCenter.Domain;

namespace DeveloperControlCenter.Infrastructure.GitHub;

// Carries diagnostics out of the execution scope so the queue can finish both durable rows
// after EF has disposed the cache context. Discovery has no intermediate operation flush.
public sealed class GitHubSyncCancellation(
    Guid runId,
    int requestCount,
    IReadOnlyList<GitHubSyncOperationResult> operations,
    OperationCanceledException cause)
    : OperationCanceledException("La sincronización fue cancelada.", cause, cause.CancellationToken)
{
    public Guid RunId { get; } = runId;
    public int RequestCount { get; } = requestCount;
    public IReadOnlyList<GitHubSyncOperationResult> Operations { get; } = operations;
}
