using System.Diagnostics;

namespace DeveloperControlCenter.Launcher.Tests;

public sealed class InstanceCoordinationTests
{
    [Fact]
    public void A_second_owner_cannot_acquire_the_launcher_mutex_and_lock_is_released_after_exit()
    {
        var name = $"Local\\DccTest-{Guid.NewGuid():N}";
        using var ownerReady = new ManualResetEventSlim();
        using var releaseOwner = new ManualResetEventSlim();
        Exception? ownerError = null;
        var owner = new Thread(() =>
        {
            try
            {
                if (!InstanceMutexLease.TryAcquire(name, out var lease)) throw new InvalidOperationException("Initial lease was unavailable.");
                using (lease)
                {
                    ownerReady.Set();
                    releaseOwner.Wait();
                }
            }
            catch (Exception exception) { ownerError = exception; ownerReady.Set(); }
        }) { IsBackground = true };
        owner.Start();
        Assert.True(ownerReady.Wait(TimeSpan.FromSeconds(5)));
        try
        {
            Assert.Null(ownerError);
            Assert.False(InstanceMutexLease.TryAcquire(name, out _));
        }
        finally
        {
            releaseOwner.Set();
            Assert.True(owner.Join(TimeSpan.FromSeconds(5)));
        }
        Assert.Null(ownerError);
        Assert.True(InstanceMutexLease.TryAcquire(name, out var leaseAfterRelease));
        leaseAfterRelease!.Dispose();
    }

    [Fact]
    public async Task Existing_launcher_pipe_opens_only_the_fixed_dcc_url()
    {
        var pipeName = $"DccPipeTest-{Guid.NewGuid():N}";
        var openCount = 0;
        var server = new InstancePipeServer(pipeName, () => Interlocked.Increment(ref openCount));
        server.Start();
        try
        {
            var executablePath = Environment.ProcessPath
                ?? Process.GetCurrentProcess().MainModule?.FileName
                ?? throw new InvalidOperationException("Unable to identify the test host process.");
            var result = await ExistingInstanceClient.TryOpenAsync(pipeName, executablePath);
            Assert.Equal(ExistingInstanceResult.VerifiedAndOpened, result);
            Assert.Equal(1, Volatile.Read(ref openCount));
        }
        finally { await server.StopAsync(); }
    }
}
