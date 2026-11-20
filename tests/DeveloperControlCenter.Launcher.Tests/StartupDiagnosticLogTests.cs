namespace DeveloperControlCenter.Launcher.Tests;

public sealed class StartupDiagnosticLogTests
{
    [Fact]
    public void Diagnostic_log_records_phase_and_exception_type_without_exception_message()
    {
        var root = Path.Combine(Path.GetTempPath(), $"dcc-launcher-log-{Guid.NewGuid():N}");
        var path = Path.Combine(root, "launcher.jsonl");
        var previous = Environment.GetEnvironmentVariable("DCC_LAUNCHER_DIAGNOSTICS_PATH");
        const string syntheticSecret = "synthetic-token-must-not-be-logged";
        try
        {
            Environment.SetEnvironmentVariable("DCC_LAUNCHER_DIAGNOSTICS_PATH", path);
            StartupDiagnosticLog.Record("startup-failed", "health-check", "Local health endpoint", null,
                new InvalidOperationException(syntheticSecret));

            var content = File.ReadAllText(path);
            Assert.Contains("startup-failed", content, StringComparison.Ordinal);
            Assert.Contains("health-check", content, StringComparison.Ordinal);
            Assert.Contains(nameof(InvalidOperationException), content, StringComparison.Ordinal);
            Assert.DoesNotContain(syntheticSecret, content, StringComparison.Ordinal);
            Assert.DoesNotContain("connectionString", content, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            Environment.SetEnvironmentVariable("DCC_LAUNCHER_DIAGNOSTICS_PATH", previous);
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }
}
