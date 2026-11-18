using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using DeveloperControlCenter.Application.Jira;
using DeveloperControlCenter.Domain;

namespace DeveloperControlCenter.Infrastructure.Jira;

public sealed class AtlassianJiraRemoteClientFactory : IJiraRemoteClientFactory, IDisposable
{
    private readonly HttpClient _http = new(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false }) { Timeout = TimeSpan.FromSeconds(45) };
    private static readonly System.Text.RegularExpressions.Regex SiteHost = new("^[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?\\.atlassian\\.net$", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant | System.Text.RegularExpressions.RegexOptions.Compiled);

    public IJiraRemoteClient Create(JiraInstance instance, string apiToken)
    {
        var scoped = instance.AuthenticationMode is JiraAuthenticationMode.ScopedUserApiTokenBasic or JiraAuthenticationMode.ScopedServiceAccountBearer;
        if (!Enum.IsDefined(instance.AuthenticationMode)) throw new ArgumentException("Unsupported Jira authentication mode.", nameof(instance));
        Uri baseUri;
        if (scoped)
        {
            if (!Guid.TryParse(instance.CloudId, out var cloudId)) throw new ArgumentException("A valid Jira Cloud ID is required.", nameof(instance));
            baseUri = new Uri($"https://api.atlassian.com/ex/jira/{cloudId:D}/rest/api/3/");
        }
        else
        {
            if (!Uri.TryCreate(instance.SiteUrl, UriKind.Absolute, out var site) || site.Scheme != Uri.UriSchemeHttps || !site.IsDefaultPort || site.AbsolutePath != "/" || !string.IsNullOrEmpty(site.UserInfo) || !string.IsNullOrEmpty(site.Query) || !string.IsNullOrEmpty(site.Fragment) || !SiteHost.IsMatch(site.IdnHost))
                throw new ArgumentException("Jira site must be an HTTPS Atlassian Cloud host.", nameof(instance));
            baseUri = new Uri(site.GetLeftPart(UriPartial.Authority) + "/rest/api/3/");
        }
        return new AtlassianJiraRemoteClient(_http, baseUri, instance.AuthenticationMode, instance.AccountEmail, apiToken);
    }

    public void Dispose() => _http.Dispose();
}

