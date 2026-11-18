using DeveloperControlCenter.Application.WorkMemory;

namespace DeveloperControlCenter.UnitTests;

public sealed class CheckpointContractTests
{
    [Fact]
    public void Sanitizes_active_markdown_html_and_dangerous_links()
    {
        var content = new CheckpointContent(1, "Progress", "Summary", "<script>alert(1)</script><img src=x onerror=alert(1)> [bad](javascript:alert(1))", [], [], []);
        var result = CheckpointContract.ValidateAndSanitize(content);
        Assert.DoesNotContain("<script>", result, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("onerror", result, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("javascript:", result, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("notes/file.md", true)]
    [InlineData("../secret.txt", false)]
    [InlineData("C:\\secret.txt", false)]
    [InlineData("\\\\server\\share", false)]
    [InlineData("repo/../../secret", false)]
    public void Validates_relative_file_references(string path, bool expected) => Assert.Equal(expected, CheckpointContract.IsSafeRelativePath(path));

    [Fact]
    public void Rejects_secret_like_content() => Assert.Throws<ArgumentException>(() => CheckpointContract.ValidateAndSanitize(new CheckpointContent(1, "Checkpoint", "", "api_key=very-secret-value", [], [], [])));

    [Fact]
    public void Rejects_unsupported_version_and_oversized_content()
    {
        Assert.Throws<ArgumentException>(() => CheckpointContract.ValidateAndSanitize(new CheckpointContent(2, "Checkpoint", "", "text", [], [], [])));
        Assert.Throws<ArgumentException>(() => CheckpointContract.ValidateAndSanitize(new CheckpointContent(1, "Checkpoint", "", new string('x', CheckpointContract.MaxMarkdownBytes + 1), [], [], [])));
    }
}
