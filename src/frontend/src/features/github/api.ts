export type Installation = { id: string; name: string; appId: number; installationId: number; accountLogin: string | null; state: string; lastError: string | null; lastTestedAtUtc: string | null; lastSuccessfulSyncAtUtc: string | null; rateLimitResetAtUtc: string | null; repositoryCount: number }
export type Item = { kind: string; externalKey: string; title: string | null; state: string | null; sha: string | null; branch: string | null; url: string | null; updatedAtUtc: string | null; isStale: boolean }
export type Repository = { gitHubId: number; ownerLogin: string; name: string; fullName: string; isPrivate: boolean; defaultBranch: string | null; syncedAtUtc: string; lastSuccessfulSyncAtUtc: string | null; isStale: boolean; localRepositoryIds: string[]; items: Item[] }
export type CatalogRepository = { gitHubId: number; ownerLogin: string; name: string; fullName: string; isPrivate: boolean; isArchived: boolean; isAvailableInInstallation: boolean; isMonitored: boolean; defaultBranch: string | null; htmlUrl: string | null; remoteCreatedAtUtc: string | null; remoteUpdatedAtUtc: string | null; remotePushedAtUtc: string | null; lastDiscoveredAtUtc: string | null; lastSuccessfulSyncAtUtc: string | null; isStale: boolean; lastError: string | null; itemCount: number; localRepositoryIds: string[]; linkedProjectIds: string[]; linkedProjectNames: string[] }
export type RepositoryCatalogPage = { items: CatalogRepository[]; page: number; pageSize: number; totalCount: number; summary: { available: number; monitored: number; linked: number; stale: number; archived: number; unavailable: number } }
export type Project = { id: string; name: string }
export type ProjectLocalRepository = { id: string; path: string; isLinked: boolean; componentName: string | null }
export type LocalRepository = { id: string; path: string; remoteUrl: string | null; projectName: string | null }
export type JiraAssociation = { id: number; jiraIssueId: string; jiraKey: string; state: 'Suggested' | 'Confirmed' | 'Dismissed'; evidence: string; jiraIssue?: { summary: string } }
export type SyncRun = { id: string; installationId: string; correlationId: string; mode: string; targetRepositoryIds: number[]; startedAtUtc: string; completedAtUtc: string | null; durationMilliseconds: number | null; state: string; repositoriesDiscovered: number; repositoriesPending: number; repositoriesInProgress: number; repositoriesSucceeded: number; repositoriesFailed: number; repositoriesSkipped: number; repositoriesCancelled: number; lastProgressAtUtc: string | null; rateLimitResetAtUtc: string | null; currentRepositoryId: number | null; currentOperation: string | null; itemsProcessed: number; httpRequestCount: number; safeMessage: string | null }
export type SyncOperation = { id: number; gitHubRepositoryId: number | null; repositoryName: string | null; operation: string; httpMethod: string; requestCount: number; retryCount: number; durationMilliseconds: number; result: string; httpStatusCode: number | null; errorCategory: string | null; safeMessage: string | null; gitHubRequestId: string | null; rateLimitLimit: number | null; rateLimitRemaining: number | null; rateLimitResetAtUtc: string | null; rateLimitUsed: number | null; rateLimitResource: string | null; retryAfterSeconds: number | null }
export type SyncOperationPage = { items: SyncOperation[]; page: number; pageSize: number; totalCount: number }
export type SyncSummary = { installationId: string; runs: number; partialRuns: number; failedRuns: number; repositoriesFailed: number; httpRequests: number; errorsByCategory: Record<string, number> }
export type SyncStatus = { installationId: string; connectionState: string; lastConnectionCheckAtUtc: string | null; latestGlobalSyncState: string | null; lastGlobalSyncAttemptAtUtc: string | null; lastGlobalSyncSuccessAtUtc: string | null; latestSelectiveRecoveryState: string | null; lastSelectiveRecoveryAtUtc: string | null; staleRepositoryCount: number; isRunning: boolean; rateLimitResetAtUtc: string | null }
export type RecoveryResult = { installationId: string; runId: string; state: string; repositoriesRequested: number; repositoriesSucceeded: number; repositoriesFailed: number; itemsProcessed: number; hasStaleRepositories: boolean; completedAtUtc: string; message: string | null }
export type SyncJob = { jobId: string; installationId: string; runId: string | null; mode: string; state: string; requestedAtUtc: string; startedAtUtc: string | null; completedAtUtc: string | null; result: RecoveryResult | null; message: string | null; repositoriesDiscovered: number; repositoriesPending: number; repositoriesInProgress: number; repositoriesSucceeded: number; repositoriesFailed: number; repositoriesSkipped: number; repositoriesCancelled: number; httpRequestCount: number; itemsProcessed: number; lastProgressAtUtc: string | null; rateLimitResetAtUtc: string | null; currentRepositoryId: number | null; currentOperation: string | null; failureKind: string | null }
export type SyncJobStatus = { job: SyncJob; progress: SyncRun | null }

