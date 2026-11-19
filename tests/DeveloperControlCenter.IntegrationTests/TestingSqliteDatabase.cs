using DeveloperControlCenter.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;

namespace DeveloperControlCenter.IntegrationTests;

internal static class TestingSqliteDatabase
{
    public static string CreateRoot(string prefix)
    {
        var root = Path.Combine(Path.GetTempPath(), $"{prefix}-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        return root;
    }

    public static string ConnectionString(string path)
    {
        var root = Path.GetDirectoryName(Path.GetFullPath(path))
            ?? throw new InvalidOperationException("A test database must have a parent directory.");
        Directory.CreateDirectory(root);
        return SqliteDatabasePathResolver.Resolve("Testing", "Testing", Directory.GetCurrentDirectory(),
            testingPath: Path.GetFullPath(path), testingRoot: root).ConnectionString;
    }

    public static void ConfigureHost(IWebHostBuilder builder, string path)
    {
        var absolutePath = Path.GetFullPath(path);
        var root = Path.GetDirectoryName(absolutePath)
            ?? throw new InvalidOperationException("A test database must have a parent directory.");
        Directory.CreateDirectory(root);
        builder.UseEnvironment("Testing");
        builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                ["Database:Profile"] = "Testing",
                ["Database:TestingPath"] = absolutePath,
                ["Database:TestingRoot"] = root
            }));
    }
}
