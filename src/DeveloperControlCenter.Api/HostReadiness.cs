namespace DeveloperControlCenter.Api;

/// <summary>Prevents HTTP and local background work until the host has acquired its database lock and completed startup migrations.</summary>
public sealed class HostReadiness
{
    private readonly TaskCompletionSource<bool> _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public void MarkReady() => _completion.TrySetResult(true);
    public void MarkFailed() => _completion.TrySetResult(false);
    public Task<bool> WaitUntilReadyAsync(CancellationToken cancellationToken) => _completion.Task.WaitAsync(cancellationToken);
}
