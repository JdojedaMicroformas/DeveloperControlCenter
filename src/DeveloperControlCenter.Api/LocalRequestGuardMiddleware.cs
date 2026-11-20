using Microsoft.Extensions.Primitives;

namespace DeveloperControlCenter.Api;

/// <summary>Restricts Host and browser Origin headers to DCC's local entry points. CORS remains disabled.</summary>
public sealed class LocalRequestGuardMiddleware(RequestDelegate next, ApiHostOptions runtime, IHostEnvironment environment)
{
    private static readonly HashSet<string> LocalHostNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "127.0.0.1", "localhost", "testserver"
    };

    public async Task InvokeAsync(HttpContext context)
    {
        if (!IsAllowedHost(context.Request.Host, context.Request.Scheme))
        {
            context.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }

        var origin = context.Request.Headers.Origin;
        if (!StringValues.IsNullOrEmpty(origin) && !IsAllowedOrigin(context, origin.ToString()))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        var fetchSite = context.Request.Headers["Sec-Fetch-Site"].ToString();
        if (fetchSite.Equals("cross-site", StringComparison.OrdinalIgnoreCase))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        await next(context);
    }

    private bool IsAllowedHost(HostString host, string scheme)
    {
        if (runtime.LauncherMode)
            return scheme.Equals("http", StringComparison.OrdinalIgnoreCase) &&
                   host.Host.Equals("127.0.0.1", StringComparison.OrdinalIgnoreCase) &&
                   host.Port == runtime.LoopbackPort;

        if (!LocalHostNames.Contains(host.Host)) return false;
        if (environment.IsEnvironment("Testing")) return true;
        if (host.Port is null) return true;
        return host.Port is 5173 or 5191 or 7250;
    }

    private bool IsAllowedOrigin(HttpContext context, string value)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var origin) ||
            (origin.Scheme != Uri.UriSchemeHttp && origin.Scheme != Uri.UriSchemeHttps) ||
            origin.UserInfo.Length != 0 || origin.AbsolutePath != "/" || origin.Query.Length != 0 || origin.Fragment.Length != 0)
            return false;

        if (runtime.LauncherMode)
            return origin.Scheme.Equals(Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) &&
                   origin.Host.Equals("127.0.0.1", StringComparison.OrdinalIgnoreCase) &&
                   origin.Port == runtime.LoopbackPort;

        var requestOrigin = $"{context.Request.Scheme}://{context.Request.Host}";
        if (origin.GetLeftPart(UriPartial.Authority).Equals(requestOrigin, StringComparison.OrdinalIgnoreCase)) return true;
        if (!environment.IsDevelopment()) return false;

        return IsOneOf(origin, "http", "localhost", 5173) ||
               IsOneOf(origin, "http", "127.0.0.1", 5173) ||
               IsOneOf(origin, "http", "localhost", 5191) ||
               IsOneOf(origin, "http", "127.0.0.1", 5191) ||
               IsOneOf(origin, "https", "localhost", 7250);
    }

    private static bool IsOneOf(Uri uri, string scheme, string host, int port) =>
        uri.Scheme.Equals(scheme, StringComparison.OrdinalIgnoreCase) &&
        uri.Host.Equals(host, StringComparison.OrdinalIgnoreCase) && uri.Port == port;
}
