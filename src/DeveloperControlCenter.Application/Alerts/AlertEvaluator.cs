using DeveloperControlCenter.Domain;

namespace DeveloperControlCenter.Application.Alerts;

public static class AlertRuleCatalog
{
    public static IReadOnlyCollection<AlertRuleDefinition> Defaults { get; } =
    [
        new("jira-inactive", "Jira sin actividad", "Tarea abierta sin actualización durante el umbral.", 7200, 0, AlertSeverity.Medium, "{\"terminalStatuses\":[\"done\",\"closed\",\"resolved\"]}"),
        new("pr-inactive", "Pull request sin actividad", "Pull request abierto sin actividad reciente.", 4320, 0, AlertSeverity.Medium),
        new("ci-failed", "CI fallido", "El resultado vigente conocido de CI está fallido.", 0, 0, AlertSeverity.High),
        new("checkpoint-stale", "Checkpoint Codex desactualizado", "Una sesión abierta tiene un checkpoint antiguo.", 10080, 0, AlertSeverity.Low),
        new("release-partial", "Release parcial", "Faltan componentes requeridos en un rollout declarado.", 1440, 0, AlertSeverity.High),
        new("deployment-failed", "Despliegue fallido", "El último intento de despliegue terminó con fallo.", 0, 0, AlertSeverity.High),
        new("deployment-unverified", "Despliegue sin verificación", "Un despliegue exitoso no tiene verificación suficiente.", 0, 1440, AlertSeverity.Medium),
        new("sql-pending", "Script SQL pendiente", "Una revisión requerida aún no se declaró exitosa en el ambiente objetivo.", 2880, 0, AlertSeverity.Medium),
        new("sql-failed", "Script SQL fallido", "La revisión exacta de un script se declaró fallida.", 0, 0, AlertSeverity.High),
        new("environment-mismatch", "Diferencia entre ambientes", "Una política explícita requiere igualdad de artefactos.", 0, 0, AlertSeverity.Low),
        new("connector-stale", "Conector offline o caché desactualizada", "La conexión local indica desconexión o una sincronización vencida.", 1440, 0, AlertSeverity.Medium)
    ];
}

public static class AlertEvaluator
{
    public static AlertEvaluationOutcome Evaluate(AlertConditionObservation condition, AlertRuleRevision configuration,
        DateTimeOffset nowUtc)
    {
        if (!condition.IsApplicable) return AlertEvaluationOutcome.NotApplicable;
        if (!condition.HasCompleteData || string.Equals(condition.ObservedState, "unknown", StringComparison.OrdinalIgnoreCase))
            return AlertEvaluationOutcome.Unknown;

        var state = condition.ObservedState?.Trim();
        switch (condition.RuleCode)
        {
            case "jira-inactive":
                if (string.IsNullOrWhiteSpace(state)) return AlertEvaluationOutcome.Unknown;
                if (condition.TerminalStates.Contains(state, StringComparer.OrdinalIgnoreCase)) return AlertEvaluationOutcome.Cleared;
                return TimeThresholdOutcome(condition.RelevantAtUtc, configuration.ThresholdMinutes + condition.CandidateGraceMinutes, nowUtc);
            case "pr-inactive":
                if (string.IsNullOrWhiteSpace(state)) return AlertEvaluationOutcome.Unknown;
                return state.Equals("open", StringComparison.OrdinalIgnoreCase)
                    ? TimeThresholdOutcome(condition.RelevantAtUtc, configuration.ThresholdMinutes + condition.CandidateGraceMinutes, nowUtc)
                    : AlertEvaluationOutcome.Cleared;
            case "checkpoint-stale":
                if (string.IsNullOrWhiteSpace(state)) return AlertEvaluationOutcome.Unknown;
                return state.Equals("open", StringComparison.OrdinalIgnoreCase)
                    ? TimeThresholdOutcome(condition.RelevantAtUtc, configuration.ThresholdMinutes + condition.CandidateGraceMinutes, nowUtc)
                    : AlertEvaluationOutcome.Cleared;
            case "deployment-unverified":
                if (string.IsNullOrWhiteSpace(state)) return AlertEvaluationOutcome.Unknown;
                if (state.Equals("verified", StringComparison.OrdinalIgnoreCase)) return AlertEvaluationOutcome.Cleared;
                if (!state.Equals("unverified", StringComparison.OrdinalIgnoreCase)) return AlertEvaluationOutcome.NotApplicable;
                return TimeThresholdOutcome(condition.RelevantAtUtc, configuration.GracePeriodMinutes + condition.CandidateGraceMinutes, nowUtc);
            case "connector-stale":
                if (string.IsNullOrWhiteSpace(state)) return AlertEvaluationOutcome.Unknown;
                if (state.Equals("offline", StringComparison.OrdinalIgnoreCase) || state.Equals("error", StringComparison.OrdinalIgnoreCase) ||
                    state.Equals("invalidcredentials", StringComparison.OrdinalIgnoreCase) || state.Equals("insufficientpermissions", StringComparison.OrdinalIgnoreCase) ||
                    state.Equals("ratelimited", StringComparison.OrdinalIgnoreCase)) return AlertEvaluationOutcome.Triggered;
                if (state.Equals("stale", StringComparison.OrdinalIgnoreCase) || state.Equals("connected", StringComparison.OrdinalIgnoreCase))
                return TimeThresholdOutcome(condition.RelevantAtUtc, configuration.ThresholdMinutes + condition.CandidateGraceMinutes, nowUtc);
                if (state.Equals("fresh", StringComparison.OrdinalIgnoreCase)) return AlertEvaluationOutcome.Cleared;
                return AlertEvaluationOutcome.Unknown;
            case "ci-failed":
                return StateEquals(state, "failed", "succeeded", "success", "pending", "in_progress", "queued");
            case "release-partial":
            case "sql-pending":
                if (state?.Equals("pending", StringComparison.OrdinalIgnoreCase) == true)
                    return TimeThresholdOutcome(condition.RelevantAtUtc, configuration.ThresholdMinutes + condition.CandidateGraceMinutes, nowUtc);
                return StateEquals(state, "pending", "succeeded", "complete", "skipped", "notapplicable");
            case "deployment-failed":
            case "sql-failed":
                return StateEquals(state, "failed", "succeeded", "complete", "planned", "started", "cancelled", "skipped", "notapplicable");
            case "environment-mismatch":
                return StateEquals(state, "mismatch", "match", "equal");
            default:
                return AlertEvaluationOutcome.NotApplicable;
        }
    }

    private static AlertEvaluationOutcome TimeThresholdOutcome(DateTimeOffset? relevantAtUtc, int thresholdMinutes, DateTimeOffset nowUtc)
    {
        if (relevantAtUtc is null) return AlertEvaluationOutcome.Unknown;
        return nowUtc.ToUniversalTime() >= relevantAtUtc.Value.ToUniversalTime().AddMinutes(Math.Max(0, thresholdMinutes))
            ? AlertEvaluationOutcome.Triggered
            : AlertEvaluationOutcome.Cleared;
    }

    private static AlertEvaluationOutcome StateEquals(string? state, string triggeringState, params string[] knownNonTriggeringStates)
    {
        if (string.IsNullOrWhiteSpace(state)) return AlertEvaluationOutcome.Unknown;
        if (state.Equals(triggeringState, StringComparison.OrdinalIgnoreCase)) return AlertEvaluationOutcome.Triggered;
        return knownNonTriggeringStates.Contains(state, StringComparer.OrdinalIgnoreCase)
            ? AlertEvaluationOutcome.Cleared
            : AlertEvaluationOutcome.Unknown;
    }
}
