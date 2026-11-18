using DeveloperControlCenter.Api;
using DeveloperControlCenter.Infrastructure.Persistence;
using DeveloperControlCenter.Infrastructure.Inventory;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddOpenApi();
builder.Services.AddDbContextFactory<ControlCenterDbContext>(options =>
    options.UseSqlite(builder.Configuration.GetConnectionString("ControlCenter")));
builder.Services.AddSingleton<DeveloperControlCenter.Application.Inventory.IRepositoryDiscovery, RepositoryDiscoveryService>();
builder.Services.AddSingleton<RepositoryScanCoordinator>();
builder.Services.AddSingleton<DeveloperControlCenter.Application.Inventory.IRepositoryFolderOpener, LocalRepositoryFolderOpener>();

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

app.Run();

public partial class Program;
