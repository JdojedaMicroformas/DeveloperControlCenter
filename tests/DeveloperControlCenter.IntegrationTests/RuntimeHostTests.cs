using System.Net;
using System.Net.Sockets;
using DeveloperControlCenter.Api;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;

namespace DeveloperControlCenter.IntegrationTests;

public sealed class RuntimeHostTests : IClassFixture<RuntimeHostFactory>
{
    private readonly HttpClient _client;

    public RuntimeHostTests(RuntimeHostFactory factory) => _client = factory.CreateClient();

    [Fact]
    public async Task Frontend_and_api_are_served_from_the_same_origin_with_safe_fallbacks()
    {
        var root = await _client.GetAsync("/");
        var spa = await _client.GetAsync("/projects/example");
        var api = await _client.GetAsync("/api/unknown-route");
        var health = await _client.GetAsync("/health");

        Assert.Equal(HttpStatusCode.OK, root.StatusCode);
        Assert.True(root.Headers.CacheControl?.NoStore);
        Assert.True(root.Headers.CacheControl?.NoCache);
        Assert.Contains("DCC runtime fixture", await root.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, spa.StatusCode);
        Assert.True(spa.Headers.CacheControl?.NoStore);
        Assert.True(spa.Headers.CacheControl?.NoCache);
        Assert.Equal(HttpStatusCode.NotFound, api.StatusCode);
        Assert.NotEqual("text/html", api.Content.Headers.ContentType?.MediaType);
        Assert.Equal(HttpStatusCode.OK, health.StatusCode);

        var asset = await _client.GetAsync("/assets/runtime-abcdef12.js");
        Assert.Equal(HttpStatusCode.OK, asset.StatusCode);
        Assert.True(asset.Headers.CacheControl?.Public);
        Assert.Equal(TimeSpan.FromDays(365), asset.Headers.CacheControl?.MaxAge);
        Assert.Contains("immutable", asset.Headers.CacheControl?.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Request_guard_rejects_untrusted_host_and_origin_but_accepts_same_origin()
    {
        using var trusted = new HttpRequestMessage(HttpMethod.Get, "/health");
        trusted.Headers.Add("Origin", "http://localhost");
        Assert.Equal(HttpStatusCode.OK, (await _client.SendAsync(trusted)).StatusCode);

        using var untrustedOrigin = new HttpRequestMessage(HttpMethod.Get, "/health");
        untrustedOrigin.Headers.Add("Origin", "https://evil.example");
        Assert.Equal(HttpStatusCode.Forbidden, (await _client.SendAsync(untrustedOrigin)).StatusCode);

        using var untrustedHost = new HttpRequestMessage(HttpMethod.Get, "/health");
        untrustedHost.Headers.Host = "evil.example";
        Assert.Equal(HttpStatusCode.BadRequest, (await _client.SendAsync(untrustedHost)).StatusCode);
    }

}

public sealed class RuntimeHostFactory : WebApplicationFactory<Program>
{
    private readonly string _root = TestingSqliteDatabase.CreateRoot("dcc-runtime-host");
    private string DatabasePath => Path.Combine(_root, "state.db");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        Directory.CreateDirectory(Path.Combine(_root, "wwwroot", "assets"));
        File.WriteAllText(Path.Combine(_root, "wwwroot", "index.html"), "<!doctype html><html><body>DCC runtime fixture</body></html>");
        File.WriteAllText(Path.Combine(_root, "wwwroot", "assets", "runtime-abcdef12.js"), "window.runtimeFixture = true;");
        builder.UseContentRoot(_root);
        builder.UseWebRoot("wwwroot");
        TestingSqliteDatabase.ConfigureHost(builder, DatabasePath);
        builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
            new Dictionary<string, string?> { ["Database:Profile"] = "Testing" }));
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }
}

