using DeveloperControlCenter.Api;
using DeveloperControlCenter.Infrastructure.Persistence;
using DeveloperControlCenter.Infrastructure.Inventory;
using Microsoft.EntityFrameworkCore;
using DeveloperControlCenter.Application.Jira;
using DeveloperControlCenter.Infrastructure.Jira;
using DeveloperControlCenter.Application.GitHub;
using DeveloperControlCenter.Infrastructure.GitHub;
using DeveloperControlCenter.Application.Deployments;
using DeveloperControlCenter.Infrastructure.Deployments;
using DeveloperControlCenter.Application.SqlScripts;
using DeveloperControlCenter.Infrastructure.SqlScripts;
using DeveloperControlCenter.Application.Alerts;
using DeveloperControlCenter.Infrastructure.Alerts;
using System.Text.Json.Serialization;

var builder = WebApplication.CreateBuilder(args);
// DCC runs as a local process; keep diagnostics in its console instead of requiring Windows Event Log write access.
builder.Logging.ClearProviders();
builder.Logging.AddConsole();
builder.Services.ConfigureHttpJsonOptions(options => options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddOpenApi();
builder.Services.AddSingleton(services =>
{
    var configuration = services.GetRequiredService<IConfiguration>();
    var environment = services.GetRequiredService<IHostEnvironment>();
    return SqliteDatabasePathResolver.Resolve(
        configuration["Database:Profile"], environment.EnvironmentName, environment.ContentRootPath,
        configuration["Database:PersonalPath"], configuration["Database:DevelopmentPath"],
        configuration["Database:TestingPath"], configuration["Database:TestingRoot"]);
});
builder.Services.AddSingleton<ISqliteStartupFaultInjector>(services =>
{
    var environment = services.GetRequiredService<IHostEnvironment>();
    if (!environment.IsEnvironment("Testing")) return new NoopSqliteStartupFaultInjector();
    return new TestingSqliteStartupFaultInjector(
        services.GetRequiredService<IConfiguration>(),
        environment,
        services.GetRequiredService<SqliteDatabaseLocation>());
});
builder.Services.AddDbContextFactory<ControlCenterDbContext>((services, options) =>
{
    var databaseLocation = services.GetRequiredService<SqliteDatabaseLocation>();
    options.UseSqlite(databaseLocation.ConnectionString);
});
builder.Services.AddHostedService<DatabaseMigrationHostedService>();
builder.Services.AddSingleton<DeveloperControlCenter.Application.Inventory.IRepositoryDiscovery, RepositoryDiscoveryService>();
builder.Services.AddSingleton<RepositoryScanCoordinator>();
builder.Services.AddSingleton<DeveloperControlCenter.Application.Inventory.IRepositoryFolderOpener, LocalRepositoryFolderOpener>();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<IGitHubHttpClientFactory, DefaultGitHubHttpClientFactory>();
builder.Services.AddSingleton<IJiraCredentialStore, WindowsCredentialStore>();
builder.Services.AddSingleton<IJiraRemoteClientFactory, AtlassianJiraRemoteClientFactory>();
builder.Services.AddScoped<IJiraDataStore, EfJiraDataStore>();
builder.Services.AddScoped<IJiraApplicationService, JiraApplicationService>();
builder.Services.AddHostedService<JiraSyncScheduler>();
builder.Services.AddSingleton<IGitHubPrivateKeyStore, WindowsGitHubPrivateKeyStore>();
builder.Services.AddSingleton<IGitHubRemoteClientFactory, GitHubRemoteClientFactory>();
builder.Services.AddScoped<IGitHubApplicationService, GitHubApplicationService>();
builder.Services.AddScoped<IDeploymentService, EfDeploymentService>();
builder.Services.AddSingleton<ISqlScriptSourceReader, LocalSqlScriptSourceReader>();
builder.Services.AddScoped<ISqlScriptApplicationService, EfSqlScriptApplicationService>();
builder.Services.AddSingleton<EfAlertSnapshotProvider>();
builder.Services.AddSingleton<AlertEvaluationCoordinator>();
builder.Services.AddSingleton<IAlertApplicationService, EfAlertApplicationService>();
builder.Services.AddHostedService<AlertEvaluationScheduler>();

var app = builder.Build();

if (app.Environment.IsDevelopment() || app.Environment.IsEnvironment("Testing"))
{
    app.MapOpenApi();
}

app.MapGet("/health", () => Results.Ok(new { status = "Healthy" }))
    .WithName("Health")
    .WithTags("Health");

app.MapInventoryEndpoints();
app.MapWorkSessionEndpoints();
app.MapJiraEndpoints();
app.MapGitHubEndpoints();
app.MapDeploymentEndpoints();
app.MapSqlScriptEndpoints();
app.MapAlertEndpoints();

app.Run();

public partial class Program;
