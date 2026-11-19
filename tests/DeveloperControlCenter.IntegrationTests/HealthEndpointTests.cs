using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace DeveloperControlCenter.IntegrationTests;

public sealed class HealthEndpointTests : IClassFixture<HealthFactory>
{
    private readonly HttpClient _client;

    public HealthEndpointTests(HealthFactory factory) => _client = factory.CreateClient();

    [Fact]
    public async Task Health_returns_healthy_status()
    {
        var response = await _client.GetAsync("/health");

        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("Healthy", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OpenApi_document_is_available_in_development()
    {
        var response = await _client.GetAsync("/openapi/v1.json");

        response.EnsureSuccessStatusCode();
        Assert.Contains("/health", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }
}

public sealed class HealthFactory : WebApplicationFactory<Program>
{
    private readonly string _databaseRoot = TestingSqliteDatabase.CreateRoot("dcc-health");
    private string _databasePath => Path.Combine(_databaseRoot, "state.db");
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        TestingSqliteDatabase.ConfigureHost(builder, _databasePath);
        builder.ConfigureLogging(logging => logging.ClearProviders());
    }
    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (Directory.Exists(_databaseRoot)) Directory.Delete(_databaseRoot, recursive: true);
    }
}
