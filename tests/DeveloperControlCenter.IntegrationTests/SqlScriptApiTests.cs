using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using DeveloperControlCenter.Domain;
using DeveloperControlCenter.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace DeveloperControlCenter.IntegrationTests;

public sealed class SqlScriptApiTests
{
    [Fact]
    public async Task HashesExactBytesAndPreservesRevisionsWhenSourceChangesOrDisappears()
    {
        await using var fixture = await SqlScriptFixture.CreateAsync();
        using var client = fixture.Factory.CreateClient();
        var cases = new Dictionary<string, byte[]>
        {
            ["lf.sql"] = Encoding.UTF8.GetBytes("SELECT 1;\n"),
            ["crlf.sql"] = Encoding.UTF8.GetBytes("SELECT 1;\r\n"),
            ["utf8-bom.sql"] = [0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes("SELECT 1;\n")],
            ["utf16.sql"] = [0xFF, 0xFE, .. Encoding.Unicode.GetBytes("SELECT 1;\r\n")]
        };

        foreach (var (fileName, bytes) in cases)
        {
            await File.WriteAllBytesAsync(Path.Combine(fixture.RepositoryPath, fileName), bytes);
            var registration = await Register(client, fixture, fileName, fileName);
            Assert.Equal(Convert.ToHexString(SHA256.HashData(bytes)), registration.CurrentSha256);
            var revisionsResponse = await client.GetAsync($"/api/sql-scripts/{registration.Id}/revisions");
            var revisionsBody = await revisionsResponse.Content.ReadAsStringAsync();
            Assert.True(revisionsResponse.IsSuccessStatusCode, revisionsBody);
            var revisions = System.Text.Json.JsonSerializer.Deserialize<RevisionView[]>(revisionsBody, new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
            Assert.Single(revisions!);
            Assert.Equal(bytes.LongLength, revisions![0].ByteLength);
        }

        await File.WriteAllTextAsync(Path.Combine(fixture.RepositoryPath, "mutable.sql"), "SELECT 1;\n", new UTF8Encoding(false));
        var script = await Register(client, fixture, "mutable.sql", "mutable.sql");
        var originalHash = script.CurrentSha256;
        await File.WriteAllTextAsync(Path.Combine(fixture.RepositoryPath, "mutable.sql"), "SELECT 2;\r\n", new UTF8Encoding(false));
        var changedResponse = await client.PostAsync($"/api/sql-scripts/{script.Id}/scan", null);
        Assert.Equal(HttpStatusCode.OK, changedResponse.StatusCode);
        var changed = (await changedResponse.Content.ReadFromJsonAsync<ScanView>())!;
        Assert.True(changed.RevisionAdded);
        Assert.NotEqual(originalHash, changed.Sha256);
        var revisionsAfterChange = await client.GetFromJsonAsync<RevisionView[]>($"/api/sql-scripts/{script.Id}/revisions");
        Assert.Equal(2, revisionsAfterChange!.Length);
        Assert.Contains(revisionsAfterChange, x => x.Sha256 == originalHash);

        File.Delete(Path.Combine(fixture.RepositoryPath, "mutable.sql"));
        var missingResponse = await client.PostAsync($"/api/sql-scripts/{script.Id}/scan", null);
        Assert.Equal(HttpStatusCode.OK, missingResponse.StatusCode);
        var missing = (await missingResponse.Content.ReadFromJsonAsync<ScanView>())!;
        Assert.Equal("Missing", missing.Script.SourceState);
        Assert.Equal(2, (await client.GetFromJsonAsync<RevisionView[]>($"/api/sql-scripts/{script.Id}/revisions"))!.Length);
    }

    [Fact]
    public async Task DependenciesStatesEvidenceAndReleaseHistoryPersistWithoutExecutingSql()
    {
        await using var fixture = await SqlScriptFixture.CreateAsync();
        using var client = fixture.Factory.CreateClient();
        await File.WriteAllTextAsync(Path.Combine(fixture.RepositoryPath, "01-base.sql"), "CREATE TABLE Example(Id INT);", new UTF8Encoding(false));
        await File.WriteAllTextAsync(Path.Combine(fixture.RepositoryPath, "02-index.sql"), "CREATE INDEX IX_Example ON Example(Id);", new UTF8Encoding(false));
        await File.WriteAllTextAsync(Path.Combine(fixture.RepositoryPath, "03-view.sql"), "CREATE VIEW ExampleView AS SELECT Id FROM Example;", new UTF8Encoding(false));
        await File.WriteAllTextAsync(Path.Combine(fixture.RepositoryPath, "04-seed.sql"), "INSERT INTO Example VALUES (1);", new UTF8Encoding(false));
        var first = await Register(client, fixture, "base", "01-base.sql");
        var second = await Register(client, fixture, "index", "02-index.sql");
        var third = await Register(client, fixture, "view", "03-view.sql");
        var fourth = await Register(client, fixture, "seed", "04-seed.sql");

        var environmentResponse = await client.PostAsJsonAsync("/api/deployments/environments", new { projectId = fixture.ProjectId, name = "QA", code = "QA", sortOrder = 2 });
        environmentResponse.EnsureSuccessStatusCode();
        var environment = (await environmentResponse.Content.ReadFromJsonAsync<EnvironmentView>())!;
        var releaseResponse = await client.PostAsJsonAsync("/api/deployments/releases", new { projectId = fixture.ProjectId, name = "sql-1.0", description = "test release", idempotencyKey = "sql-release-create" });
        Assert.Equal(HttpStatusCode.Created, releaseResponse.StatusCode);
        var release = (await releaseResponse.Content.ReadFromJsonAsync<ReleaseView>())!;

        var firstInclusionResponse = await Include(client, release.Id, first.Id, first.CurrentRevisionId!.Value, 1, "include-base");
        var firstInclusion = (await firstInclusionResponse.Content.ReadFromJsonAsync<ReleaseScriptView>())!;
        var secondInclusionResponse = await Include(client, release.Id, second.Id, second.CurrentRevisionId!.Value, 2, "include-index");
        var secondInclusion = (await secondInclusionResponse.Content.ReadFromJsonAsync<ReleaseScriptView>())!;
        var thirdInclusionResponse = await Include(client, release.Id, third.Id, third.CurrentRevisionId!.Value, 3, "include-view");
        var thirdInclusion = (await thirdInclusionResponse.Content.ReadFromJsonAsync<ReleaseScriptView>())!;
        var fourthInclusionResponse = await Include(client, release.Id, fourth.Id, fourth.CurrentRevisionId!.Value, 4, "include-seed");
        Assert.Equal(HttpStatusCode.Created, fourthInclusionResponse.StatusCode);
        var retryInclude = await Include(client, release.Id, second.Id, second.CurrentRevisionId.Value, 2, "include-index");
        Assert.Equal(HttpStatusCode.Created, retryInclude.StatusCode);
        Assert.Equal(secondInclusion.Id, (await retryInclude.Content.ReadFromJsonAsync<ReleaseScriptView>())!.Id);
        var includeConflict = await Include(client, release.Id, second.Id, second.CurrentRevisionId.Value, 2, "include-index", orderOverride: 3);
        Assert.Equal(HttpStatusCode.Conflict, includeConflict.StatusCode);

        var dependencyResponse = await client.PostAsJsonAsync($"/api/deployments/releases/{release.Id}/sql-scripts/{secondInclusion.Id}/dependencies", new { prerequisiteReleaseSqlScriptId = firstInclusion.Id, idempotencyKey = "dep-index-base" });
        Assert.Equal(HttpStatusCode.Created, dependencyResponse.StatusCode);
        var secondDependency = await client.PostAsJsonAsync($"/api/deployments/releases/{release.Id}/sql-scripts/{thirdInclusion.Id}/dependencies", new { prerequisiteReleaseSqlScriptId = secondInclusion.Id, idempotencyKey = "dep-view-index" });
        Assert.Equal(HttpStatusCode.Created, secondDependency.StatusCode);
        var cycleResponse = await client.PostAsJsonAsync($"/api/deployments/releases/{release.Id}/sql-scripts/{firstInclusion.Id}/dependencies", new { prerequisiteReleaseSqlScriptId = secondInclusion.Id, idempotencyKey = "dep-cycle" });
        Assert.Equal(HttpStatusCode.BadRequest, cycleResponse.StatusCode);
        var incompatibleOrder = await client.PostAsJsonAsync($"/api/deployments/releases/{release.Id}/sql-scripts/{firstInclusion.Id}/dependencies", new { prerequisiteReleaseSqlScriptId = (await fourthInclusionResponse.Content.ReadFromJsonAsync<ReleaseScriptView>())!.Id, idempotencyKey = "dep-order-invalid" });
        Assert.Equal(HttpStatusCode.BadRequest, incompatibleOrder.StatusCode);

        var activation = await client.PutAsJsonAsync($"/api/deployments/releases/{release.Id}/status", new { status = "Active", actor = "Tester", idempotencyKey = "sql-release-active" });
        Assert.Equal(HttpStatusCode.NoContent, activation.StatusCode);
        var firstAttempt = await CreateExecution(client, firstInclusion.Id, environment.Id, "base-skipped");
        var invalidTransition = await AddEventRaw(client, firstAttempt.Id, "Succeeded", "skip-invalid-transition", null, DateTimeOffset.UtcNow);
        Assert.Equal(HttpStatusCode.Conflict, invalidTransition.StatusCode);
        var skipWithoutReason = await client.PostAsJsonAsync($"/api/sql-script-executions/{firstAttempt.Id}/events", new
        { state = "Skipped", actor = "Tester", declaredAtUtc = DateTimeOffset.UtcNow, justification = (string?)null, idempotencyKey = "skip-without-reason" });
        Assert.Equal(HttpStatusCode.BadRequest, skipWithoutReason.StatusCode);
        var skipped = await AddEvent(client, firstAttempt.Id, "Skipped", "skip-base", "Condition not met.", DateTimeOffset.UtcNow);
        Assert.Equal("Skipped", skipped.State);
        var skippedReplay = await AddEvent(client, firstAttempt.Id, "Skipped", "skip-base", "Condition not met.", skipped.DeclaredAtUtc);
        Assert.Equal(skipped.Id, skippedReplay.Id);
        var skippedKeyConflict = await AddEventRaw(client, firstAttempt.Id, "Skipped", "skip-base", "Different reason.", skipped.DeclaredAtUtc);
        Assert.Equal(HttpStatusCode.Conflict, skippedKeyConflict.StatusCode);

        var downstream = await CreateExecution(client, secondInclusion.Id, environment.Id, "index-blocked");
        var createReplay = await client.PostAsJsonAsync("/api/sql-script-executions", new
        { releaseSqlScriptId = secondInclusion.Id, environmentId = environment.Id, actor = "Tester", declaredAtUtc = downstream.Events.First().DeclaredAtUtc, idempotencyKey = "index-blocked" });
        Assert.Equal(HttpStatusCode.Created, createReplay.StatusCode);
        Assert.Equal(downstream.Id, (await createReplay.Content.ReadFromJsonAsync<ExecutionView>())!.Id);
        var createKeyConflict = await client.PostAsJsonAsync("/api/sql-script-executions", new
        { releaseSqlScriptId = secondInclusion.Id, environmentId = environment.Id, actor = "Different actor", declaredAtUtc = downstream.Events.First().DeclaredAtUtc, idempotencyKey = "index-blocked" });
        Assert.Equal(HttpStatusCode.Conflict, createKeyConflict.StatusCode);
        var blockedStart = await AddEventRaw(client, downstream.Id, "Started", "index-start-blocked", null, DateTimeOffset.UtcNow);
        Assert.Equal(HttpStatusCode.Conflict, blockedStart.StatusCode);
        var thirdExecution = await CreateExecution(client, thirdInclusion.Id, environment.Id, "view-blocked");
        var skippedDependency = await AddEventRaw(client, thirdExecution.Id, "Started", "view-start-blocked", null, DateTimeOffset.UtcNow);
        Assert.Equal(HttpStatusCode.Conflict, skippedDependency.StatusCode);

        var retryBase = await CreateExecution(client, firstInclusion.Id, environment.Id, "base-retry");
        var plannedDeclaredFuture = DateTimeOffset.UtcNow.AddDays(2);
        var startDeclaredPast = DateTimeOffset.UtcNow.AddDays(-2);
        var started = await AddEvent(client, retryBase.Id, "Started", "base-start", null, plannedDeclaredFuture);
        var succeeded = await AddEvent(client, retryBase.Id, "Succeeded", "base-success", "Declared by local operator.", startDeclaredPast);
        Assert.True(succeeded.CapturedAtUtc >= started.CapturedAtUtc);
        Assert.True(succeeded.DeclaredAtUtc < started.DeclaredAtUtc);

        var downstreamStart = await AddEvent(client, downstream.Id, "Started", "index-start", null, DateTimeOffset.UtcNow);
        var downstreamSuccess = await AddEvent(client, downstream.Id, "Succeeded", "index-success", "Declared only.", DateTimeOffset.UtcNow);
        Assert.Equal("Succeeded", downstreamSuccess.State);

        var notApplicableAttempt = await CreateExecution(client, secondInclusion.Id, environment.Id, "index-not-applicable");
        Assert.True(notApplicableAttempt.Sequence > downstream.Sequence);
        var notApplicable = await AddEvent(client, notApplicableAttempt.Id, "NotApplicable", "index-not-applicable-event", "This environment excludes the index change.", DateTimeOffset.UtcNow);
        Assert.Equal("NotApplicable", notApplicable.State);
        var thirdStillBlocked = await AddEventRaw(client, thirdExecution.Id, "Started", "view-start-still-blocked", null, DateTimeOffset.UtcNow);
        Assert.Equal(HttpStatusCode.Conflict, thirdStillBlocked.StatusCode);

        var skippedStatus = await client.GetFromJsonAsync<EnvironmentRow[]>($"/api/sql-scripts/environment-status?releaseId={release.Id}&environmentId={environment.Id}");
        Assert.True(skippedStatus!.Single(x => x.ReleaseSqlScriptId == firstInclusion.Id).DependenciesSatisfied);
        Assert.Equal("Succeeded", skippedStatus!.Single(x => x.ReleaseSqlScriptId == firstInclusion.Id).LatestState);
        var notApplicableRow = skippedStatus!.Single(x => x.ReleaseSqlScriptId == secondInclusion.Id);
        Assert.Equal("NotApplicable", notApplicableRow.LatestState);
        Assert.False(notApplicableRow.IsPending);
        Assert.False(skippedStatus!.Single(x => x.ReleaseSqlScriptId == thirdInclusion.Id).DependenciesSatisfied);

        var closed = await client.PutAsJsonAsync($"/api/deployments/releases/{release.Id}/status", new { status = "Closed", actor = "Tester", idempotencyKey = "sql-release-close" });
        Assert.Equal(HttpStatusCode.NoContent, closed.StatusCode);
        var compositionAfterClose = await Include(client, release.Id, first.Id, first.CurrentRevisionId.Value, 3, "closed-include");
        Assert.Equal(HttpStatusCode.Conflict, compositionAfterClose.StatusCode);
        var lateEvidence = await client.PostAsJsonAsync($"/api/sql-script-executions/{downstream.Id}/evidence", new
        { kind = "Text", label = "Recorded after closure", value = "Operator states execution completed.", repositoryId = (Guid?)null,
            relativePath = (string?)null, addedBy = "Tester", declaredAtUtc = DateTimeOffset.UtcNow.AddDays(-1), idempotencyKey = "late-evidence" });
        Assert.Equal(HttpStatusCode.Created, lateEvidence.StatusCode);
        var evidenceBody = await lateEvidence.Content.ReadFromJsonAsync<EvidenceView>();
        var sqlAsEvidence = await client.PostAsJsonAsync($"/api/sql-script-executions/{downstream.Id}/evidence", new
        { kind = "Text", label = "SQL body", value = "CREATE TABLE Example(Id INT);", repositoryId = (Guid?)null,
            relativePath = (string?)null, addedBy = "Tester", declaredAtUtc = DateTimeOffset.UtcNow, idempotencyKey = "sql-content-evidence" });
        Assert.Equal(HttpStatusCode.BadRequest, sqlAsEvidence.StatusCode);
        var secretAsEvidence = await client.PostAsJsonAsync($"/api/sql-script-executions/{downstream.Id}/evidence", new
        { kind = "Text", label = "Secret", value = "password=not-to-be-stored", repositoryId = (Guid?)null,
            relativePath = (string?)null, addedBy = "Tester", declaredAtUtc = DateTimeOffset.UtcNow, idempotencyKey = "secret-evidence" });
        Assert.Equal(HttpStatusCode.BadRequest, secretAsEvidence.StatusCode);
        var evidenceReplay = await client.PostAsJsonAsync($"/api/sql-script-executions/{downstream.Id}/evidence", new
        { kind = "Text", label = "Recorded after closure", value = "Operator states execution completed.", repositoryId = (Guid?)null,
            relativePath = (string?)null, addedBy = "Tester", declaredAtUtc = evidenceBody!.DeclaredAtUtc, idempotencyKey = "late-evidence" });
        Assert.Equal(HttpStatusCode.Created, evidenceReplay.StatusCode);
        Assert.Equal(evidenceBody.Id, (await evidenceReplay.Content.ReadFromJsonAsync<EvidenceView>())!.Id);

        await File.WriteAllTextAsync(Path.Combine(fixture.RepositoryPath, "01-base.sql"), "CREATE TABLE Example(Id BIGINT);", new UTF8Encoding(false));
        var scan = await client.PostAsync($"/api/sql-scripts/{first.Id}/scan", null);
        var changedBase = (await scan.Content.ReadFromJsonAsync<ScanView>())!;
        Assert.True(changedBase.RevisionAdded);
        var newReleaseResponse = await client.PostAsJsonAsync("/api/deployments/releases", new { projectId = fixture.ProjectId, name = "sql-1.1", description = "new exact revision", idempotencyKey = "sql-release-create-2" });
        var newRelease = (await newReleaseResponse.Content.ReadFromJsonAsync<ReleaseView>())!;
        var newInclusionResponse = await Include(client, newRelease.Id, first.Id, changedBase.Script.CurrentRevisionId!.Value, 1, "include-base-new-revision");
        Assert.Equal(HttpStatusCode.Created, newInclusionResponse.StatusCode);
        var newInclusion = (await newInclusionResponse.Content.ReadFromJsonAsync<ReleaseScriptView>())!;
        var secondNewInclusionResponse = await Include(client, newRelease.Id, second.Id, second.CurrentRevisionId.Value, 2, "include-index-new-release");
        Assert.Equal(HttpStatusCode.Created, secondNewInclusionResponse.StatusCode);
        var secondNewInclusion = (await secondNewInclusionResponse.Content.ReadFromJsonAsync<ReleaseScriptView>())!;
        var dependencyNewRelease = await client.PostAsJsonAsync($"/api/deployments/releases/{newRelease.Id}/sql-scripts/{secondNewInclusion.Id}/dependencies",
            new { prerequisiteReleaseSqlScriptId = newInclusion.Id, idempotencyKey = "new-release-index-dependency" });
        Assert.Equal(HttpStatusCode.Created, dependencyNewRelease.StatusCode);
        var newReleaseActive = await client.PutAsJsonAsync($"/api/deployments/releases/{newRelease.Id}/status", new { status = "Active", actor = "Tester", idempotencyKey = "sql-release-active-2" });
        Assert.Equal(HttpStatusCode.NoContent, newReleaseActive.StatusCode);
        var newRevisionStatus = await client.GetFromJsonAsync<EnvironmentRow[]>($"/api/sql-scripts/environment-status?releaseId={newRelease.Id}&environmentId={environment.Id}");
        Assert.Equal(2, newRevisionStatus!.Length);
        Assert.True(newRevisionStatus.Single(x => x.ReleaseSqlScriptId == newInclusion.Id).IsPending);
        Assert.Equal(newInclusion.RevisionId, newRevisionStatus.Single(x => x.ReleaseSqlScriptId == newInclusion.Id).RevisionId);
        var newRevisionDependent = await CreateExecution(client, secondNewInclusion.Id, environment.Id, "new-index-execution");
        var exactRevisionBlocked = await AddEventRaw(client, newRevisionDependent.Id, "Started", "new-index-start", null, DateTimeOffset.UtcNow);
        Assert.Equal(HttpStatusCode.Conflict, exactRevisionBlocked.StatusCode);

        fixture.Factory.Dispose();
        using var restarted = new SqlScriptApiFactory(fixture.DatabasePath);
        using var restartedClient = restarted.CreateClient();
        var recovered = await restartedClient.GetFromJsonAsync<ExecutionView[]>($"/api/sql-script-executions?projectId={fixture.ProjectId}");
        Assert.Contains(recovered!, x => x.Id == downstream.Id && x.State == "Succeeded" && x.Evidence.Any(e => e.Label == "Recorded after closure"));
        Assert.Contains(recovered!, x => x.ReleaseSqlScriptId == secondInclusion.Id && x.State == "Succeeded");
        Assert.Contains(recovered!, x => x.ReleaseSqlScriptId == secondInclusion.Id && x.State == "NotApplicable");
        var recoveredProjection = await restartedClient.GetFromJsonAsync<EnvironmentRow[]>($"/api/sql-scripts/environment-status?releaseId={release.Id}&environmentId={environment.Id}");
        Assert.Equal("NotApplicable", recoveredProjection!.Single(x => x.ReleaseSqlScriptId == secondInclusion.Id).LatestState);
        await using (var db = await restarted.Services.GetRequiredService<IDbContextFactory<ControlCenterDbContext>>().CreateDbContextAsync())
        {
            await Assert.ThrowsAsync<Microsoft.Data.Sqlite.SqliteException>(async () => await db.Database.ExecuteSqlRawAsync("UPDATE SqlScriptRevisions SET EncodingName = 'changed' WHERE Id = {0}", first.CurrentRevisionId));
            await Assert.ThrowsAsync<Microsoft.Data.Sqlite.SqliteException>(async () => await db.Database.ExecuteSqlRawAsync("DELETE FROM SqlScriptExecutionEvents WHERE Id = {0}", succeeded.Id));
            await Assert.ThrowsAsync<Microsoft.Data.Sqlite.SqliteException>(async () => await db.Database.ExecuteSqlRawAsync("DELETE FROM SqlScriptExecutionEvidence WHERE Id = {0}", evidenceBody!.Id));
        }
    }

    [Fact]
    public async Task RejectsPathsOutsideInventoriedRepository()
    {
        await using var fixture = await SqlScriptFixture.CreateAsync();
        using var client = fixture.Factory.CreateClient();
        var outsidePath = Path.Combine(Path.GetDirectoryName(fixture.RepositoryPath)!, "outside.sql");
        await File.WriteAllTextAsync(outsidePath, "SELECT 1;");
        var traversal = await client.PostAsJsonAsync("/api/sql-scripts", new
        { projectId = fixture.ProjectId, projectComponentId = fixture.ComponentId, repositoryId = fixture.RepositoryId,
            relativePath = "../outside.sql", scriptKey = "traversal", name = "Traversal", idempotencyKey = "traversal-create" });
        Assert.Equal(HttpStatusCode.BadRequest, traversal.StatusCode);

        var unauthorizedRoot = Path.Combine(Path.GetTempPath(), $"dcc-unlisted-{Guid.NewGuid():N}");
        Directory.CreateDirectory(unauthorizedRoot);
        await File.WriteAllTextAsync(Path.Combine(unauthorizedRoot, "outside.sql"), "SELECT 2;");
        var unauthorizedRepository = Guid.NewGuid();
        await using (var db = await fixture.Factory.Services.GetRequiredService<IDbContextFactory<ControlCenterDbContext>>().CreateDbContextAsync())
        {
            db.Repositories.Add(new Repository { Id = unauthorizedRepository, ProjectId = fixture.ProjectId, Path = unauthorizedRoot });
            await db.SaveChangesAsync();
        }
        var unauthorized = await client.PostAsJsonAsync("/api/sql-scripts", new
        { projectId = fixture.ProjectId, projectComponentId = (Guid?)null, repositoryId = unauthorizedRepository,
            relativePath = "outside.sql", scriptKey = "outside", name = "Outside", idempotencyKey = "outside-create" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, unauthorized.StatusCode);
        Directory.Delete(unauthorizedRoot, true);
    }

    [Fact]
    public async Task RejectsSymbolicLinkWhenWindowsAllowsCreatingTheTestFixture()
    {
        await using var fixture = await SqlScriptFixture.CreateAsync();
        using var client = fixture.Factory.CreateClient();
        var target = Path.Combine(fixture.RootPath, "target.sql");
        await File.WriteAllTextAsync(target, "SELECT 'must not be read';");
        var link = Path.Combine(fixture.RepositoryPath, "linked.sql");
        if (!CreateSymbolicLink(link, target, 0x2))
            throw Xunit.Sdk.SkipException.ForSkip("This Windows account cannot create symbolic links; junction behavior has a separate unprivileged test.");
        var symlinkResponse = await client.PostAsJsonAsync("/api/sql-scripts", new
        { projectId = fixture.ProjectId, projectComponentId = fixture.ComponentId, repositoryId = fixture.RepositoryId,
            relativePath = "linked.sql", scriptKey = "linked", name = "Linked", idempotencyKey = "linked-create" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, symlinkResponse.StatusCode);
    }

    [Fact]
    public async Task RejectsWindowsJunctionWithoutFollowingItsSqlFiles()
    {
        await using var fixture = await SqlScriptFixture.CreateAsync();
        using var client = fixture.Factory.CreateClient();
        var targetDirectory = Path.Combine(fixture.RootPath, "linked-directory-target");
        Directory.CreateDirectory(targetDirectory);
        await File.WriteAllTextAsync(Path.Combine(targetDirectory, "junction.sql"), "SELECT 'must not be read';");
        var junction = Path.Combine(fixture.RepositoryPath, "linked-directory");
        using var process = Process.Start(new ProcessStartInfo("cmd.exe")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            ArgumentList = { "/d", "/c", "mklink", "/J", junction, targetDirectory }
        })!;
        await process.WaitForExitAsync();
        Assert.Equal(0, process.ExitCode);
        var junctionResponse = await client.PostAsJsonAsync("/api/sql-scripts", new
        { projectId = fixture.ProjectId, projectComponentId = fixture.ComponentId, repositoryId = fixture.RepositoryId,
            relativePath = "linked-directory/junction.sql", scriptKey = "junction", name = "Junction", idempotencyKey = "junction-create" });
        Assert.Equal(HttpStatusCode.UnprocessableEntity, junctionResponse.StatusCode);
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll", EntryPoint = "CreateSymbolicLinkW", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateSymbolicLink(string link, string target, uint flags);

    private static async Task<ScriptView> Register(HttpClient client, SqlScriptFixture fixture, string key, string path)
    {
        var response = await client.PostAsJsonAsync("/api/sql-scripts", new
        {
            projectId = fixture.ProjectId, projectComponentId = fixture.ComponentId, repositoryId = fixture.RepositoryId,
            relativePath = path, scriptKey = key, name = key, idempotencyKey = $"register-{key}"
        });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<ScriptView>())!;
    }

    private static async Task<HttpResponseMessage> Include(HttpClient client, Guid releaseId, Guid scriptId, Guid revisionId, int order, string key, int? orderOverride = null) =>
        await client.PostAsJsonAsync($"/api/deployments/releases/{releaseId}/sql-scripts", new
        { sqlScriptId = scriptId, revisionId, projectComponentId = (Guid?)null, order = orderOverride ?? order, idempotencyKey = key });

    private static async Task<ExecutionView> CreateExecution(HttpClient client, Guid releaseScriptId, Guid environmentId, string key)
    {
        var response = await client.PostAsJsonAsync("/api/sql-script-executions", new
        { releaseSqlScriptId = releaseScriptId, environmentId, actor = "Tester", declaredAtUtc = DateTimeOffset.UtcNow, idempotencyKey = key });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<ExecutionView>())!;
    }

    private static async Task<EventView> AddEvent(HttpClient client, Guid id, string state, string key, string? reason, DateTimeOffset declaredAt)
    {
        var response = await AddEventRaw(client, id, state, key, reason, declaredAt);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<EventView>())!;
    }

