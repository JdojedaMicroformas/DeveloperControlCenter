const api = '/api'

export type Coverage = { sourceCode: string; state: string; lastSuccessfulSyncAtUtc?: string | null; lastObservedAtUtc?: string | null; safeMessage?: string | null }
export type Summary = { projectId: string; projectName: string; activeAlerts: number; criticalAlerts: number; openJiraIssues: number; stalledJiraIssues: number; openPullRequests: number; failedCiChecks: number; openWorkSessions: number; recentCheckpoints: number; activeReleases: number; pendingDeployments: number; failedDeployments: number; pendingSqlScripts: number; failedSqlScripts: number; lastEvaluatedAtUtc?: string | null; coverage: Coverage[] }
export type AlertEvent = { id: string; kind: string; actor: string; reason?: string | null; occurredAtUtc: string }
export type AlertItem = { id: string; projectId?: string | null; ruleCode: string; ruleName: string; sourceKey: string; scopeKey: string; sourceKind: string; state: string; severity: string; title: string; description: string; firstDetectedAtUtc: string; lastDetectedAtUtc: string; acknowledgedAtUtc?: string | null; acknowledgedBy?: string | null; resolvedAtUtc?: string | null; isSuppressed: boolean; suppressionExpiresAtUtc?: string | null; events: AlertEvent[] }
export type AlertPage = { items: AlertItem[]; page: number; pageSize: number; totalCount: number }
export type Rule = { id: string; code: string; name: string; description: string; isEnabled: boolean; revision: number; severity: string; thresholdMinutes: number; gracePeriodMinutes: number; parametersJson: string }
export type RolloutEnvironment = { id: string; name: string; code: string; isActive: boolean }
export type RolloutComponent = { id: string; componentName: string; sourceCommitSha?: string | null; artifactVersion?: string | null }
export type RolloutRelease = { id: string; name: string; status: string; components: RolloutComponent[] }
export type RolloutPolicy = { id: string; releaseId: string; environmentId: string; environmentName: string; targetAtUtc: string; gracePeriodMinutes: number; requiredReleaseComponentIds: string[]; compareAgainstEnvironmentId?: string | null; compareAgainstEnvironmentName?: string | null; requireArtifactEquality: boolean; isActive: boolean; notes?: string | null }
export type LocalRepositorySignal = {
  id: string
  projectId?: string | null
  projectName?: string | null
  path: string
  remoteUrl?: string | null
  remotes?: { name: string; url: string }[]
  currentBranch?: string | null
  lastCommitSha?: string | null
  lastCommitMessage?: string | null
  status: string
  isAccessible: boolean
  technologies?: string[]
}
export type ProjectDashboard = { projectId: string; projectName: string; asOfUtc: string; coverage: Coverage[]; sections: { code: string; title: string; itemCount: number; alertCount: number; hasData: boolean; emptyState?: string | null; latestUpdatedAtUtc?: string | null }[]; activeAlerts: AlertItem[]; latestEvaluation?: { status: string; isFullReconciliation: boolean; startedAtUtc: string; completedAtUtc?: string | null; triggeredCount: number; clearedCount: number; unknownCount: number; notApplicableCount: number; safeError?: string | null } | null }
async function request<T>(path: string, init?: RequestInit): Promise<T> { const response = await fetch(`${api}${path}`, { ...init, headers: { 'Content-Type': 'application/json', ...init?.headers } }); if (!response.ok) { const body = await response.json().catch(() => null) as { message?: string } | null; throw new Error(body?.message ?? `Request failed (${response.status})`) } return response.status === 204 ? undefined as T : response.json() as Promise<T> }
export const alertsApi = {
  summaries: () => request<Summary[]>('/dashboard/projects'),
  repositories: () => request<LocalRepositorySignal[]>('/repositories'),
  openRepository: (id: string, target: 'explorer' | 'vscode' | 'terminal' = 'explorer') =>
    request<void>(`/repositories/${id}/open?target=${encodeURIComponent(target)}`, { method: 'POST' }),
  dashboard: (id: string) => request<ProjectDashboard>(`/dashboard/projects/${id}`),
  list: (state = '', page = 1) => request<AlertPage>(`/alerts?page=${page}&pageSize=50${state ? `&state=${state}` : ''}`),
  detail: (id: string) => request<AlertItem>(`/alerts/${id}`),
  rules: (projectId?: string) => request<Rule[]>(`/alert-rules${projectId ? `?projectId=${projectId}` : ''}`),
  acknowledge: (id: string, actor: string, note: string) => request<AlertItem>(`/alerts/${id}/acknowledgement`, { method: 'POST', body: JSON.stringify({ actor, note: note || null, idempotencyKey: crypto.randomUUID() }) }),
  suppress: (id: string, actor: string, reason: string, expiresAtUtc: string | null) => request<AlertItem>(`/alerts/${id}/suppression`, { method: 'POST', body: JSON.stringify({ actor, reason, expiresAtUtc, idempotencyKey: crypto.randomUUID() }) }),
  resolve: (id: string, actor: string, reason: string) => request<AlertItem>(`/alerts/${id}/resolution`, { method: 'POST', body: JSON.stringify({ actor, reason, idempotencyKey: crypto.randomUUID() }) }),
  evaluate: (fullReconciliation: boolean) => request('/alerts/evaluate?fullReconciliation=' + fullReconciliation, { method: 'POST' }),
  updateRule: (rule: Rule) => request<Rule>(`/alert-rules/${rule.code}`, { method: 'PUT', body: JSON.stringify({ isEnabled: rule.isEnabled, severity: rule.severity, thresholdMinutes: rule.thresholdMinutes, gracePeriodMinutes: rule.gracePeriodMinutes, parametersJson: rule.parametersJson, changedBy: 'Local user', idempotencyKey: crypto.randomUUID() }) }),
  environments: (projectId: string) => request<RolloutEnvironment[]>(`/deployments/environments?projectId=${projectId}`),
  releases: (projectId: string) => request<RolloutRelease[]>(`/deployments/releases?projectId=${projectId}`),
  policies: (projectId: string) => request<RolloutPolicy[]>(`/alert-rollout-policies?projectId=${projectId}`),
  savePolicy: (policy: { releaseId: string; environmentId: string; targetAtUtc: string; gracePeriodMinutes: number; requiredReleaseComponentIds: string[]; compareAgainstEnvironmentId: string | null; requireArtifactEquality: boolean; isActive: boolean; notes: string }) => request<RolloutPolicy>('/alert-rollout-policies', { method: 'POST', body: JSON.stringify(policy) }),
  deactivatePolicy: (id: string, reason: string) => request<void>(`/alert-rollout-policies/${id}?actor=Local%20user&reason=${encodeURIComponent(reason)}&idempotencyKey=${crypto.randomUUID()}`, { method: 'DELETE' }),
}
