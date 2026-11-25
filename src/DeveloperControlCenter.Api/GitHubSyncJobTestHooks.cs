using DeveloperControlCenter.Application.GitHub;

namespace DeveloperControlCenter.Api;

internal sealed class NoopGitHubSyncJobTestHook : IGitHubSyncJobTestHook
{
    public Task ReachAsync(GitHubSyncJobTestPoint point, Guid jobId, CancellationToken cancellationToken) => Task.CompletedTask;
}
