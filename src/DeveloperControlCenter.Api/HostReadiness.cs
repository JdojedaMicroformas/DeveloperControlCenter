namespace DeveloperControlCenter.Api;

/// <summary>Prevents HTTP and local background work until the host has acquired its database lock and completed startup migrations.</summary>
public sealed class HostReadiness
{
    private readonly TaskCompletionSource<bool> _completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _databaseLockHeld;

    public bool IsReady => _completion.Task.IsCompletedSuccessfully && _completion.Task.Result;
    public bool DatabaseLockHeld => Volatile.Read(ref _databaseLockHeld) == 1;

    public void MarkDatabaseLockAcquired() => Interlocked.Exchange(ref _databaseLockHeld, 1);
    public void MarkDatabaseLockReleased() => Interlocked.Exchange(ref _databaseLockHeld, 0);
    public void MarkReady() => _completion.TrySetResult(true);
    public void MarkFailed() => _completion.TrySetResult(false);
    public Task<bool> WaitUntilReadyAsync(CancellationToken cancellationToken) => _completion.Task.WaitAsync(cancellationToken);
}
