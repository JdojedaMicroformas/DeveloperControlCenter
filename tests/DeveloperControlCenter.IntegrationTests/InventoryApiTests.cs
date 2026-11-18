using System.Net.Http.Json;
using DeveloperControlCenter.Api;
using DeveloperControlCenter.Application.Inventory;
using DeveloperControlCenter.Domain;
using DeveloperControlCenter.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace DeveloperControlCenter.IntegrationTests;

public sealed class InventoryApiTests
{
    [Fact]
    public async Task Open_folder_rejects_repository_outside_configured_roots()
    {
        var testPath = Path.Combine(Path.GetTempPath(), $"dcc-open-test-{Guid.NewGuid():N}");
        var authorizedRoot = Path.Combine(testPath, "authorized");
        var unauthorizedPath = Path.Combine(testPath, "outside", "repository");
        Directory.CreateDirectory(authorizedRoot);
        Directory.CreateDirectory(unauthorizedPath);
        var opener = new RecordingFolderOpener();
        using var factory = new InventoryApiFactory(Path.Combine(testPath, "inventory.db"), opener);
        using var client = factory.CreateClient();
        Guid repositoryId;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<ControlCenterDbContext>();
            database.ScanRoots.Add(new ScanRoot { Path = authorizedRoot, Name = "authorized", IsAccessible = true });
            var repository = new Repository { Path = unauthorizedPath, IsAccessible = true };
            database.Repositories.Add(repository);
            await database.SaveChangesAsync();
            repositoryId = repository.Id;
        }

        var response = await client.PostAsync($"/api/repositories/{repositoryId}/open", null);

        Assert.Equal(System.Net.HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Empty(opener.OpenedPaths);
        client.Dispose();
        factory.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(testPath, recursive: true);
    }

    [Fact]
    public async Task Project_and_scan_root_endpoints_persist_inventory_configuration()
    {
        var testPath = Path.Combine(Path.GetTempPath(), $"dcc-api-test-{Guid.NewGuid():N}");
        Directory.CreateDirectory(testPath);
        using var factory = new InventoryApiFactory(Path.Combine(testPath, "inventory.db"), new RecordingFolderOpener());
        using var client = factory.CreateClient();

        var projectResponse = await client.PostAsJsonAsync("/api/projects", new { name = "Billing", description = "Local app" });
        Assert.Equal(System.Net.HttpStatusCode.Created, projectResponse.StatusCode);
        var project = await projectResponse.Content.ReadFromJsonAsync<ProjectResponse>();
        Assert.NotNull(project);

        var rootResponse = await client.PostAsJsonAsync("/api/scan-roots", new { path = testPath, maxDepth = 4, followLinks = false });
        Assert.Equal(System.Net.HttpStatusCode.Created, rootResponse.StatusCode);
        var roots = await client.GetFromJsonAsync<ScanRootResponse[]>("/api/scan-roots");
        var projects = await client.GetFromJsonAsync<ProjectResponse[]>("/api/projects");
        Assert.Single(roots!);
        Assert.Equal("Billing", Assert.Single(projects!).Name);
        client.Dispose();
        factory.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(testPath, recursive: true);
    }

    [Fact]
    public async Task Open_folder_accepts_catalogued_repository_inside_an_accessible_root()
    {
        var testPath = Path.Combine(Path.GetTempPath(), $"dcc-open-authorized-{Guid.NewGuid():N}");
        var repositoryPath = Path.Combine(testPath, "repository");
        Directory.CreateDirectory(repositoryPath);
        var opener = new RecordingFolderOpener();
        using var factory = new InventoryApiFactory(Path.Combine(testPath, "inventory.db"), opener);
        using var client = factory.CreateClient();
        Guid repositoryId;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<ControlCenterDbContext>();
            database.ScanRoots.Add(new ScanRoot { Path = testPath, Name = "authorized", IsAccessible = true });
            var repository = new Repository { Path = repositoryPath, IsAccessible = true };
            database.Repositories.Add(repository);
            await database.SaveChangesAsync();
            repositoryId = repository.Id;
        }

        var response = await client.PostAsync($"/api/repositories/{repositoryId}/open", null);

        Assert.Equal(System.Net.HttpStatusCode.NoContent, response.StatusCode);
        Assert.Equal(repositoryPath, Assert.Single(opener.OpenedPaths));
        client.Dispose();
        factory.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        Directory.Delete(testPath, recursive: true);
    }

    private sealed class InventoryApiFactory(string databasePath, RecordingFolderOpener opener) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");
            builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:ControlCenter"] = $"Data Source={databasePath}"
            }));
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IRepositoryFolderOpener>();
                services.AddSingleton<IRepositoryFolderOpener>(opener);
            });
        }
    }

    private sealed class RecordingFolderOpener : IRepositoryFolderOpener
    {
        public List<string> OpenedPaths { get; } = [];
        public Task OpenAsync(string path, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            OpenedPaths.Add(path);
            return Task.CompletedTask;
        }
    }
}
