using System.Net;
using System.Text.Json.Serialization;
using DeveloperControlCenter.Api;
using DeveloperControlCenter.Application.Alerts;
using DeveloperControlCenter.Application.Deployments;
using DeveloperControlCenter.Application.GitHub;
using DeveloperControlCenter.Application.Inventory;
using DeveloperControlCenter.Application.Jira;
using DeveloperControlCenter.Application.SqlScripts;
using DeveloperControlCenter.Infrastructure.Alerts;
using DeveloperControlCenter.Infrastructure.Deployments;
using DeveloperControlCenter.Infrastructure.GitHub;
using DeveloperControlCenter.Infrastructure.Inventory;
using DeveloperControlCenter.Infrastructure.Jira;
using DeveloperControlCenter.Infrastructure.Persistence;
using DeveloperControlCenter.Infrastructure.SqlScripts;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace DeveloperControlCenter.Api;

public sealed record ApiHostOptions(
    bool LauncherMode = false,
    int LoopbackPort = 5191,
    string? ContentRootPath = null,
    string? EnvironmentName = null,
    IReadOnlyDictionary<string, string?>? ConfigurationOverrides = null,
    Action<IServiceCollection>? ConfigureTestingServices = null);

/// <summary>Builds the single API host composition used by dotnet run, the Windows launcher, and TestHost.</summary>
public static class ApiHost
{
    public static WebApplication Build(string[] args, ApiHostOptions? runtimeOptions = null)
    {
        var runtime = runtimeOptions ?? new ApiHostOptions();
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            Args = args,
            ApplicationName = typeof(ApiHost).Assembly.GetName().Name,
            ContentRootPath = runtime.ContentRootPath,
            EnvironmentName = runtime.EnvironmentName ?? (runtime.LauncherMode ? Environments.Production : null)
        });
        if (runtime.ConfigurationOverrides is not null)
        {
            if (!string.Equals(builder.Environment.EnvironmentName, Environments.Development, StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(builder.Environment.EnvironmentName, "Testing", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Runtime configuration overrides are supported only in Development or Testing.");
            builder.Configuration.AddInMemoryCollection(runtime.ConfigurationOverrides);
        }

        if (runtime.LauncherMode)
        {
            builder.WebHost.ConfigureKestrel(server => server.Listen(IPAddress.Loopback, runtime.LoopbackPort));
        }

        builder.Logging.ClearProviders();
        builder.Logging.AddConsole();
        builder.Services.AddSingleton(runtime);
        builder.Services.AddSingleton<HostReadiness>();
        builder.Services.AddSingleton<UiLanguagePreference>();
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
            if (services.GetRequiredService<IHostEnvironment>().IsEnvironment("Testing"))
                options.AddInterceptors(services.GetServices<IInterceptor>());
        });
        builder.Services.AddHostedService<DatabaseMigrationHostedService>();
        builder.Services.AddSingleton<IRepositoryDiscovery, RepositoryDiscoveryService>();
        builder.Services.AddSingleton<RepositoryScanCoordinator>();
        builder.Services.AddHostedService<InventoryAutoScanScheduler>();
        builder.Services.AddSingleton<IRepositoryFolderOpener, LocalRepositoryFolderOpener>();
        builder.Services.AddSingleton(TimeProvider.System);
        builder.Services.AddSingleton<IGitHubHttpClientFactory, DefaultGitHubHttpClientFactory>();
        builder.Services.AddSingleton<IJiraCredentialStore, WindowsCredentialStore>();
        builder.Services.AddSingleton<IJiraRemoteClientFactory, AtlassianJiraRemoteClientFactory>();
        builder.Services.AddScoped<IJiraDataStore, EfJiraDataStore>();
        builder.Services.AddScoped<IJiraApplicationService, JiraApplicationService>();
        builder.Services.AddHostedService<JiraSyncScheduler>();
        builder.Services.AddSingleton<IGitHubPrivateKeyStore, WindowsGitHubPrivateKeyStore>();
        builder.Services.AddSingleton<IGitHubRemoteClientFactory>(services => new GitHubRemoteClientFactory(
            services.GetRequiredService<TimeProvider>(), services.GetRequiredService<IGitHubHttpClientFactory>(),
            Math.Clamp(services.GetRequiredService<IConfiguration>().GetValue("GitHubSync:MaxConcurrentHttpRequests", 8), 1, 20)));
        if (builder.Environment.IsEnvironment("Testing"))
            builder.Services.AddSingleton<IGitHubSyncJobTestHook, NoopGitHubSyncJobTestHook>();
        builder.Services.AddScoped<IGitHubApplicationService>(services => new GitHubApplicationService(
            services.GetRequiredService<ControlCenterDbContext>(), services.GetRequiredService<IGitHubPrivateKeyStore>(),
            services.GetRequiredService<IGitHubRemoteClientFactory>(), services.GetRequiredService<TimeProvider>(),
            Math.Clamp(services.GetRequiredService<IConfiguration>().GetValue("GitHubSync:MaxConcurrentRepositories", 3), 1, 5),
            services.GetService<IGitHubSyncJobTestHook>()));
        builder.Services.AddSingleton<GitHubSyncJobQueue>();
        builder.Services.AddHostedService(services => services.GetRequiredService<GitHubSyncJobQueue>());
        builder.Services.AddScoped<IDeploymentService, EfDeploymentService>();
        builder.Services.AddSingleton<ISqlScriptSourceReader, LocalSqlScriptSourceReader>();
        builder.Services.AddScoped<ISqlScriptApplicationService, EfSqlScriptApplicationService>();
        builder.Services.AddSingleton<EfAlertSnapshotProvider>();
        builder.Services.AddSingleton<AlertEvaluationCoordinator>();
        builder.Services.AddSingleton<IAlertApplicationService, EfAlertApplicationService>();
        builder.Services.AddHostedService<AlertEvaluationScheduler>();

        if (runtime.ConfigureTestingServices is not null)
        {
            if (!builder.Environment.IsEnvironment("Testing"))
                throw new InvalidOperationException("Test service overrides are supported only in the Testing environment.");
            runtime.ConfigureTestingServices(builder.Services);
        }

        var app = builder.Build();
        app.UseMiddleware<LocalRequestGuardMiddleware>();
        app.Use(async (context, next) =>
        {
            var ready = context.RequestServices.GetRequiredService<HostReadiness>();
            if (!await ready.WaitUntilReadyAsync(context.RequestAborted))
            {
                context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
                context.Response.ContentType = "text/plain; charset=utf-8";
                await context.Response.WriteAsync("Developer Control Center is not ready.", context.RequestAborted);
                return;
            }
            await next();
        });

        var hasFrontend = ConfigureStaticFrontend(app);
        if (app.Environment.IsDevelopment() || app.Environment.IsEnvironment("Testing"))
            app.MapOpenApi();

        app.MapGet("/health", () => Results.Ok(new { status = "Healthy" }))
            .WithName("Health")
            .WithTags("Health");
        app.MapGet("/api/preferences/language", (UiLanguagePreference preference, HttpResponse response) =>
        {
            SetNoStore(response);
            return Results.Ok(new UiLanguageInput(preference.Language));
        }).WithName("GetUiLanguage").WithTags("Preferences");
        app.MapPut("/api/preferences/language", (UiLanguageInput input, UiLanguagePreference preference) =>
            !UiLanguagePreference.IsSupported(input.Language)
                ? Results.BadRequest()
                : preference.TrySave(input.Language!)
                    ? Results.NoContent()
                    : Results.StatusCode(StatusCodes.Status503ServiceUnavailable))
            .WithName("SetUiLanguage").WithTags("Preferences");
        app.MapInventoryEndpoints();
        app.MapWorkSessionEndpoints();
        app.MapJiraEndpoints();
        app.MapGitHubEndpoints();
        app.MapDeploymentEndpoints();
        app.MapSqlScriptEndpoints();
        app.MapAlertEndpoints();

        if (hasFrontend)
        {
            app.MapFallback("{*path:nonfile}", async (HttpContext context, IWebHostEnvironment environment) =>
            {
                var path = context.Request.Path;
                if (IsReservedApiPath(path) || (context.Request.Method != HttpMethods.Get && context.Request.Method != HttpMethods.Head))
                {
                    context.Response.StatusCode = context.Request.Method == HttpMethods.Get || context.Request.Method == HttpMethods.Head
                        ? StatusCodes.Status404NotFound
                        : StatusCodes.Status405MethodNotAllowed;
                    return;
                }

                var indexPath = Path.Combine(environment.WebRootPath ?? Path.Combine(environment.ContentRootPath, "wwwroot"), "index.html");
                if (!File.Exists(indexPath))
                {
                    context.Response.StatusCode = StatusCodes.Status404NotFound;
                    return;
                }
                SetNoStore(context.Response);
                context.Response.ContentType = "text/html; charset=utf-8";
                await context.Response.SendFileAsync(indexPath, context.RequestAborted);
            }).ExcludeFromDescription();
        }

        return app;
    }

    public static async Task RunAsync(string[] args)
    {
        await using var app = Build(args);
        await app.RunAsync();
    }

    private static bool ConfigureStaticFrontend(WebApplication app)
    {
        var webRoot = app.Environment.WebRootPath ?? Path.Combine(app.Environment.ContentRootPath, "wwwroot");
        if (!File.Exists(Path.Combine(webRoot, "index.html"))) return false;

        app.UseStaticFiles(new StaticFileOptions
        {
            OnPrepareResponse = context =>
            {
                var fileName = Path.GetFileName(context.File.Name);
                if (fileName.Contains("index.html", StringComparison.OrdinalIgnoreCase))
                    SetNoStore(context.Context.Response);
                else if (System.Text.RegularExpressions.Regex.IsMatch(fileName, @"-[A-Za-z0-9_-]{8,}\.", System.Text.RegularExpressions.RegexOptions.CultureInvariant))
                    context.Context.Response.Headers.CacheControl = "public,max-age=31536000,immutable";
                else
                    context.Context.Response.Headers.CacheControl = "no-cache";
            }
        });
        return true;
    }

    private static bool IsReservedApiPath(PathString path) =>
        path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase) ||
        path.StartsWithSegments("/health", StringComparison.OrdinalIgnoreCase) ||
        path.StartsWithSegments("/openapi", StringComparison.OrdinalIgnoreCase);

    private static void SetNoStore(HttpResponse response)
    {
        response.Headers.CacheControl = "no-cache,no-store,must-revalidate";
        response.Headers.Pragma = "no-cache";
        response.Headers.Expires = "0";
    }
}

internal sealed record UiLanguageInput(string? Language);
