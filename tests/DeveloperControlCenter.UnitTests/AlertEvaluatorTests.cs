using DeveloperControlCenter.Application.Alerts;
using DeveloperControlCenter.Domain;

namespace DeveloperControlCenter.UnitTests;

public sealed class AlertEvaluatorTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 19, 12, 0, 0, TimeSpan.Zero);
    private static readonly AlertRuleRevision Rule = new()
    {
        AlertRuleId = Guid.NewGuid(), Revision = 1, Severity = AlertSeverity.High, ThresholdMinutes = 60,
        GracePeriodMinutes = 30, ParametersJson = "{}", ChangedBy = "test", IdempotencyKey = "test",
        PayloadHash = new string('A', 64)
    };

    [Fact]
    public void Inapplicable_condition_is_not_applicable()
        => Assert.Equal(AlertEvaluationOutcome.NotApplicable, AlertEvaluator.Evaluate(Observation("ci-failed", false, true, "failed"), Rule, Now));

    [Fact]
    public void Incomplete_or_unknown_cache_never_clears()
    {
        Assert.Equal(AlertEvaluationOutcome.Unknown, AlertEvaluator.Evaluate(Observation("ci-failed", true, false, "succeeded"), Rule, Now));
        Assert.Equal(AlertEvaluationOutcome.Unknown, AlertEvaluator.Evaluate(Observation("ci-failed", true, true, "unknown"), Rule, Now));
    }

    [Fact]
    public void Failed_ci_is_triggered_and_current_success_clears()
    {
        Assert.Equal(AlertEvaluationOutcome.Triggered, AlertEvaluator.Evaluate(Observation("ci-failed", true, true, "failed"), Rule, Now));
        Assert.Equal(AlertEvaluationOutcome.Cleared, AlertEvaluator.Evaluate(Observation("ci-failed", true, true, "succeeded"), Rule, Now));
    }

    [Fact]
    public void Time_dependent_rule_triggers_at_exact_injected_boundary()
    {
        var jira = Observation("jira-inactive", true, true, "open") with { RelevantAtUtc = Now.AddMinutes(-60) };
        Assert.Equal(AlertEvaluationOutcome.Triggered, AlertEvaluator.Evaluate(jira, Rule, Now));
        Assert.Equal(AlertEvaluationOutcome.Cleared, AlertEvaluator.Evaluate(jira with { RelevantAtUtc = Now.AddMinutes(-59) }, Rule, Now));
    }

    [Theory]
    [InlineData("offline", AlertEvaluationOutcome.Triggered)]
    [InlineData("connected", AlertEvaluationOutcome.Cleared)]
    [InlineData("stale", AlertEvaluationOutcome.Triggered)]
    [InlineData("unrecognized", AlertEvaluationOutcome.Unknown)]
    public void Connector_coverage_has_explicit_outcome(string state, AlertEvaluationOutcome expected)
    {
        var lastSync = state == "connected" ? Now.AddMinutes(-30) : Now.AddHours(-2);
        var condition = Observation("connector-stale", true, true, state) with { RelevantAtUtc = lastSync };
        Assert.Equal(expected, AlertEvaluator.Evaluate(condition, Rule, Now));
    }

    [Fact]
    public void A_justified_skipped_sql_candidate_is_not_alertable()
        => Assert.Equal(AlertEvaluationOutcome.NotApplicable, AlertEvaluator.Evaluate(Observation("sql-pending", false, true, "skipped"), Rule, Now));

    [Fact]
    public void Connector_freshness_uses_the_configured_threshold()
    {
        var condition = Observation("connector-stale", true, true, "connected") with { RelevantAtUtc = Now.AddMinutes(-61) };
        Assert.Equal(AlertEvaluationOutcome.Triggered, AlertEvaluator.Evaluate(condition, Rule, Now));
        var longerThreshold = new AlertRuleRevision { AlertRuleId = Rule.AlertRuleId, Revision = Rule.Revision, Severity = Rule.Severity,
            ThresholdMinutes = 120, GracePeriodMinutes = Rule.GracePeriodMinutes, ParametersJson = Rule.ParametersJson,
            ChangedBy = Rule.ChangedBy, IdempotencyKey = Rule.IdempotencyKey, PayloadHash = Rule.PayloadHash };
        Assert.Equal(AlertEvaluationOutcome.Cleared, AlertEvaluator.Evaluate(condition, longerThreshold, Now));
    }

    [Theory]
    [InlineData("mismatch", AlertEvaluationOutcome.Triggered)]
    [InlineData("match", AlertEvaluationOutcome.Cleared)]
    public void Environment_equality_is_evaluated_only_from_explicit_observations(string state, AlertEvaluationOutcome expected)
        => Assert.Equal(expected, AlertEvaluator.Evaluate(Observation("environment-mismatch", true, true, state), Rule, Now));

    [Fact]
    public void Missing_environment_evidence_is_unknown()
        => Assert.Equal(AlertEvaluationOutcome.Unknown, AlertEvaluator.Evaluate(Observation("environment-mismatch", true, false, "unknown"), Rule, Now));

    private static AlertConditionObservation Observation(string code, bool applicable, bool complete, string? state) =>
        new(code, Guid.NewGuid(), AlertSourceKind.GitHubCheck, "source", "scope", "title", "description", applicable,
            complete, state, Now.AddHours(-2), ["done", "closed"], Now);
}
