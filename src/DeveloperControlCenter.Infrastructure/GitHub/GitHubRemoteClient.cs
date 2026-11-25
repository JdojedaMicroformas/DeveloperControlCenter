using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using DeveloperControlCenter.Application.GitHub;
using DeveloperControlCenter.Domain;

namespace DeveloperControlCenter.Infrastructure.GitHub;

public interface IGitHubHttpClientFactory { HttpClient CreateClient(); }

internal sealed class GitHubRateLimitPauseRegistry(TimeProvider clock)
{
    private readonly ConcurrentDictionary<long, DateTimeOffset> _until = new();
    public void Pause(long installationId, DateTimeOffset until) => _until.AddOrUpdate(installationId, until, (_, current) => current > until ? current : until);
    public async Task WaitAsync(long installationId, CancellationToken ct)
    {
        while (_until.TryGetValue(installationId, out var until))
        {
            var delay = until - clock.GetUtcNow();
            if (delay <= TimeSpan.Zero) { _until.TryRemove(new KeyValuePair<long, DateTimeOffset>(installationId, until)); return; }
            await Task.Delay(delay, clock, ct);
            _until.TryRemove(new KeyValuePair<long, DateTimeOffset>(installationId, until));
            return;
        }
    }
}

public sealed class DefaultGitHubHttpClientFactory : IGitHubHttpClientFactory
{
    public HttpClient CreateClient() => new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }) { Timeout = TimeSpan.FromSeconds(30) };
}

public sealed class GitHubRemoteClientFactory(TimeProvider timeProvider, IGitHubHttpClientFactory httpClientFactory, int maxConcurrentHttpRequests = 8) : IGitHubRemoteClientFactory
{
    private readonly ConcurrentDictionary<(long AppId, long InstallationId), CachedInstallationToken> _tokens = new();
    private readonly ConcurrentDictionary<(long AppId, long InstallationId), SemaphoreSlim> _tokenGates = new();
    private readonly HttpClient _http = httpClientFactory.CreateClient();
    private readonly SemaphoreSlim _httpGate = new(Math.Clamp(maxConcurrentHttpRequests, 1, 20), Math.Clamp(maxConcurrentHttpRequests, 1, 20));
    private readonly GitHubRateLimitPauseRegistry _rateLimits = new(timeProvider);

    public IGitHubRemoteClient Create(long appId, long installationId, string privateKeyPem, Action<GitHubHttpAttempt>? diagnostics = null, string? correlationId = null) =>
        new GitHubRemoteClient(_http, _httpGate, _rateLimits, appId, installationId, privateKeyPem, timeProvider, _tokens, _tokenGates, diagnostics, correlationId);

    public void Invalidate(long appId, long installationId) => _tokens.TryRemove((appId, installationId), out _);

    internal sealed record CachedInstallationToken(string Value, DateTimeOffset ExpiresAtUtc);
}

