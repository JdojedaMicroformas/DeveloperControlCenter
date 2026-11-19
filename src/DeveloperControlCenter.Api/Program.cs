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
using System.Text.Json.Serialization;

var builder = WebApplication.CreateBuilder(args);
// DCC runs as a local process; keep diagnostics in its console instead of requiring Windows Event Log write access.
builder.Logging.ClearProviders();
builder.Logging.AddConsole();
builder.Services.ConfigureHttpJsonOptions(options => options.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
builder.Services.AddOpenApi();
builder.Services.AddDbContextFactory<ControlCenterDbContext>(options =>
    options.UseSqlite(builder.Configuration.GetConnectionString("ControlCenter")));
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

var app = builder.Build();
await using (var scope = app.Services.CreateAsyncScope())
{
    var database = scope.ServiceProvider.GetRequiredService<ControlCenterDbContext>();
    await database.Database.MigrateAsync();
}

if (app.Environment.IsDevelopment())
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

app.Run();

public partial class Program;