public sealed class AtlassianJiraRemoteClient(HttpClient http, Uri baseUri, JiraAuthenticationMode mode, string? accountEmail, string apiToken) : IJiraRemoteClient
{
    private const int MaximumAttempts = 4;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<JiraCurrentUser> GetCurrentUserAsync(CancellationToken cancellationToken)
    {
        using var response = await SendAsync(() => new HttpRequestMessage(HttpMethod.Get, new Uri(baseUri, "myself")), cancellationToken);
        using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken);
        var root = doc.RootElement;
        return new JiraCurrentUser(RequiredString(root, "accountId"), OptionalString(root, "displayName") ?? "Atlassian user");
    }

    public async Task<JiraIssuePage> SearchIssuesAsync(string jql, IReadOnlyList<string> fields, int pageSize, string? nextPageToken, CancellationToken cancellationToken)
    {
        var body = new JiraSearchRequest(jql, fields, Math.Clamp(pageSize, 1, 100), nextPageToken);
        using var response = await SendAsync(() => new HttpRequestMessage(HttpMethod.Post, new Uri(baseUri, "search/jql")) { Content = JsonContent.Create(body, options: JsonOptions) }, cancellationToken);
        using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken);
        var root = doc.RootElement;
        var issues = root.TryGetProperty("issues", out var issueArray) && issueArray.ValueKind == JsonValueKind.Array ? issueArray.EnumerateArray().Select(ParseIssue).ToArray() : [];
        return new JiraIssuePage(issues, OptionalString(root, "nextPageToken"));
    }

    public async Task<JiraRemoteIssue> GetIssueAsync(string issueIdOrKey, CancellationToken cancellationToken)
    {
        var query = "?fields=summary,description,status,issuetype,project,assignee,reporter,created,updated";
        using var response = await SendAsync(() => new HttpRequestMessage(HttpMethod.Get, new Uri(baseUri, "issue/" + Uri.EscapeDataString(issueIdOrKey) + query)), cancellationToken);
        using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken);
        return ParseIssue(doc.RootElement);
    }

    public async Task<JiraProjectPage> SearchProjectsAsync(int startAt, int pageSize, CancellationToken cancellationToken)
    {
        var uri = new Uri(baseUri, $"project/search?startAt={Math.Max(0, startAt)}&maxResults={Math.Clamp(pageSize, 1, 100)}&orderBy=name");
        using var response = await SendAsync(() => new HttpRequestMessage(HttpMethod.Get, uri), cancellationToken);
        using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(cancellationToken), cancellationToken: cancellationToken);
        var root = doc.RootElement;
        var projects = root.TryGetProperty("values", out var array) && array.ValueKind == JsonValueKind.Array
            ? array.EnumerateArray().Select(x => new JiraRemoteProject(RequiredString(x, "id"), RequiredString(x, "key"), OptionalString(x, "name") ?? "(unnamed project)")).ToArray()
            : [];
        return new JiraProjectPage(projects, Integer(root, "startAt", startAt), Integer(root, "maxResults", pageSize), Integer(root, "total", projects.Length));
    }

    private async Task<HttpResponseMessage> SendAsync(Func<HttpRequestMessage> createRequest, CancellationToken cancellationToken)
    {
        for (var attempt = 0; ; attempt++)
        {
            using var request = createRequest();
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
            request.Headers.Authorization = CreateAuthorization();
            HttpResponseMessage response;
            try { response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken); }
            catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested) { throw new JiraRemoteException(JiraConnectionState.Offline, "Jira did not respond before the local request timed out.", innerException: ex); }
            catch (HttpRequestException ex) { throw new JiraRemoteException(JiraConnectionState.Offline, "Jira is unreachable. Cached issues remain available and may be out of date.", innerException: ex); }
            if ((response.StatusCode == HttpStatusCode.TooManyRequests || (int)response.StatusCode >= 500) && attempt < MaximumAttempts - 1)
            {
                var delay = RetryDelay(response, attempt);
                response.Dispose();
                if (delay > TimeSpan.Zero) await Task.Delay(delay, cancellationToken);
                continue;
            }
            if ((int)response.StatusCode is >= 300 and < 400)
            {
                response.Dispose();
                throw new JiraRemoteException(JiraConnectionState.RedirectBlocked, "Atlassian attempted to redirect the request. Redirects are blocked to protect the API token.");
            }
            if (response.IsSuccessStatusCode) return response;
            var state = response.StatusCode switch
            {
                HttpStatusCode.Unauthorized => JiraConnectionState.InvalidCredentials,
                HttpStatusCode.Forbidden => JiraConnectionState.InsufficientPermissions,
                HttpStatusCode.TooManyRequests => JiraConnectionState.RateLimited,
                _ => JiraConnectionState.Error
            };
            var publicMessage = response.StatusCode switch
            {
                HttpStatusCode.Unauthorized => "Atlassian rejected the credentials. Verify the token, account email, and token mode.",
                HttpStatusCode.Forbidden => "The account or token lacks Jira read permissions for this operation.",
                HttpStatusCode.TooManyRequests => "Jira rate limit reached; the request will be retried later.",
                HttpStatusCode.NotFound => "The Jira resource was not found. Verify the site URL or Cloud ID.",
                _ when (int)response.StatusCode >= 500 => "Atlassian returned a temporary server error.",
                _ => "Atlassian rejected the read request. Verify the connection configuration and permissions."
            };
            TimeSpan? retryAfter = response.StatusCode == HttpStatusCode.TooManyRequests ? RetryDelay(response, attempt) : null;
            response.Dispose();
            throw new JiraRemoteException(state, publicMessage, retryAfter);
        }
    }

    private AuthenticationHeaderValue CreateAuthorization()
    {
        if (mode == JiraAuthenticationMode.ScopedServiceAccountBearer) return new AuthenticationHeaderValue("Bearer", apiToken);
        var raw = Encoding.UTF8.GetBytes($"{accountEmail}:{apiToken}");
        try { return new AuthenticationHeaderValue("Basic", Convert.ToBase64String(raw)); }
        finally { System.Security.Cryptography.CryptographicOperations.ZeroMemory(raw); }
    }

    private static TimeSpan RetryDelay(HttpResponseMessage response, int attempt)
    {
        var header = response.Headers.RetryAfter;
        var delay = header?.Delta ?? (header?.Date is DateTimeOffset date ? date - DateTimeOffset.UtcNow : TimeSpan.FromSeconds(Math.Min(30, Math.Pow(2, attempt + 1))));
        return TimeSpan.FromMilliseconds(Math.Clamp(delay.TotalMilliseconds, 0, TimeSpan.FromMinutes(2).TotalMilliseconds));
    }

    private static JiraRemoteIssue ParseIssue(JsonElement element)
    {
        var id = RequiredString(element, "id"); var key = RequiredString(element, "key");
        var fields = element.TryGetProperty("fields", out var value) && value.ValueKind == JsonValueKind.Object ? value : default;
        var project = Child(fields, "project"); var status = Child(fields, "status"); var type = Child(fields, "issuetype"); var assignee = Child(fields, "assignee"); var reporter = Child(fields, "reporter");
        return new JiraRemoteIssue(id, key, OptionalString(fields, "summary") ?? key, PlainText(fields, "description"), OptionalString(status, "name"), OptionalString(type, "name"), OptionalString(project, "id"), OptionalString(project, "key"), OptionalString(assignee, "accountId"), OptionalString(assignee, "displayName"), OptionalString(reporter, "accountId"), OptionalString(reporter, "displayName"), ParseDate(fields, "created"), ParseDate(fields, "updated"));
    }

    private static string? PlainText(JsonElement fields, string name)
    {
        var element = Child(fields, name); if (element.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null) return null;
        var result = new StringBuilder(); AppendText(element, result);
        var text = result.ToString(); return text.Length <= 16000 ? text : text[..16000];
    }
    private static void AppendText(JsonElement element, StringBuilder output)
    {
        if (element.ValueKind == JsonValueKind.Object)
        {
            if (element.TryGetProperty("text", out var text) && text.ValueKind == JsonValueKind.String) output.Append(text.GetString()).Append(' ');
            foreach (var property in element.EnumerateObject()) if (property.Name != "text") AppendText(property.Value, output);
        }
        else if (element.ValueKind == JsonValueKind.Array) foreach (var item in element.EnumerateArray()) AppendText(item, output);
    }
    private static JsonElement Child(JsonElement value, string property) => value.ValueKind == JsonValueKind.Object && value.TryGetProperty(property, out var child) ? child : default;
    private static string RequiredString(JsonElement value, string property) => OptionalString(value, property) ?? throw new JiraRemoteException(JiraConnectionState.Error, "Atlassian returned an incomplete response; no data was changed.");
    private static string? OptionalString(JsonElement value, string property) => Child(value, property).ValueKind == JsonValueKind.String ? Child(value, property).GetString() : null;
    private static int Integer(JsonElement value, string property, int fallback) { var child = Child(value, property); return child.ValueKind == JsonValueKind.Number && child.TryGetInt32(out var result) ? result : fallback; }
    private static DateTimeOffset? ParseDate(JsonElement value, string property) => DateTimeOffset.TryParse(OptionalString(value, property), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed) ? parsed.ToUniversalTime() : null;
    private sealed record JiraSearchRequest(string Jql, IReadOnlyList<string> Fields, int MaxResults, string? NextPageToken);
}