async function request<T>(url: string, init?: RequestInit): Promise<T> {
  const response = await fetch(url, { ...init, headers: { 'Content-Type': 'application/json', ...init?.headers } })
  if (!response.ok) { const body = await response.json().catch(() => null) as { title?: string; detail?: string; message?: string } | null; throw new Error(body?.message ?? body?.detail ?? body?.title ?? `Request failed (${response.status})`) }
  if (response.status === 204) return undefined as T
  return response.json() as Promise<T>
}

const idempotencyHeaders = () => ({ 'Idempotency-Key': crypto.randomUUID() })

export const githubApi = {
  installations: () => request<Installation[]>('/api/github/installations'),
  save: (body: { name: string; appId: number; installationId: number; privateKeyPem: string }) => request<Installation>('/api/github/installations', { method: 'POST', body: JSON.stringify(body) }),
  remove: (id: string) => request<void>(`/api/github/installations/${id}`, { method: 'DELETE' }),
  test: (id: string) => request<Installation>(`/api/github/installations/${id}/test`, { method: 'POST' }),
  sync: (id: string) => request<{ repositories: number; items: number; isStale: boolean; message: string | null }>(`/api/github/installations/${id}/sync`, { method: 'POST' }),
  startSync: (id: string, mode: string, repositoryIds?: number[]) => request<SyncJob>(`/api/github/installations/${id}/sync-jobs/${mode}`, { method: 'POST', headers: idempotencyHeaders(), body: JSON.stringify({ gitHubRepositoryIds: repositoryIds ?? [] }) }),
  startProjectSync: (id: string, projectId: string) => request<SyncJob>(`/api/github/installations/${id}/projects/${projectId}/sync-jobs`, { method: 'POST', headers: idempotencyHeaders() }),
  retrySyncJob: (jobId: string) => request<SyncJob>(`/api/github/sync-jobs/${jobId}/retry`, { method: 'POST', headers: idempotencyHeaders() }),
  syncJob: (jobId: string) => request<SyncJobStatus>(`/api/github/sync-jobs/${jobId}`),
  activeSyncJob: (id: string) => request<SyncJobStatus | undefined>(`/api/github/installations/${id}/sync-jobs/active`),
  latestSyncJob: (id: string) => request<SyncJobStatus | undefined>(`/api/github/installations/${id}/sync-jobs/latest`),
  cancelSyncJob: (jobId: string) => request<void>(`/api/github/sync-jobs/${jobId}/cancel`, { method: 'POST' }),
  discover: (id: string) => request<{ installationId: string; runId: string; state: string; repositoriesAvailable: number; repositoriesUnavailable: number; completedAtUtc: string; message: string | null }>(`/api/github/installations/${id}/discover`, { method: 'POST', headers: idempotencyHeaders() }),
  syncMonitored: (id: string) => request<RecoveryResult>(`/api/github/installations/${id}/sync-monitored`, { method: 'POST', headers: idempotencyHeaders() }),
  syncSelected: (id: string, gitHubRepositoryIds: number[]) => request<RecoveryResult>(`/api/github/installations/${id}/sync-selected`, { method: 'POST', headers: idempotencyHeaders(), body: JSON.stringify({ gitHubRepositoryIds }) }),
  syncProject: (id: string, projectId: string) => request<RecoveryResult>(`/api/github/installations/${id}/projects/${projectId}/sync`, { method: 'POST', headers: idempotencyHeaders() }),
  catalog: (id: string, filters: { search?: string; isPrivate?: boolean; isMonitored?: boolean; projectId?: string; isStale?: boolean; isArchived?: boolean; isAvailable?: boolean; page?: number; pageSize?: number }) => {
    const query = new URLSearchParams()
    Object.entries(filters).forEach(([key, value]) => { if (value !== undefined && value !== '') query.set(key, String(value)) })
    return request<RepositoryCatalogPage>(`/api/github/installations/${id}/repository-catalog?${query}`)
  },
  setMonitoring: (installationId: string, ids: number[], isMonitored: boolean) => request<void>(`/api/github/installations/${installationId}/repositories/monitoring`, { method: 'PUT', body: JSON.stringify({ gitHubRepositoryIds: ids, isMonitored }) }),
  projects: () => request<Project[]>('/api/projects'),
  projectRepositories: (projectId: string, githubId: number) => request<ProjectLocalRepository[]>(`/api/github/projects/${projectId}/repositories/${githubId}/local-repositories`),
  linkForInstallation: (installationId: string, githubId: number, localId: string, remove = false) => request<void>(`/api/github/installations/${installationId}/repositories/${githubId}/local-links/${localId}?remove=${remove}`, { method: 'PUT' }),
  syncStatus: (id: string) => request<SyncStatus>(`/api/github/installations/${id}/sync-status`),
  retryRepository: (installationId: string, repositoryId: number) => request<RecoveryResult>(`/api/github/installations/${installationId}/repositories/${repositoryId}/retry`, { method: 'POST' }),
  retryRepositories: (installationId: string, repositoryIds: number[]) => request<RecoveryResult>(`/api/github/installations/${installationId}/repositories/retry`, { method: 'POST', body: JSON.stringify({ gitHubRepositoryIds: repositoryIds }) }),
  retryStale: (installationId: string) => request<RecoveryResult>(`/api/github/installations/${installationId}/retry-stale`, { method: 'POST' }),
  syncRuns: (id: string, page = 1) => request<SyncRun[]>(`/api/github/installations/${id}/sync-runs?page=${page}&pageSize=20`),
  syncSummary: (id: string) => request<SyncSummary>(`/api/github/installations/${id}/sync-diagnostics/summary`),
  syncOperations: (runId: string, page = 1, category = '') => request<SyncOperationPage>(`/api/github/sync-runs/${runId}/operations?page=${page}&pageSize=50${category ? `&category=${encodeURIComponent(category)}` : ''}`),
  repositories: (filters: { search?: string; localRepositoryId?: string; installationId?: string; githubRepositoryId?: string }) => { const query = new URLSearchParams(); Object.entries(filters).forEach(([k, v]) => { if (v) query.set(k, v) }); return request<Repository[]>(`/api/github/repositories?${query}`) },
  locals: () => request<LocalRepository[]>('/api/repositories'),
  link: (githubId: number, localId: string, remove = false) => request<void>(`/api/github/repositories/${githubId}/local-links/${localId}?remove=${remove}`, { method: 'PUT' }),
  jiraLinks: (githubId: number) => request<JiraAssociation[]>(`/api/github/repositories/${githubId}/jira-associations`),
  setJira: (githubId: number, jiraIssueId: string, state: JiraAssociation['state']) => request<void>(`/api/github/repositories/${githubId}/jira-associations`, { method: 'PUT', body: JSON.stringify({ jiraIssueId, state }) }),
}