    private static Task<HttpResponseMessage> AddEventRaw(HttpClient client, Guid id, string state, string key, string? reason, DateTimeOffset declaredAt) =>
        client.PostAsJsonAsync($"/api/sql-script-executions/{id}/events", new
        { state, actor = "Tester", declaredAtUtc = declaredAt, justification = reason, idempotencyKey = key });

    private sealed class SqlScriptFixture : IAsyncDisposable
    {
        private SqlScriptFixture(string rootPath, string repositoryPath, string databasePath, Guid projectId, Guid componentId, Guid repositoryId, SqlScriptApiFactory factory)
        { RootPath = rootPath; RepositoryPath = repositoryPath; DatabasePath = databasePath; ProjectId = projectId; ComponentId = componentId; RepositoryId = repositoryId; Factory = factory; }
        public string RootPath { get; }
        public string RepositoryPath { get; }
        public string DatabasePath { get; }
        public Guid ProjectId { get; }
        public Guid ComponentId { get; }
        public Guid RepositoryId { get; }
        public SqlScriptApiFactory Factory { get; }

        public static async Task<SqlScriptFixture> CreateAsync()
        {
            var root = Path.Combine(Path.GetTempPath(), $"dcc-sqlscript-{Guid.NewGuid():N}");
            var repository = Path.Combine(root, "repository");
            Directory.CreateDirectory(repository);
            var databasePath = Path.Combine(root, "catalog.sqlite");
            var projectId = Guid.NewGuid(); var componentId = Guid.NewGuid(); var repositoryId = Guid.NewGuid();
            var factory = new SqlScriptApiFactory(databasePath);
            await using var db = await factory.Services.GetRequiredService<IDbContextFactory<ControlCenterDbContext>>().CreateDbContextAsync();
            db.Projects.Add(new Project { Id = projectId, Name = "SQL script test project" });
            db.ScanRoots.Add(new ScanRoot { Path = root, Name = "Test root", IsAccessible = true });
            db.Repositories.Add(new Repository { Id = repositoryId, ProjectId = projectId, Path = repository, IsAccessible = true });
            db.ProjectComponents.Add(new ProjectComponent { Id = componentId, ProjectId = projectId, Name = "Database", Kind = ProjectComponentKind.Sql });
            db.ProjectComponentRepositories.Add(new ProjectComponentRepository { ComponentId = componentId, RepositoryId = repositoryId });
            await db.SaveChangesAsync();
            return new SqlScriptFixture(root, repository, databasePath, projectId, componentId, repositoryId, factory);
        }

