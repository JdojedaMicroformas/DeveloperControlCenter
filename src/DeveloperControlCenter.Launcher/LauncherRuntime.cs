using System.Diagnostics;
using DeveloperControlCenter.Api;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Hosting;

namespace DeveloperControlCenter.Launcher;

internal sealed class LauncherRuntime
{
    private WebApplication? _host;
    private InstancePipeServer? _pipeServer;

    public async Task StartAsync(string pipeName, CancellationToken cancellationToken)
    {
        _host = ApiHost.Build([], new ApiHostOptions(
            LauncherMode: true,
            LoopbackPort: LauncherIdentity.Port,
            ContentRootPath: AppContext.BaseDirectory,
            EnvironmentName: Environments.Production));

        await _host.StartAsync(cancellationToken);
        using var client = new HttpClient(new SocketsHttpHandler { UseProxy = false })
        {
            Timeout = TimeSpan.FromSeconds(3)
        };
        using var response = await client.GetAsync(LauncherIdentity.LocalUrl + "health", cancellationToken);
        if (!response.IsSuccessStatusCode)
            throw new InvalidOperationException("The local application did not become ready.");
        _pipeServer = new InstancePipeServer(pipeName, OpenBrowser);
        _pipeServer.Start();
    }

    public async Task StopAsync()
    {
        if (_pipeServer is not null)
        {
            await _pipeServer.StopAsync();
            _pipeServer = null;
        }

        if (_host is not null)
        {
            try
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
                await _host.StopAsync(timeout.Token);
            }
            catch (OperationCanceledException) { }
            finally
            {
                await _host.DisposeAsync();
                _host = null;
            }
        }
    }

    public static void OpenBrowser()
    {
        try
        {
            Process.Start(new ProcessStartInfo(LauncherIdentity.LocalUrl) { UseShellExecute = true });
        }
        catch
        {
            MessageBox.Show("Developer Control Center is running locally, but Windows could not open the browser.",
                "Developer Control Center", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }
}