internal sealed class GitHubRemoteClient(HttpClient http, SemaphoreSlim httpGate, GitHubRateLimitPauseRegistry rateLimits, long appId, long installationId, string privateKeyPem, TimeProvider timeProvider,
    ConcurrentDictionary<(long AppId, long InstallationId), GitHubRemoteClientFactory.CachedInstallationToken> tokens,
    ConcurrentDictionary<(long AppId, long InstallationId), SemaphoreSlim> tokenGates,
    Action<GitHubHttpAttempt>? diagnostics, string? correlationId) : IGitHubRemoteClient
{
    private const string ApiOrigin = "https://api.github.com";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<IReadOnlyList<RemoteGitHubRepository>> GetInstallationRepositoriesAsync(CancellationToken cancellationToken)
    {
        var json = await GetAllAsync($"{ApiOrigin}/installation/repositories?per_page=100", "ListInstallationRepositories", null, cancellationToken);
        return json.SelectMany(page => page.GetProperty("repositories").EnumerateArray()).Select(item =>
        {
            var owner = item.GetProperty("owner").GetProperty("login").GetString() ?? string.Empty;
            return new RemoteGitHubRepository(item.GetProperty("id").GetInt64(), owner, item.GetProperty("name").GetString() ?? string.Empty,
                item.GetProperty("full_name").GetString() ?? $"{owner}/{item.GetProperty("name").GetString()}", item.GetProperty("private").GetBoolean(),
                GetString(item, "default_branch"), GetDate(item, "updated_at"), GetBoolean(item, "archived"), GetString(item, "html_url"),
                GetDate(item, "created_at"), GetDate(item, "pushed_at"));
        }).ToArray();
    }

    public async Task<IReadOnlyList<RemoteGitHubItem>> GetRepositoryItemsAsync(string owner, string repository, CancellationToken cancellationToken, long? gitHubRepositoryId = null)
    {
        owner = Uri.EscapeDataString(owner); repository = Uri.EscapeDataString(repository);
        var prefix = $"{ApiOrigin}/repos/{owner}/{repository}";
        var all = new List<RemoteGitHubItem>();
        var branches = await GetAllAsync($"{prefix}/branches?per_page=100", "ListBranches", gitHubRepositoryId, cancellationToken);
        foreach (var item in branches.SelectMany(page => page.EnumerateArray()))
            all.Add(new(GitHubItemKind.Branch, GetString(item, "name") ?? string.Empty, GetString(item, "name"), null, GetString(item.GetProperty("commit"), "sha"), GetString(item, "name"), GetString(item.GetProperty("commit"), "url"), null));

        var commits = await GetAllAsync($"{prefix}/commits?per_page=100", "ListCommits", gitHubRepositoryId, cancellationToken);
        var commitItems = commits.SelectMany(page => page.EnumerateArray()).Take(100).ToArray();
        foreach (var item in commitItems)
        {
            var sha = GetString(item, "sha") ?? string.Empty;
            var commit = item.GetProperty("commit");
            all.Add(new(GitHubItemKind.Commit, sha, GetString(commit.GetProperty("message")), null, sha, null, GetString(item, "html_url"), GetDate(commit.GetProperty("author"), "date")));
        }

        var pulls = await GetAllAsync($"{prefix}/pulls?state=all&sort=updated&direction=desc&per_page=100", "ListPullRequests", gitHubRepositoryId, cancellationToken);
        var pullItems = pulls.SelectMany(page => page.EnumerateArray()).Take(100).ToArray();
        foreach (var item in pullItems)
        {
            var number = item.GetProperty("number").GetInt32();
            var head = item.GetProperty("head");
            var state = GetString(item, "merged_at") is not null ? "merged" : GetString(item, "state");
            var body = GetString(item, "title") ?? "";
            all.Add(new(GitHubItemKind.PullRequest, number.ToString(CultureInfo.InvariantCulture), body, state, GetString(head.GetProperty("sha")) , GetString(head.GetProperty("ref")), GetString(item, "html_url"), GetDate(item, "updated_at")));
            var reviews = await GetAllAsync($"{prefix}/pulls/{number}/reviews?per_page=100", "ListPullRequestReviews", gitHubRepositoryId, cancellationToken);
            foreach (var review in reviews.SelectMany(page => page.EnumerateArray()))
                all.Add(new(GitHubItemKind.Review, GetIdentifier(review, "id") ?? Guid.NewGuid().ToString("N"), GetString(review, "state"), GetString(review, "state"), GetString(review, "commit_id"), null, GetString(review, "html_url"), GetDate(review, "submitted_at")));
        }

        foreach (var item in commitItems.Take(30))
        {
            var sha = GetString(item, "sha") ?? string.Empty;
            var statusPages = await GetAllAsync($"{prefix}/commits/{Uri.EscapeDataString(sha)}/statuses?per_page=100", "ListCommitStatuses", gitHubRepositoryId, cancellationToken);
            foreach (var status in statusPages.SelectMany(page => page.EnumerateArray()))
                all.Add(new(GitHubItemKind.CommitStatus, GetIdentifier(status, "id") ?? $"{sha}:{GetString(status, "context")}", GetString(status, "context"), GetString(status, "state"), sha, null, GetString(status, "target_url"), GetDate(status, "updated_at") ?? GetDate(status, "created_at")));
            var checkPages = await GetAllAsync($"{prefix}/commits/{Uri.EscapeDataString(sha)}/check-runs?per_page=100", "ListCheckRuns", gitHubRepositoryId, cancellationToken);
            foreach (var check in checkPages.SelectMany(page => page.GetProperty("check_runs").EnumerateArray()))
                all.Add(new(GitHubItemKind.CheckRun, GetIdentifier(check, "id") ?? $"{sha}:{GetString(check, "name")}", GetString(check, "name"), GetString(check, "conclusion") ?? GetString(check, "status"), sha, null, GetString(check, "html_url"), GetDate(check, "completed_at") ?? GetDate(check, "started_at")));
        }

        var workflows = await GetAllAsync($"{prefix}/actions/runs?per_page=100", "ListWorkflowRuns", gitHubRepositoryId, cancellationToken);
        foreach (var run in workflows.SelectMany(page => page.GetProperty("workflow_runs").EnumerateArray()))
            all.Add(new(GitHubItemKind.WorkflowRun, GetIdentifier(run, "id") ?? string.Empty, GetString(run, "name"), GetString(run, "conclusion") ?? GetString(run, "status"), GetString(run, "head_sha"), GetString(run, "head_branch"), GetString(run, "html_url"), GetDate(run, "updated_at")));
        return all.Where(item => item.Key.Length is > 0 and <= 200).ToArray();
    }

    private async Task<IReadOnlyList<JsonElement>> GetAllAsync(string firstUrl, string operation, long? repositoryId, CancellationToken cancellationToken)
    {
        var documents = new List<JsonElement>();
        var next = firstUrl;
        for (var page = 0; next is not null && page < 20; page++)
        {
            using var response = await SendWithRetryAsync(new HttpRequestMessage(HttpMethod.Get, ValidateApiUrl(next)), operation, repositoryId, cancellationToken);
            var payload = await ReadResponseBodyAsync(response, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                var exception = ToRemoteException(response.StatusCode, response.Headers, payload, operation);
                if (exception.Category == GitHubSyncErrorCategory.EmptyRepository) return [];
                throw exception;
            }
            using var document = JsonDocument.Parse(payload);
            documents.Add(document.RootElement.Clone());
            next = ParseNext(response.Headers, firstUrl);
        }
        if (next is not null) throw new GitHubRemoteException(GitHubConnectionState.Error, "GitHub excedió el límite de páginas permitido para una consulta.");
        return documents;
    }

    private async Task<HttpResponseMessage> SendWithRetryAsync(HttpRequestMessage request, string operation, long? repositoryId, CancellationToken cancellationToken)
    {
        // Rebuild the request each attempt so no Authorization header leaks into redirects or another host.
        var method = request.Method; var url = request.RequestUri!; request.Dispose();
        for (var attempt = 0; attempt < 3; attempt++)
        {
            await rateLimits.WaitAsync(installationId, cancellationToken);
            var token = await GetInstallationTokenAsync(cancellationToken);
            using var outgoing = new HttpRequestMessage(method, url);
            outgoing.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            outgoing.Headers.UserAgent.ParseAdd("DeveloperControlCenter/1.0");
            outgoing.Headers.Accept.ParseAdd("application/vnd.github+json");
            outgoing.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
            var started = Stopwatch.GetTimestamp();
            HttpResponseMessage response;
            try { response = await SendHttpAsync(outgoing, cancellationToken); }
            catch (GitHubRemoteException ex)
            {
                var retry = attempt < 2 && ex.Category is GitHubSyncErrorCategory.NetworkError or GitHubSyncErrorCategory.Timeout;
                Notify(new(operation, repositoryId, method.Method, null, (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds, attempt + 1, retry ? "Retried" : "Failed", ex.Category, ex.PublicMessage, null, null, null, null, null, null, null));
                if (!retry) throw new GitHubRemoteException(ex.State, ex.PublicMessage, ex.ResetAtUtc, ex, ex.Category, null, operation);
                await Task.Delay(Backoff(attempt), timeProvider, cancellationToken);
                continue;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                Notify(new(operation, repositoryId, method.Method, null, (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds, attempt + 1, "Cancelled", GitHubSyncErrorCategory.Cancelled, "La operación fue cancelada.", null, null, null, null, null, null, null));
                throw;
            }
            if (((int)response.StatusCode == 408 || (int)response.StatusCode >= 500) && attempt < 2)
            {
                var transient = ToRemoteException(response.StatusCode, response.Headers, [], operation);
                Notify(Attempt(response, operation, repositoryId, attempt + 1, Stopwatch.GetElapsedTime(started), "Retried", transient.Category, transient.PublicMessage));
                response.Dispose();
                await Task.Delay(Backoff(attempt), timeProvider, cancellationToken);
                continue;
            }
            if (response.StatusCode is not (HttpStatusCode.TooManyRequests or HttpStatusCode.Forbidden) || attempt == 2)
            {
                if ((int)response.StatusCode is >= 300 and < 400)
                {
                    Notify(Attempt(response, operation, repositoryId, attempt + 1, Stopwatch.GetElapsedTime(started), "Failed", GitHubSyncErrorCategory.Unknown, "GitHub respondió con una redirección y fue bloqueada."));
                    response.Dispose(); throw new GitHubRemoteException(GitHubConnectionState.Error, "GitHub respondió con una redirección y fue bloqueada.", category: GitHubSyncErrorCategory.Unknown, httpStatusCode: (int)response.StatusCode, operation: operation);
                }
                if (!response.IsSuccessStatusCode)
                {
                    var errorBody = await response.Content.ReadAsByteArrayAsync(cancellationToken);
                    var contentHeaders = response.Content.Headers.ToArray();
                    response.Content.Dispose();
                    var replacement = new ByteArrayContent(errorBody);
                    foreach (var header in contentHeaders) replacement.Headers.TryAddWithoutValidation(header.Key, header.Value);
                    response.Content = replacement;
                    var exception = ToRemoteException(response.StatusCode, response.Headers, errorBody, operation);
                    Notify(Attempt(response, operation, repositoryId, attempt + 1, Stopwatch.GetElapsedTime(started), exception.Category == GitHubSyncErrorCategory.EmptyRepository ? "NotApplicable" : "Failed", exception.Category, exception.PublicMessage));
                }
                else Notify(Attempt(response, operation, repositoryId, attempt + 1, Stopwatch.GetElapsedTime(started), "Succeeded", null, null));
                return response;
            }
            var remaining = response.Headers.TryGetValues("X-RateLimit-Remaining", out var values) ? values.FirstOrDefault() : null;
            var secondary = response.Headers.TryGetValues("Retry-After", out var retryValues) ? retryValues.FirstOrDefault() : null;
            var responseText = await response.Content.ReadAsStringAsync(cancellationToken);
            var isSecondaryLimit = responseText.Contains("secondary rate limit", StringComparison.OrdinalIgnoreCase) || responseText.Contains("abuse detection", StringComparison.OrdinalIgnoreCase);
            if (response.StatusCode == HttpStatusCode.Forbidden && remaining != "0" && secondary is null && !isSecondaryLimit)
            {
                var bytes = Encoding.UTF8.GetBytes(responseText); response.Content.Dispose(); response.Content = new ByteArrayContent(bytes);
                Notify(Attempt(response, operation, repositoryId, attempt + 1, Stopwatch.GetElapsedTime(started), "Failed", GitHubSyncErrorCategory.PermissionDenied, "La instalación no tiene permisos suficientes o no tiene acceso al repositorio."));
                return response;
            }
            var delay = GetRateLimitDelay(response.Headers, remaining, secondary, isSecondaryLimit);
            rateLimits.Pause(installationId, timeProvider.GetUtcNow() + delay);
            Notify(Attempt(response, operation, repositoryId, attempt + 1, Stopwatch.GetElapsedTime(started), "Retried", isSecondaryLimit ? GitHubSyncErrorCategory.SecondaryRateLimit : GitHubSyncErrorCategory.PrimaryRateLimit, "GitHub aplicó un límite de solicitudes."));
            response.Dispose();
        }
        throw new GitHubRemoteException(GitHubConnectionState.RateLimited, "GitHub mantiene el límite de solicitudes.", category: GitHubSyncErrorCategory.PrimaryRateLimit, operation: operation);
    }

    private async Task<string> GetInstallationTokenAsync(CancellationToken cancellationToken)
    {
        var key = (appId, installationId);
        var tokenGate = tokenGates.GetOrAdd(key, static _ => new SemaphoreSlim(1, 1));
        await tokenGate.WaitAsync(cancellationToken);
        try
        {
        var now = timeProvider.GetUtcNow();
        if (tokens.TryGetValue(key, out var cached) && cached.ExpiresAtUtc > now.AddMinutes(5)) return cached.Value;
        var jwt = GitHubAppJwt.Create(appId, privateKeyPem, now);
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{ApiOrigin}/app/installations/{installationId}/access_tokens");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", jwt);
        request.Headers.UserAgent.ParseAdd("DeveloperControlCenter/1.0"); request.Headers.Accept.ParseAdd("application/vnd.github+json"); request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
        var started = Stopwatch.GetTimestamp();
        HttpResponseMessage tokenResponse;
        try { tokenResponse = await SendHttpAsync(request, cancellationToken); }
        catch (GitHubRemoteException ex)
        {
            Notify(new("CreateInstallationToken", null, "POST", null, (long)Stopwatch.GetElapsedTime(started).TotalMilliseconds, 1, "Failed", ex.Category, ex.PublicMessage, null, null, null, null, null, null, null));
            throw new GitHubRemoteException(ex.State, ex.PublicMessage, ex.ResetAtUtc, ex, ex.Category, ex.HttpStatusCode, "CreateInstallationToken");
        }
        using var response = tokenResponse;
        var body = await ReadResponseBodyAsync(response, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            var exception = ToRemoteException(response.StatusCode, response.Headers, body, "CreateInstallationToken");
            Notify(Attempt(response, "CreateInstallationToken", null, 1, Stopwatch.GetElapsedTime(started), "Failed", exception.Category, exception.PublicMessage));
            if (exception.Category is GitHubSyncErrorCategory.PrimaryRateLimit or GitHubSyncErrorCategory.SecondaryRateLimit)
            {
                var remaining = Header(response.Headers, "X-RateLimit-Remaining");
                var retryAfter = Header(response.Headers, "Retry-After");
                var secondary = Encoding.UTF8.GetString(body).Contains("secondary rate limit", StringComparison.OrdinalIgnoreCase);
                rateLimits.Pause(installationId, timeProvider.GetUtcNow() + GetRateLimitDelay(response.Headers, remaining, retryAfter, secondary));
            }
            throw exception;
        }
        Notify(Attempt(response, "CreateInstallationToken", null, 1, Stopwatch.GetElapsedTime(started), "Succeeded", null, null));
        using var json = JsonDocument.Parse(body);
        var value = json.RootElement.GetProperty("token").GetString() ?? throw new GitHubRemoteException(GitHubConnectionState.Error, "GitHub no devolvió token de instalación.");
        if (!DateTimeOffset.TryParse(GetString(json.RootElement, "expires_at"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var expiration)) throw new GitHubRemoteException(GitHubConnectionState.Error, "GitHub devolvió expiración de token inválida.");
        tokens[key] = new GitHubRemoteClientFactory.CachedInstallationToken(value, expiration);
        return value;
        }
        finally { tokenGate.Release(); }
    }

    private static string ValidateApiUrl(string value)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps || !string.Equals(uri.Host, "api.github.com", StringComparison.OrdinalIgnoreCase) || !uri.IsDefaultPort)
            throw new GitHubRemoteException(GitHubConnectionState.Error, "La URL de API GitHub no está autorizada.");
        return uri.AbsoluteUri;
    }

    private static string? ParseNext(HttpResponseHeaders headers, string baseUrl)
    {
        if (!headers.TryGetValues("Link", out var links)) return null;
        foreach (var link in links.SelectMany(value => value.Split(',')))
        {
            if (!link.Contains("rel=\"next\"", StringComparison.Ordinal)) continue;
            var start = link.IndexOf('<'); var end = link.IndexOf('>');
            if (start < 0 || end <= start) return null;
            var candidate = new Uri(new Uri(baseUrl), link[(start + 1)..end]).AbsoluteUri;
            return ValidateApiUrl(candidate);
        }
        return null;
    }

    private static GitHubRemoteException ToRemoteException(HttpStatusCode status, HttpResponseHeaders headers, byte[] body, string operation)
    {
        var remaining = headers.TryGetValues("X-RateLimit-Remaining", out var values) ? values.FirstOrDefault() : null;
        var bodyText = Encoding.UTF8.GetString(body);
        var secondaryLimit = bodyText.Contains("secondary rate limit", StringComparison.OrdinalIgnoreCase) || bodyText.Contains("abuse detection", StringComparison.OrdinalIgnoreCase);
        var category = status == HttpStatusCode.Unauthorized ? GitHubSyncErrorCategory.AuthenticationFailed :
            status == HttpStatusCode.Forbidden && remaining == "0" ? GitHubSyncErrorCategory.PrimaryRateLimit :
            status is (HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests) && secondaryLimit ? GitHubSyncErrorCategory.SecondaryRateLimit :
            status == HttpStatusCode.TooManyRequests && remaining == "0" ? GitHubSyncErrorCategory.PrimaryRateLimit :
            status == HttpStatusCode.Forbidden ? GitHubSyncErrorCategory.PermissionDenied :
            status == HttpStatusCode.NotFound ? GitHubSyncErrorCategory.NotFoundOrInaccessible :
            status == HttpStatusCode.Conflict && operation == "ListCommits" && bodyText.Contains("git repository is empty", StringComparison.OrdinalIgnoreCase) ? GitHubSyncErrorCategory.EmptyRepository :
            status == HttpStatusCode.UnprocessableEntity ? GitHubSyncErrorCategory.ValidationError :
            status == HttpStatusCode.RequestTimeout ? GitHubSyncErrorCategory.Timeout :
            (int)status >= 500 ? GitHubSyncErrorCategory.RemoteServiceError : GitHubSyncErrorCategory.Unknown;
        var state = status == HttpStatusCode.Unauthorized ? GitHubConnectionState.InvalidCredentials :
            category is GitHubSyncErrorCategory.PrimaryRateLimit or GitHubSyncErrorCategory.SecondaryRateLimit || status == HttpStatusCode.TooManyRequests ? GitHubConnectionState.RateLimited :
            status == HttpStatusCode.Forbidden ? GitHubConnectionState.InsufficientPermissions :
            status is HttpStatusCode.RequestTimeout or HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout ? GitHubConnectionState.Offline : GitHubConnectionState.Error;
        DateTimeOffset? reset = headersReset(headers, out var parsedReset) ? parsedReset : null;
        var message = status switch { HttpStatusCode.Unauthorized => "Las credenciales de GitHub App no son válidas.", HttpStatusCode.Forbidden => state == GitHubConnectionState.RateLimited ? "GitHub aplicó un límite de solicitudes." : "La instalación no tiene permisos suficientes o no tiene acceso al repositorio.", HttpStatusCode.NotFound => "GitHub no encontró el recurso o no está autorizado para verlo.", _ => "GitHub no está disponible o devolvió un error." };
        if (category == GitHubSyncErrorCategory.EmptyRepository) message = "El repositorio no contiene commits; la consulta no aplica.";
        return new GitHubRemoteException(state, message, reset, category: category, httpStatusCode: (int)status, operation: operation);
    }

    private GitHubHttpAttempt Attempt(HttpResponseMessage response, string operation, long? repositoryId, int number, TimeSpan elapsed, string result, GitHubSyncErrorCategory? category, string? message)
    {
        var headers = response.Headers;
        return new(operation, repositoryId, response.RequestMessage?.Method.Method ?? "GET", (int)response.StatusCode, (long)elapsed.TotalMilliseconds, number, result, category, message,
            Header(headers, "X-GitHub-Request-Id"), Numeric(headers, "X-RateLimit-Limit"), Numeric(headers, "X-RateLimit-Remaining"), Reset(headers), Numeric(headers, "X-RateLimit-Used"), Header(headers, "X-RateLimit-Resource"), RetryAfter(headers));
    }

    private void Notify(GitHubHttpAttempt attempt) => diagnostics?.Invoke(attempt with { CorrelationId = correlationId });
    private static string? Header(HttpResponseHeaders headers, string name) => headers.TryGetValues(name, out var values) ? LimitHeader(values.FirstOrDefault(), 128) : null;
    private static long? Numeric(HttpResponseHeaders headers, string name) => headers.TryGetValues(name, out var values) && long.TryParse(values.FirstOrDefault(), NumberStyles.None, CultureInfo.InvariantCulture, out var value) && value >= 0 ? value : null;
    private static DateTimeOffset? Reset(HttpResponseHeaders headers) => headersReset(headers, out var value) ? value : null;
    private static int? RetryAfter(HttpResponseHeaders headers)
    {
        if (!headers.TryGetValues("Retry-After", out var values)) return null;
        var value = values.FirstOrDefault();
        if (int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds)) return seconds >= 0 ? seconds : null;
        return DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var date) ? Math.Max(0, (int)(date - DateTimeOffset.UtcNow).TotalSeconds) : null;
    }
    private TimeSpan GetRateLimitDelay(HttpResponseHeaders headers, string? remaining, string? retryAfter, bool secondary)
    {
        if (int.TryParse(retryAfter, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds)) return TimeSpan.FromSeconds(Math.Max(1, seconds));
        if (DateTimeOffset.TryParse(retryAfter, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var retryAt)) return retryAt > timeProvider.GetUtcNow() ? retryAt - timeProvider.GetUtcNow() : TimeSpan.FromSeconds(1);
        if (remaining == "0" && headersReset(headers, out var reset)) return reset > timeProvider.GetUtcNow() ? reset - timeProvider.GetUtcNow() : TimeSpan.FromSeconds(1);
        return secondary ? TimeSpan.FromMinutes(1) : TimeSpan.FromSeconds(2);
    }
    private static TimeSpan Backoff(int attempt) => TimeSpan.FromMilliseconds(Math.Min(5000, 250 * Math.Pow(2, attempt)) + Random.Shared.Next(0, 251));
    private static string? LimitHeader(string? value, int max) => string.IsNullOrWhiteSpace(value) ? null : value.Length <= max ? value : value[..max];

    private static string? GetString(JsonElement parent, string property) => parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    private static bool GetBoolean(JsonElement parent, string property) => parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.True;
    private static string? GetIdentifier(JsonElement parent, string property) => parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(property, out var value) ? value.ValueKind switch { JsonValueKind.String => value.GetString(), JsonValueKind.Number => value.GetRawText(), _ => null } : null;
    private static string? GetString(JsonElement value) => value.ValueKind == JsonValueKind.String ? value.GetString() : null;
    private static DateTimeOffset? GetDate(JsonElement parent, string property) => DateTimeOffset.TryParse(GetString(parent, property), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var date) ? date : null;
    private static bool headersReset(HttpResponseHeaders headers, out DateTimeOffset reset)
    {
        reset = default;
        if (!headers.TryGetValues("X-RateLimit-Reset", out var values) || !long.TryParse(values.FirstOrDefault(), NumberStyles.None, CultureInfo.InvariantCulture, out var timestamp)) return false;
        try { reset = DateTimeOffset.FromUnixTimeSeconds(timestamp); return true; } catch (ArgumentOutOfRangeException) { return false; }
    }

    private async Task<HttpResponseMessage> SendHttpAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        await httpGate.WaitAsync(cancellationToken);
        // Keep the global permit until the response body is buffered as well as the headers.
        // Otherwise several large bodies could download concurrently after the gate is released.
        try { return await http.SendAsync(request, HttpCompletionOption.ResponseContentRead, cancellationToken); }
        catch (HttpRequestException ex) { throw new GitHubRemoteException(GitHubConnectionState.Offline, "No se pudo establecer conexión con GitHub.", innerException: ex, category: GitHubSyncErrorCategory.NetworkError); }
        catch (IOException ex) { throw new GitHubRemoteException(GitHubConnectionState.Offline, "Se interrumpió la respuesta de GitHub.", innerException: ex, category: GitHubSyncErrorCategory.NetworkError); }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested) { throw new GitHubRemoteException(GitHubConnectionState.Offline, "La solicitud a GitHub excedió el tiempo permitido.", innerException: ex, category: GitHubSyncErrorCategory.Timeout); }
        finally { httpGate.Release(); }
    }

    private static async Task<byte[]> ReadResponseBodyAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try { return await response.Content.ReadAsByteArrayAsync(cancellationToken); }
        catch (HttpRequestException ex) { throw new GitHubRemoteException(GitHubConnectionState.Offline, "Se interrumpió la respuesta de GitHub.", innerException: ex, category: GitHubSyncErrorCategory.NetworkError); }
        catch (IOException ex) { throw new GitHubRemoteException(GitHubConnectionState.Offline, "Se interrumpió la respuesta de GitHub.", innerException: ex, category: GitHubSyncErrorCategory.NetworkError); }
    }
}
