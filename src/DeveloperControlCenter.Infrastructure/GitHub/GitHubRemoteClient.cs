using System.Collections.Concurrent;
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

public sealed class DefaultGitHubHttpClientFactory : IGitHubHttpClientFactory
{
    public HttpClient CreateClient() => new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }) { Timeout = TimeSpan.FromSeconds(30) };
}

public sealed class GitHubRemoteClientFactory(TimeProvider timeProvider, IGitHubHttpClientFactory httpClientFactory) : IGitHubRemoteClientFactory
{
    private readonly ConcurrentDictionary<(long AppId, long InstallationId), CachedInstallationToken> _tokens = new();
    private readonly HttpClient _http = httpClientFactory.CreateClient();

    public IGitHubRemoteClient Create(long appId, long installationId, string privateKeyPem) =>
        new GitHubRemoteClient(_http, appId, installationId, privateKeyPem, timeProvider, _tokens);

    public void Invalidate(long appId, long installationId) => _tokens.TryRemove((appId, installationId), out _);

    internal sealed record CachedInstallationToken(string Value, DateTimeOffset ExpiresAtUtc);
}

internal sealed class GitHubRemoteClient(HttpClient http, long appId, long installationId, string privateKeyPem, TimeProvider timeProvider,
    ConcurrentDictionary<(long AppId, long InstallationId), GitHubRemoteClientFactory.CachedInstallationToken> tokens) : IGitHubRemoteClient
{
    private const string ApiOrigin = "https://api.github.com";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<IReadOnlyList<RemoteGitHubRepository>> GetInstallationRepositoriesAsync(CancellationToken cancellationToken)
    {
        var json = await GetAllAsync($"{ApiOrigin}/installation/repositories?per_page=100", cancellationToken);
        return json.SelectMany(page => page.GetProperty("repositories").EnumerateArray()).Select(item =>
        {
            var owner = item.GetProperty("owner").GetProperty("login").GetString() ?? string.Empty;
            return new RemoteGitHubRepository(item.GetProperty("id").GetInt64(), owner, item.GetProperty("name").GetString() ?? string.Empty,
                item.GetProperty("full_name").GetString() ?? $"{owner}/{item.GetProperty("name").GetString()}", item.GetProperty("private").GetBoolean(),
                GetString(item, "default_branch"), GetDate(item, "updated_at"));
        }).ToArray();
    }

    public async Task<IReadOnlyList<RemoteGitHubItem>> GetRepositoryItemsAsync(string owner, string repository, CancellationToken cancellationToken)
    {
        owner = Uri.EscapeDataString(owner); repository = Uri.EscapeDataString(repository);
        var prefix = $"{ApiOrigin}/repos/{owner}/{repository}";
        var all = new List<RemoteGitHubItem>();
        var branches = await GetAllAsync($"{prefix}/branches?per_page=100", cancellationToken);
        foreach (var item in branches.SelectMany(page => page.EnumerateArray()))
            all.Add(new(GitHubItemKind.Branch, GetString(item, "name") ?? string.Empty, GetString(item, "name"), null, GetString(item.GetProperty("commit"), "sha"), GetString(item, "name"), GetString(item.GetProperty("commit"), "url"), null));

        var commits = await GetAllAsync($"{prefix}/commits?per_page=100", cancellationToken);
        var commitItems = commits.SelectMany(page => page.EnumerateArray()).Take(100).ToArray();
        foreach (var item in commitItems)
        {
            var sha = GetString(item, "sha") ?? string.Empty;
            var commit = item.GetProperty("commit");
            all.Add(new(GitHubItemKind.Commit, sha, GetString(commit.GetProperty("message")), null, sha, null, GetString(item, "html_url"), GetDate(commit.GetProperty("author"), "date")));
        }

        var pulls = await GetAllAsync($"{prefix}/pulls?state=all&sort=updated&direction=desc&per_page=100", cancellationToken);
        var pullItems = pulls.SelectMany(page => page.EnumerateArray()).Take(100).ToArray();
        foreach (var item in pullItems)
        {
            var number = item.GetProperty("number").GetInt32();
            var head = item.GetProperty("head");
            var state = GetString(item, "merged_at") is not null ? "merged" : GetString(item, "state");
            var body = GetString(item, "title") ?? "";
            all.Add(new(GitHubItemKind.PullRequest, number.ToString(CultureInfo.InvariantCulture), body, state, GetString(head.GetProperty("sha")) , GetString(head.GetProperty("ref")), GetString(item, "html_url"), GetDate(item, "updated_at")));
            var reviews = await GetAllAsync($"{prefix}/pulls/{number}/reviews?per_page=100", cancellationToken);
            foreach (var review in reviews.SelectMany(page => page.EnumerateArray()))
                all.Add(new(GitHubItemKind.Review, GetIdentifier(review, "id") ?? Guid.NewGuid().ToString("N"), GetString(review, "state"), GetString(review, "state"), GetString(review, "commit_id"), null, GetString(review, "html_url"), GetDate(review, "submitted_at")));
        }

        foreach (var item in commitItems.Take(30))
        {
            var sha = GetString(item, "sha") ?? string.Empty;
            var statusPages = await GetAllAsync($"{prefix}/commits/{Uri.EscapeDataString(sha)}/statuses?per_page=100", cancellationToken);
            foreach (var status in statusPages.SelectMany(page => page.EnumerateArray()))
                all.Add(new(GitHubItemKind.CommitStatus, GetIdentifier(status, "id") ?? $"{sha}:{GetString(status, "context")}", GetString(status, "context"), GetString(status, "state"), sha, null, GetString(status, "target_url"), GetDate(status, "updated_at") ?? GetDate(status, "created_at")));
            var checkPages = await GetAllAsync($"{prefix}/commits/{Uri.EscapeDataString(sha)}/check-runs?per_page=100", cancellationToken);
            foreach (var check in checkPages.SelectMany(page => page.GetProperty("check_runs").EnumerateArray()))
                all.Add(new(GitHubItemKind.CheckRun, GetIdentifier(check, "id") ?? $"{sha}:{GetString(check, "name")}", GetString(check, "name"), GetString(check, "conclusion") ?? GetString(check, "status"), sha, null, GetString(check, "html_url"), GetDate(check, "completed_at") ?? GetDate(check, "started_at")));
        }

        var workflows = await GetAllAsync($"{prefix}/actions/runs?per_page=100", cancellationToken);
        foreach (var run in workflows.SelectMany(page => page.GetProperty("workflow_runs").EnumerateArray()))
            all.Add(new(GitHubItemKind.WorkflowRun, GetIdentifier(run, "id") ?? string.Empty, GetString(run, "name"), GetString(run, "conclusion") ?? GetString(run, "status"), GetString(run, "head_sha"), GetString(run, "head_branch"), GetString(run, "html_url"), GetDate(run, "updated_at")));
        return all.Where(item => item.Key.Length is > 0 and <= 200).ToArray();
    }

    private async Task<IReadOnlyList<JsonElement>> GetAllAsync(string firstUrl, CancellationToken cancellationToken)
    {
        var documents = new List<JsonElement>();
        var next = firstUrl;
        for (var page = 0; next is not null && page < 20; page++)
        {
            using var response = await SendWithRetryAsync(new HttpRequestMessage(HttpMethod.Get, ValidateApiUrl(next)), cancellationToken);
            var payload = await ReadResponseBodyAsync(response, cancellationToken);
            if (!response.IsSuccessStatusCode) throw ToRemoteException(response.StatusCode, response.Headers, payload);
            using var document = JsonDocument.Parse(payload);
            documents.Add(document.RootElement.Clone());
            next = ParseNext(response.Headers, firstUrl);
        }
        if (next is not null) throw new GitHubRemoteException(GitHubConnectionState.Error, "GitHub excedió el límite de páginas permitido para una consulta.");
        return documents;
    }

    private async Task<HttpResponseMessage> SendWithRetryAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        // Rebuild the request each attempt so no Authorization header leaks into redirects or another host.
        var method = request.Method; var url = request.RequestUri!; request.Dispose();
        for (var attempt = 0; attempt < 3; attempt++)
        {
            var token = await GetInstallationTokenAsync(cancellationToken);
            using var outgoing = new HttpRequestMessage(method, url);
            outgoing.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            outgoing.Headers.UserAgent.ParseAdd("DeveloperControlCenter/1.0");
            outgoing.Headers.Accept.ParseAdd("application/vnd.github+json");
            outgoing.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
            var response = await SendHttpAsync(outgoing, cancellationToken);
            if (response.StatusCode is not (HttpStatusCode.TooManyRequests or HttpStatusCode.Forbidden) || attempt == 2)
            {
                if ((int)response.StatusCode is >= 300 and < 400) { response.Dispose(); throw new GitHubRemoteException(GitHubConnectionState.Error, "GitHub respondió con una redirección y fue bloqueada."); }
                return response;
            }
            var remaining = response.Headers.TryGetValues("X-RateLimit-Remaining", out var values) ? values.FirstOrDefault() : null;
            var secondary = response.Headers.TryGetValues("Retry-After", out var retryValues) ? retryValues.FirstOrDefault() : null;
            var responseText = await response.Content.ReadAsStringAsync(cancellationToken);
            var isSecondaryLimit = responseText.Contains("secondary rate limit", StringComparison.OrdinalIgnoreCase) || responseText.Contains("abuse detection", StringComparison.OrdinalIgnoreCase);
            if (response.StatusCode == HttpStatusCode.Forbidden && remaining != "0" && secondary is null && !isSecondaryLimit) return response;
            var delay = int.TryParse(secondary, out var seconds) ? TimeSpan.FromSeconds(Math.Clamp(seconds, 1, 60)) :
                remaining == "0" && headersReset(response.Headers, out var reset) ? TimeSpan.FromSeconds(Math.Clamp((reset - timeProvider.GetUtcNow()).TotalSeconds, 1, 60)) :
                isSecondaryLimit ? TimeSpan.FromMinutes(1) : TimeSpan.FromSeconds(attempt + 1);
            response.Dispose(); await Task.Delay(delay, cancellationToken);
        }
        throw new GitHubRemoteException(GitHubConnectionState.RateLimited, "GitHub mantiene el límite de solicitudes.");
    }

    private async Task<string> GetInstallationTokenAsync(CancellationToken cancellationToken)
    {
        var key = (appId, installationId); var now = timeProvider.GetUtcNow();
        if (tokens.TryGetValue(key, out var cached) && cached.ExpiresAtUtc > now.AddMinutes(5)) return cached.Value;
        var jwt = GitHubAppJwt.Create(appId, privateKeyPem, now);
        using var request = new HttpRequestMessage(HttpMethod.Post, $"{ApiOrigin}/app/installations/{installationId}/access_tokens");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", jwt);
        request.Headers.UserAgent.ParseAdd("DeveloperControlCenter/1.0"); request.Headers.Accept.ParseAdd("application/vnd.github+json"); request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
        using var response = await SendHttpAsync(request, cancellationToken);
        var body = await ReadResponseBodyAsync(response, cancellationToken);
        if (!response.IsSuccessStatusCode) throw ToRemoteException(response.StatusCode, response.Headers, body);
        using var json = JsonDocument.Parse(body);
        var value = json.RootElement.GetProperty("token").GetString() ?? throw new GitHubRemoteException(GitHubConnectionState.Error, "GitHub no devolvió token de instalación.");
        if (!DateTimeOffset.TryParse(GetString(json.RootElement, "expires_at"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var expiration)) throw new GitHubRemoteException(GitHubConnectionState.Error, "GitHub devolvió expiración de token inválida.");
        tokens[key] = new GitHubRemoteClientFactory.CachedInstallationToken(value, expiration);
        return value;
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

    private static GitHubRemoteException ToRemoteException(HttpStatusCode status, HttpResponseHeaders headers, byte[] body)
    {
        var remaining = headers.TryGetValues("X-RateLimit-Remaining", out var values) ? values.FirstOrDefault() : null;
        var state = status == HttpStatusCode.Unauthorized ? GitHubConnectionState.InvalidCredentials :
            status == HttpStatusCode.Forbidden && remaining == "0" || status == HttpStatusCode.TooManyRequests ? GitHubConnectionState.RateLimited :
            status == HttpStatusCode.Forbidden ? GitHubConnectionState.InsufficientPermissions :
            status is HttpStatusCode.RequestTimeout or HttpStatusCode.BadGateway or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout ? GitHubConnectionState.Offline : GitHubConnectionState.Error;
        DateTimeOffset? reset = headersReset(headers, out var parsedReset) ? parsedReset : null;
        _ = body; // Never include upstream response text in errors or logs.
        var message = status switch { HttpStatusCode.Unauthorized => "Las credenciales de GitHub App no son válidas.", HttpStatusCode.Forbidden => state == GitHubConnectionState.RateLimited ? "GitHub aplicó un límite de solicitudes." : "La instalación no tiene permisos suficientes o no tiene acceso al repositorio.", HttpStatusCode.NotFound => "GitHub no encontró el recurso o no está autorizado para verlo.", _ => "GitHub no está disponible o devolvió un error." };
        return new GitHubRemoteException(state, message, reset);
    }

    private static string? GetString(JsonElement parent, string property) => parent.ValueKind == JsonValueKind.Object && parent.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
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
        try { return await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken); }
        catch (HttpRequestException ex) { throw new GitHubRemoteException(GitHubConnectionState.Offline, "No se pudo establecer conexión con GitHub.", innerException: ex); }
        catch (TaskCanceledException ex) when (!cancellationToken.IsCancellationRequested) { throw new GitHubRemoteException(GitHubConnectionState.Offline, "La solicitud a GitHub excedió el tiempo permitido.", innerException: ex); }
    }

    private static async Task<byte[]> ReadResponseBodyAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try { return await response.Content.ReadAsByteArrayAsync(cancellationToken); }
        catch (HttpRequestException ex) { throw new GitHubRemoteException(GitHubConnectionState.Offline, "Se interrumpió la respuesta de GitHub.", innerException: ex); }
        catch (IOException ex) { throw new GitHubRemoteException(GitHubConnectionState.Offline, "Se interrumpió la respuesta de GitHub.", innerException: ex); }
    }
}
