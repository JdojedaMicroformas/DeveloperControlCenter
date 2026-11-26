using System.Data.Common;
using DeveloperControlCenter.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace DeveloperControlCenter.Api;

public enum SqliteStartupFaultPoint
{
    BeforeBackup,
    DuringBackup,
    DuringMigration,
    AfterStagingValidation,
    BeforeFileReplace,
    AfterFileReplace,
    DuringPostPromotionValidation,
    BeforeActiveDatabasePreparation
}

/// <summary>Fault hooks are registered only by the Testing environment.</summary>
public interface ISqliteStartupFaultInjector
{
    Task ReachAsync(SqliteStartupFaultPoint point, CancellationToken cancellationToken);
    IInterceptor? CreateMigrationInterceptor();
}

public sealed class NoopSqliteStartupFaultInjector : ISqliteStartupFaultInjector
{
    public Task ReachAsync(SqliteStartupFaultPoint point, CancellationToken cancellationToken) => Task.CompletedTask;
    public IInterceptor? CreateMigrationInterceptor() => null;
}

/// <summary>Configuration-backed fault injection for isolated child-process certification only.</summary>
public sealed class TestingSqliteStartupFaultInjector : ISqliteStartupFaultInjector
{
    private readonly SqliteStartupFaultPoint? _point;
    private readonly string _mode;
    private readonly string _signalPath;

    public TestingSqliteStartupFaultInjector(IConfiguration configuration, IHostEnvironment environment, SqliteDatabaseLocation location)
    {
        if (!environment.IsEnvironment("Testing") || !location.Profile.Equals("Testing", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("SQLite startup fault injection is restricted to an isolated Testing profile.");

        var configured = configuration["Database:TestingFailurePoint"];
        if (!string.IsNullOrWhiteSpace(configured))
        {
            if (!Enum.TryParse<SqliteStartupFaultPoint>(configured, ignoreCase: true, out var parsed))
                throw new InvalidOperationException("Database:TestingFailurePoint is not recognized.");
            _point = parsed;
        }

        _mode = configuration["Database:TestingFailureMode"]?.Trim() ?? "Throw";
        if (!string.Equals(_mode, "Throw", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(_mode, "Pause", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Database:TestingFailureMode must be Throw or Pause.");

        _signalPath = location.AbsolutePath + "." + _point + ".signal";
        SqliteDatabasePathResolver.EnsureNoReparsePoints(_signalPath);
    }

    public async Task ReachAsync(SqliteStartupFaultPoint point, CancellationToken cancellationToken)
    {
        if (_point != point) return;
        if (string.Equals(_mode, "Throw", StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException($"Injected SQLite startup interruption at {point}.");

        await File.WriteAllTextAsync(_signalPath, point.ToString(), cancellationToken);
        await Task.Delay(Timeout.InfiniteTimeSpan, CancellationToken.None);
    }

    public IInterceptor? CreateMigrationInterceptor() => _point == SqliteStartupFaultPoint.DuringMigration
        ? new MigrationCommandFaultInterceptor(this)
        : null;

    private sealed class MigrationCommandFaultInterceptor(TestingSqliteStartupFaultInjector owner) : DbCommandInterceptor
    {
        private int _triggered;

        public override async ValueTask<int> NonQueryExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            int result,
            CancellationToken cancellationToken = default)
        {
            if (IsMigrationMutation(command.CommandText) && Interlocked.Exchange(ref _triggered, 1) == 0)
                await owner.ReachAsync(SqliteStartupFaultPoint.DuringMigration, cancellationToken);
            return result;
        }

        private static bool IsMigrationMutation(string commandText) =>
            commandText.Contains("ALTER TABLE", StringComparison.OrdinalIgnoreCase) ||
            commandText.Contains("CREATE TABLE", StringComparison.OrdinalIgnoreCase) ||
            commandText.Contains("DROP TABLE", StringComparison.OrdinalIgnoreCase);
    }
}
