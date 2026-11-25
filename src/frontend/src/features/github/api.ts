export type Installation = { id: string; name: string; appId: number; installationId: number; accountLogin: string | null; state: string; lastError: string | null; lastTestedAtUtc: string | null; lastSuccessfulSyncAtUtc: string | null; rateLimitResetAtUtc: string | null; repositoryCount: number }
export type Item = { kind: string; externalKey: string; title: string | null; state: string | null; sha: string | null; branch: string | null; url: string | null; updatedAtUtc: string | null; isStale: boolean }
export type Repository = { gitHubId: number; ownerLogin: string; name: string; fullName: string; isPrivate: boolean; defaultBranch: string | null; syncedAtUtc: string; lastSuccessfulSyncAtUtc: string | null; isStale: boolean; localRepositoryIds: string[]; items: Item[] }
export type LocalRepository = { id: string; path: string; remoteUrl: string | null; projectName: string | null }
export type JiraAssociation = { id: number; jiraIssueId: string; jiraKey: string; state: 'Suggested' | 'Confirmed' | 'Dismissed'; evidence: string; jiraIssue?: { summary: string } }
export type SyncRun = { id: string; installationId: string; correlationId: string; mode: string; targetRepositoryIds: number[]; startedAtUtc: string; completedAtUtc: string | null; durationMilliseconds: number | null; state: string; repositoriesDiscovered: number; repositoriesSucceeded: number; repositoriesFailed: number; itemsProcessed: number; httpRequestCount: number; safeMessage: string | null }
export type SyncOperation = { id: number; gitHubRepositoryId: number | null; repositoryName: string | null; operation: string; httpMethod: string; requestCount: number; retryCount: number; durationMilliseconds: number; result: string; httpStatusCode: number | null; errorCategory: string | null; safeMessage: string | null; gitHubRequestId: string | null; rateLimitLimit: number | null; rateLimitRemaining: number | null; rateLimitResetAtUtc: string | null; rateLimitUsed: number | null; rateLimitResource: string | null; retryAfterSeconds: number | null }
export type SyncOperationPage = { items: SyncOperation[]; page: number; pageSize: number; totalCount: number }
export type SyncSummary = { installationId: string; runs: number; partialRuns: number; failedRuns: number; repositoriesFailed: number; httpRequests: number; errorsByCategory: Record<string, number> }
export type SyncStatus = { installationId: string; connectionState: string; lastConnectionCheckAtUtc: string | null; latestGlobalSyncState: string | null; lastGlobalSyncAttemptAtUtc: string | null; lastGlobalSyncSuccessAtUtc: string | null; latestSelectiveRecoveryState: string | null; lastSelectiveRecoveryAtUtc: string | null; staleRepositoryCount: number; isRunning: boolean; rateLimitResetAtUtc: string | null }
export type RecoveryResult = { installationId: string; runId: string; state: string; repositoriesRequested: number; repositoriesSucceeded: number; repositoriesFailed: number; itemsProcessed: number; hasStaleRepositories: boolean; completedAtUtc: string; message: string | null }

async function request<T>(url: string, init?: RequestInit): Promise<T> {
  const response = await fetch(url, { ...init, headers: { 'Content-Type': 'application/json', ...init?.headers } })
  if (!response.ok) { const body = await response.json().catch(() => null) as { title?: string; detail?: string; message?: string } | null; throw new Error(body?.message ?? body?.detail ?? body?.title ?? `Request failed (${response.status})`) }
  if (response.status === 204) return undefined as T
  return response.json() as Promise<T>
}

export const githubApi = {
  installations: () => request<Installation[]>('/api/github/installations'),
  save: (body: { name: string; appId: number; installationId: number; privateKeyPem: string }) => request<Installation>('/api/github/installations', { method: 'POST', body: JSON.stringify(body) }),
  remove: (id: string) => request<void>(`/api/github/installations/${id}`, { method: 'DELETE' }),
  test: (id: string) => request<Installation>(`/api/github/installations/${id}/test`, { method: 'POST' }),
  sync: (id: string) => request<{ repositories: number; items: number; isStale: boolean; message: string | null }>(`/api/github/installations/${id}/sync`, { method: 'POST' }),
  syncStatus: (id: string) => request<SyncStatus>(`/api/github/installations/${id}/sync-status`),
  retryRepository: (installationId: string, repositoryId: number) => request<RecoveryResult>(`/api/github/installations/${installationId}/repositories/${repositoryId}/retry`, { method: 'POST' }),
  retryRepositories: (installationId: string, repositoryIds: number[]) => request<RecoveryResult>(`/api/github/installations/${installationId}/repositories/retry`, { method: 'POST', body: JSON.stringify({ gitHubRepositoryIds: repositoryIds }) }),
  retryStale: (installationId: string) => request<RecoveryResult>(`/api/github/installations/${installationId}/retry-stale`, { method: 'POST' }),
  syncRuns: (id: string, page = 1) => request<SyncRun[]>(`/api/github/installations/${id}/sync-runs?page=${page}&pageSize=20`),
  syncSummary: (id: string) => request<SyncSummary>(`/api/github/installations/${id}/sync-diagnostics/summary`),
  syncOperations: (runId: string, page = 1, category = '') => request<SyncOperationPage>(`/api/github/sync-runs/${runId}/operations?page=${page}&pageSize=50${category ? `&category=${encodeURIComponent(category)}` : ''}`),
  repositories: (filters: { search?: string; localRepositoryId?: string; installationId?: string }) => { const query = new URLSearchParams(); Object.entries(filters).forEach(([k, v]) => { if (v) query.set(k, v) }); return request<Repository[]>(`/api/github/repositories?${query}`) },
  locals: () => request<LocalRepository[]>('/api/repositories'),
  link: (githubId: number, localId: string, remove = false) => request<void>(`/api/github/repositories/${githubId}/local-links/${localId}?remove=${remove}`, { method: 'PUT' }),
  jiraLinks: (githubId: number) => request<JiraAssociation[]>(`/api/github/repositories/${githubId}/jira-associations`),
  setJira: (githubId: number, jiraIssueId: string, state: JiraAssociation['state']) => request<void>(`/api/github/repositories/${githubId}/jira-associations`, { method: 'PUT', body: JSON.stringify({ jiraIssueId, state }) }),
}