public sealed class LauncherBindingTests
{
    [Fact]
    public async Task Launcher_host_binds_only_to_loopback_and_releases_lock_for_restart()
    {
        var root = TestingSqliteDatabase.CreateRoot("dcc-launcher-host");
        var db = Path.Combine(root, "personal.db");
        var port = GetFreePort();
        try
        {
            await StartAndStopAsync(root, db, port);
            Assert.True(File.Exists(db));

            await StartAndStopAsync(root, db, port);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public async Task Occupied_port_fails_before_database_migration()
    {
        var root = TestingSqliteDatabase.CreateRoot("dcc-occupied-port");
        var database = Path.Combine(root, "state.db");
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var args = new[] { "--Database:Profile=Testing", $"--Database:TestingPath={database}", $"--Database:TestingRoot={root}" };
        try
        {
            await using (var failedApp = ApiHost.Build(args, new ApiHostOptions(
                LauncherMode: true, LoopbackPort: port, ContentRootPath: root, EnvironmentName: "Testing")))
                await Assert.ThrowsAnyAsync<Exception>(() => failedApp.StartAsync());
            Assert.False(File.Exists(database));
            Assert.Empty(Directory.EnumerateFiles(root, "*.backup-*.db"));

            listener.Stop();
            await StartAndStopAsync(root, database, port);
            Assert.True(File.Exists(database));
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            listener.Stop();
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    private static async Task StartAndStopAsync(string root, string db, int port)
    {
        var args = new[]
        {
            "--Database:Profile=Testing",
            $"--Database:TestingPath={db}",
            $"--Database:TestingRoot={root}"
        };
        await using var app = ApiHost.Build(args, new ApiHostOptions(
            LauncherMode: true,
            LoopbackPort: port,
            ContentRootPath: root,
            EnvironmentName: "Testing"));
        await app.StartAsync();
        try
        {
            var server = app.Services.GetRequiredService<IServer>();
            var addresses = server.Features.Get<IServerAddressesFeature>()!.Addresses;
            Assert.NotEmpty(addresses);
            Assert.All(addresses, address => Assert.StartsWith($"http://127.0.0.1:{port}", address, StringComparison.OrdinalIgnoreCase));

            using var handler = new SocketsHttpHandler { UseProxy = false };
            using var client = new HttpClient(handler) { BaseAddress = new Uri($"http://127.0.0.1:{port}") };
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health")).StatusCode);
            using var wrongHost = new HttpRequestMessage(HttpMethod.Get, "/health");
            wrongHost.Headers.Host = $"localhost:{port}";
            Assert.Equal(HttpStatusCode.BadRequest, (await client.SendAsync(wrongHost)).StatusCode);
            using var wrongOrigin = new HttpRequestMessage(HttpMethod.Get, "/health");
            wrongOrigin.Headers.Add("Origin", "http://localhost:5191");
            Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(wrongOrigin)).StatusCode);
        }
        finally
        {
            await app.StopAsync();
        }
    }

    private static int GetFreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }
}

public sealed class ProductionOpenApiTests
{
    private readonly ProductionRuntimeFactory _factory = new();

    [Fact]
    public async Task Openapi_is_not_mapped_in_production()
    {
        using var client = _factory.CreateClient();
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/openapi/v1.json")).StatusCode);
    }
}

public sealed class ProductionLauncherHostTests
{
    [Fact]
    public async Task Production_launcher_host_serves_health_on_loopback()
    {
        var root = TestingSqliteDatabase.CreateRoot("dcc-production-launcher-host");
        var database = Path.Combine(root, "isolated-personal.db");
        try
        {
            var args = new[] { "--Database:Profile=Personal", $"--Database:PersonalPath={database}" };
            await using var app = ApiHost.Build(args, new ApiHostOptions(
                LauncherMode: true,
                LoopbackPort: 5191,
                ContentRootPath: root,
                EnvironmentName: "Production"));
            await app.StartAsync();
            try
            {
                using var handler = new SocketsHttpHandler { UseProxy = false };
                using var client = new HttpClient(handler) { BaseAddress = new Uri("http://127.0.0.1:5191") };
                Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/health")).StatusCode);
                Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/openapi/v1.json")).StatusCode);
            }
            finally { await app.StopAsync(); }
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }
}

public sealed class ProductionRuntimeFactory : WebApplicationFactory<Program>
{
    private readonly string _root = TestingSqliteDatabase.CreateRoot("dcc-production-host");
    private string DatabasePath => Path.Combine(_root, "isolated-personal.db");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Production");
        builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                ["Database:Profile"] = "Personal",
                ["Database:PersonalPath"] = DatabasePath
            }));
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }
}