        public ValueTask DisposeAsync()
        {
            Factory.Dispose();
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (Directory.Exists(RootPath)) DeleteWithoutFollowingReparsePoints(RootPath);
            return ValueTask.CompletedTask;
        }

        private static void DeleteWithoutFollowingReparsePoints(string path)
        {
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            {
                Directory.Delete(path);
                return;
            }
            foreach (var childDirectory in Directory.EnumerateDirectories(path)) DeleteWithoutFollowingReparsePoints(childDirectory);
            foreach (var file in Directory.EnumerateFiles(path)) File.Delete(file);
            Directory.Delete(path);
        }
    }

    private sealed class SqlScriptApiFactory(string databasePath) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Development");
            builder.ConfigureLogging(logging => logging.ClearProviders());
            builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(new Dictionary<string, string?>
            { ["ConnectionStrings:ControlCenter"] = $"Data Source={databasePath}" }));
        }
    }

    private sealed record ScriptView(Guid Id, Guid ProjectId, Guid? ProjectComponentId, string ScriptKey, string Name,
        string SourceState, Guid? CurrentRevisionId, string? CurrentSha256);
    private sealed record RevisionView(Guid Id, string Sha256, long ByteLength);
    private sealed record ScanView(ScriptView Script, bool RevisionAdded, string? Sha256);
    private sealed record EnvironmentView(Guid Id);
    private sealed record ReleaseView(Guid Id);
    private sealed record ReleaseScriptView(Guid Id, Guid RevisionId);
    private sealed record EventView(Guid Id, string State, DateTimeOffset DeclaredAtUtc, DateTimeOffset CapturedAtUtc);
    private sealed record EvidenceView(Guid Id, string Label, DateTimeOffset DeclaredAtUtc);
    private sealed record ExecutionView(Guid Id, Guid ReleaseSqlScriptId, string State, int Sequence, IReadOnlyCollection<EventView> Events, IReadOnlyCollection<EvidenceView> Evidence);
    private sealed record EnvironmentRow(Guid ReleaseSqlScriptId, Guid RevisionId, string? LatestState, bool IsPending, bool DependenciesSatisfied);
}
