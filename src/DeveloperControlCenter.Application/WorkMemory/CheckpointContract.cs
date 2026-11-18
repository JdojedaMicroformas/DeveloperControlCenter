using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace DeveloperControlCenter.Application.WorkMemory;

public sealed record CreateWorkSessionCommand(Guid ProjectId, string Title, IReadOnlyCollection<Guid> RepositoryIds, string IdempotencyKey);
public sealed record CheckpointContent(int FormatVersion, string Title, string Summary, string ContentMarkdown,
    IReadOnlyCollection<DecisionContent> Decisions, IReadOnlyCollection<PendingContent> PendingItems,
    IReadOnlyCollection<EvidenceContent> Evidence);
public sealed record DecisionContent(string Title, string Description, string? Rationale);
public sealed record PendingContent(string Title, string Description, string Status, string Priority);
public sealed record EvidenceContent(string Kind, string Label, Guid? RepositoryId, string? RelativePath, string? Value);

public static partial class CheckpointContract
{
    public const int MaxMarkdownBytes = 65536;
    public static string ValidateAndSanitize(CheckpointContent content)
    {
        if (content is null || content.Title is null || content.Summary is null || content.ContentMarkdown is null || content.Decisions is null || content.PendingItems is null || content.Evidence is null) throw new ArgumentException("Checkpoint fields cannot be null.");
        if (content.FormatVersion != 1) throw new ArgumentException("Unsupported checkpoint format version.");
        if (string.IsNullOrWhiteSpace(content.Title) || content.Title.Trim().Length > 160) throw new ArgumentException("Checkpoint title must contain 1 to 160 characters.");
        if (content.Summary.Length > 4000 || content.ContentMarkdown.Length == 0 || Encoding.UTF8.GetByteCount(content.ContentMarkdown) > MaxMarkdownBytes) throw new ArgumentException("Checkpoint content exceeds its allowed size.");
        if (content.Decisions.Count > 100 || content.PendingItems.Count > 200 || content.Evidence.Count > 200) throw new ArgumentException("Checkpoint contains too many structured items.");
        if (content.Decisions.Any(x => x.Title is null || x.Title.Length is < 1 or > 160 || x.Description is null || x.Description.Length > 2000 || x.Rationale?.Length > 2000)) throw new ArgumentException("Decision details exceed their allowed size.");
        if (content.PendingItems.Any(x => x.Title is null || x.Title.Length is < 1 or > 160 || x.Description is null || x.Description.Length > 2000)) throw new ArgumentException("Pending item details exceed their allowed size.");
        if (content.Evidence.Any(x => x.Label is null || x.Label.Length is < 1 or > 200 || x.RelativePath?.Length > 1024 || x.Value?.Length > 2048)) throw new ArgumentException("Evidence details exceed their allowed size.");
        var combined = string.Join("\n", content.Title, content.Summary, content.ContentMarkdown,
            string.Join("\n", content.Decisions.SelectMany(x => new[] { x.Title, x.Description, x.Rationale ?? "" })),
            string.Join("\n", content.PendingItems.SelectMany(x => new[] { x.Title, x.Description })),
            string.Join("\n", content.Evidence.SelectMany(x => new[] { x.Label, x.Value ?? "" })));
        if (SecretPattern().IsMatch(combined)) throw new ArgumentException("Checkpoint appears to contain a secret; remove it before saving.");
        return SanitizeText(content.ContentMarkdown);
    }

    public static string SanitizeText(string value)
    {
        var sanitized = Regex.Replace(value.Replace("\r\n", "\n").Replace('\r', '\n'), @"<\s*(script|iframe|object|embed|style)[^>]*>[\s\S]*?<\s*/\s*\1\s*>", "[HTML removed]", RegexOptions.IgnoreCase);
        sanitized = Regex.Replace(sanitized, @"<[^>]*>", "", RegexOptions.CultureInvariant);
        sanitized = Regex.Replace(sanitized, @"!\[([^\]]*)\]\([^)]*\)", "[image removed: $1]", RegexOptions.IgnoreCase);
        return Regex.Replace(sanitized, @"\]\(\s*(?:javascript|data|vbscript):[^)]*\)", "](blocked-link)", RegexOptions.IgnoreCase);
    }

    public static string SanitizeSingleLine(string value) => SanitizeText(value).Replace('\n', ' ').Trim();
    public static bool IsSecretLike(string value) => SecretPattern().IsMatch(value);

    public static bool IsSafeRelativePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || Path.IsPathFullyQualified(path) || path.Contains(':')) return false;
        var parts = path.Replace('\\', '/').Split('/');
        return !path.Any(char.IsControl) && parts.All(x => x.Length > 0 && x != "." && x != "..") && !path.StartsWith('/') && !path.StartsWith('\\');
    }

    public static string Hash(CheckpointContent content) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(System.Text.Json.JsonSerializer.Serialize(content))));

    [GeneratedRegex(@"(?i)(-----BEGIN (?:RSA |EC |OPENSSH )?PRIVATE KEY-----|\bBearer\s+[A-Za-z0-9._~+/-]{12,}|\b(?:password|passwd|secret|api[_-]?key|access[_-]?token)\s*[:=]\s*\S+)")]
    private static partial Regex SecretPattern();
}
