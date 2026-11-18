using System.Net;
using System.Net.Http.Json;
using DeveloperControlCenter.Domain;
using DeveloperControlCenter.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace DeveloperControlCenter.IntegrationTests;

public sealed class WorkMemoryApiTests
{
    [Fact]
    public async Task Session_checkpoint_search_export_restart_and_revision_history_are_persistent()
    {
        var folder = Path.Combine(Path.GetTempPath(), $"dcc-work-{Guid.NewGuid():N}"); Directory.CreateDirectory(folder);
        var dbPath = Path.Combine(folder, "memory.db");
        Guid projectId; Guid repoOne; Guid repoTwo; Guid sessionId; Guid checkpointId;
        using (var factory = new WorkFactory(dbPath))
        using (var client = factory.CreateClient())
        {
            await using (var scope = factory.Services.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<ControlCenterDbContext>();
                var project = new Project { Name = "Payments" }; var one = new Repository { Path = Path.Combine(folder, "api") , Project = project }; var two = new Repository { Path = Path.Combine(folder, "web"), Project = project };
                db.AddRange(project, one, two); await db.SaveChangesAsync(); projectId = project.Id; repoOne = one.Id; repoTwo = two.Id;
            }
            var create = await client.PostAsJsonAsync("/api/work-sessions", new { projectId, title = "Build payments flow", repositoryIds = new[] { repoOne, repoTwo }, idempotencyKey = "session-create-1" });
            Assert.Equal(HttpStatusCode.Created, create.StatusCode); sessionId = (await create.Content.ReadFromJsonAsync<IdResponse>())!.Id;
            var repeatedSession = await client.PostAsJsonAsync("/api/work-sessions", new { projectId, title = "Build payments flow", repositoryIds = new[] { repoTwo, repoOne }, idempotencyKey = "session-create-1" }); Assert.Equal(HttpStatusCode.OK, repeatedSession.StatusCode);
            var changedSession = await client.PostAsJsonAsync("/api/work-sessions", new { projectId, title = "Build payments flow", repositoryIds = new[] { repoOne }, idempotencyKey = "session-create-1" }); Assert.Equal(HttpStatusCode.Conflict, changedSession.StatusCode);
            var first = new { idempotencyKey = "cp-1", content = Content("Start", "Progress one", "## Next\n- Continue", [new { kind = "Note", label = "Build", repositoryId = (Guid?)null, relativePath = (string?)null, value = (string?)"passed" }]) };
            var saved = await client.PostAsJsonAsync($"/api/work-sessions/{sessionId}/checkpoints", first); Assert.Equal(HttpStatusCode.Created, saved.StatusCode); checkpointId = (await saved.Content.ReadFromJsonAsync<IdResponse>())!.Id;
            var repeated = await client.PostAsJsonAsync($"/api/work-sessions/{sessionId}/checkpoints", first); Assert.Equal(HttpStatusCode.OK, repeated.StatusCode);
            var correction = await client.PostAsJsonAsync($"/api/work-sessions/{sessionId}/checkpoints/{checkpointId}/revisions", new { idempotencyKey = "correction-1", content = Content("Corrected", "Progress two", "## Ready\nDone") });
            Assert.Equal(HttpStatusCode.Created, correction.StatusCode);
            var latest = await client.GetFromJsonAsync<LatestResponse>($"/api/work-sessions/{sessionId}/checkpoints/latest"); Assert.Equal(2, latest!.Revision!.Revision); Assert.Equal("Corrected", latest.Revision.Title);
            var context = await client.GetStringAsync($"/api/work-sessions/{sessionId}/context.md"); Assert.Contains("Progress two", context); Assert.Contains("api", context);
            var searchResponse = await client.GetAsync("/api/work-sessions?search=Corrected"); var searchText = await searchResponse.Content.ReadAsStringAsync(); Assert.True(searchResponse.IsSuccessStatusCode, searchText); var search = System.Text.Json.JsonSerializer.Deserialize<SessionListItem[]>(searchText, new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true }); Assert.Single(search!);
            Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync($"/api/work-sessions/{sessionId}/close", null)).StatusCode);
            var revisions = await client.GetFromJsonAsync<SessionDetail>($"/api/work-sessions/{sessionId}"); Assert.Equal(2, revisions!.Checkpoints.Single().Revisions.Count);
            using var detailJson = System.Text.Json.JsonDocument.Parse(await client.GetStringAsync($"/api/work-sessions/{sessionId}"));
            Assert.False(string.IsNullOrWhiteSpace(detailJson.RootElement.GetProperty("checkpoints")[0].GetProperty("revisions")[0].GetProperty("evidence")[0].GetProperty("id").GetString()));
            await using var verificationScope = factory.Services.CreateAsyncScope();
            var database = verificationScope.ServiceProvider.GetRequiredService<ControlCenterDbContext>();
            var original = await database.CheckpointRevisions.OrderBy(x => x.Revision).FirstAsync(); original.Summary = "tampered";
            await Assert.ThrowsAsync<DbUpdateException>(() => database.SaveChangesAsync());
        }
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        using (var factory = new WorkFactory(dbPath)) using (var client = factory.CreateClient())
        {
            var recovered = await client.GetFromJsonAsync<SessionDetail>($"/api/work-sessions/{sessionId}");
            Assert.Equal("Closed", recovered!.Status); Assert.Equal(2, recovered.Checkpoints.Single().Revisions.Count); Assert.Equal(2, recovered.Repositories.Count);
        }
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); Directory.Delete(folder, true);
    }

    [Fact]
    public async Task Session_without_checkpoint_is_listed_and_latest_checkpoint_returns_not_found()
    {
        var folder = Path.Combine(Path.GetTempPath(), $"dcc-work-empty-{Guid.NewGuid():N}"); Directory.CreateDirectory(folder);
        using var factory = new WorkFactory(Path.Combine(folder, "memory.db")); using var client = factory.CreateClient();
        Guid projectId; await using (var scope = factory.Services.CreateAsyncScope()) { var db = scope.ServiceProvider.GetRequiredService<ControlCenterDbContext>(); var project = new Project { Name = "Empty" }; db.Projects.Add(project); await db.SaveChangesAsync(); projectId = project.Id; }
        var create = await client.PostAsJsonAsync("/api/work-sessions", new { projectId, title = "New session", repositoryIds = Array.Empty<Guid>(), idempotencyKey = "empty-session" });
        var id = (await create.Content.ReadFromJsonAsync<IdResponse>())!.Id;
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/work-sessions/{id}/checkpoints/latest")).StatusCode);
        Assert.Single(await client.GetFromJsonAsync<SessionListItem[]>("/api/work-sessions?status=Open") ?? []);
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); Directory.Delete(folder, true);
    }

    [Fact]
    public async Task Rejects_unassociated_or_traversing_file_paths_and_secret_payloads()
    {
        var folder = Path.Combine(Path.GetTempPath(), $"dcc-work-invalid-{Guid.NewGuid():N}"); Directory.CreateDirectory(folder);
        using var factory = new WorkFactory(Path.Combine(folder, "memory.db")); using var client = factory.CreateClient();
        Guid projectId; Guid repoId; Guid sessionId;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<ControlCenterDbContext>(); var project = new Project { Name = "Docs" }; var repo = new Repository { Path = Path.Combine(folder, "repo"), Project = project }; db.AddRange(project, repo); await db.SaveChangesAsync(); projectId = project.Id; repoId = repo.Id;
        }
        var response = await client.PostAsJsonAsync("/api/work-sessions", new { projectId, title = "Test", repositoryIds = new[] { repoId }, idempotencyKey = "s1" }); sessionId = (await response.Content.ReadFromJsonAsync<IdResponse>())!.Id;
        var invalidPath = await client.PostAsJsonAsync($"/api/work-sessions/{sessionId}/checkpoints", new { idempotencyKey = "badpath", content = Content("bad", "summary", "text", [new { kind = "FileReference", label = "escape", repositoryId = repoId, relativePath = "../../private.txt", value = (string?)null }]) });
        Assert.Equal(HttpStatusCode.Forbidden, invalidPath.StatusCode);
        var secret = await client.PostAsJsonAsync($"/api/work-sessions/{sessionId}/checkpoints", new { idempotencyKey = "secret", content = Content("bad", "summary", "password=sample-secret-123") });
        Assert.Equal(HttpStatusCode.BadRequest, secret.StatusCode);
        var foreign = await client.PostAsJsonAsync("/api/work-sessions", new { projectId, title = "Denied", repositoryIds = new[] { Guid.NewGuid() }, idempotencyKey = "s2" }); Assert.Equal(HttpStatusCode.Forbidden, foreign.StatusCode);
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools(); Directory.Delete(folder, true);
    }

    private static object Content(string title, string summary, string markdown, object[]? evidence = null) => new { formatVersion = 1, title, summary, contentMarkdown = markdown, decisions = new[] { new { title = "Keep local", description = "No external sync", rationale = (string?)null } }, pendingItems = new[] { new { title = "Review", description = "Check edge case", status = "Blocked", priority = "High" } }, evidence = evidence ?? [] };
    private sealed record IdResponse(Guid Id);
    private sealed record LatestResponse(Guid Id, int Sequence, LatestRevision? Revision);
    private sealed record LatestRevision(int Revision, int FormatVersion, string Title, string Summary, string ContentMarkdown);
    private sealed record SessionListItem(Guid Id, string Title);
    private sealed record SessionDetail(string Status, IReadOnlyList<SessionRepositoryResponse> Repositories, IReadOnlyList<CheckpointResponse> Checkpoints);
    private sealed record SessionRepositoryResponse(Guid RepositoryId, string? Path);
    private sealed record CheckpointResponse(Guid Id, int Sequence, IReadOnlyList<RevisionResponse> Revisions);
    private sealed record RevisionResponse(int Revision, string Title);
    private sealed class WorkFactory(string path) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development"); builder.ConfigureLogging(logging => logging.ClearProviders()); builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?> { ["ConnectionStrings:ControlCenter"] = $"Data Source={path}" }));
        }
    }
}
