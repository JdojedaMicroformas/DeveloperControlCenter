import type { Component, Environment, Project, Release, Repository } from '../deployments/api'

const base = '/api/sql-scripts'
const executionBase = '/api/sql-script-executions'

export type SqlScriptSourceState = 'Current' | 'Modified' | 'Missing' | 'Unavailable'
export type SqlExecutionState = 'Planned' | 'Started' | 'Succeeded' | 'Failed' | 'Cancelled' | 'Skipped' | 'NotApplicable'
export type SqlScript = {
  id: string; projectId: string; projectComponentId?: string | null; scriptKey: string; name: string; isActive: boolean
  repositoryId: string; repositoryPath: string; relativePath: string; sourceState: SqlScriptSourceState
  currentRevisionId?: string | null; currentSha256?: string | null; lastScannedAtUtc?: string | null; lastScanMessage?: string | null
}
export type SqlScriptRevision = { id: string; sqlScriptId: string; sha256: string; byteLength: number; encodingName: string; sourcePathSnapshot: string; recordedAtUtc: string }
export type SqlScriptScan = { script: SqlScript; revisionAdded: boolean; sha256?: string | null }
export type ReleaseSqlScript = { id: string; releaseId: string; sqlScriptId: string; revisionId: string; projectComponentId?: string | null; scriptName: string; relativePath: string; sha256: string; order: number; prerequisiteIds: string[] }
export type SqlExecutionEvent = { id: string; state: SqlExecutionState; actor: string; justification?: string | null; declaredAtUtc: string; capturedAtUtc: string }
export type SqlEvidence = { id: string; kind: string; label: string; value?: string | null; repositoryId?: string | null; relativePath?: string | null; addedBy: string; declaredAtUtc: string; capturedAtUtc: string }
export type SqlExecution = { id: string; releaseSqlScriptId: string; environmentId: string; environmentName: string; scriptName: string; sha256: string; actor: string; sequence: number; capturedAtUtc: string; state: SqlExecutionState; events: SqlExecutionEvent[]; evidence: SqlEvidence[] }
export type SqlEnvironmentRow = { releaseSqlScriptId: string; sqlScriptId: string; revisionId: string; scriptName: string; sha256: string; order: number; environmentId: string; environmentName: string; latestState?: SqlExecutionState | null; lastDeclaredAtUtc?: string | null; lastCapturedAtUtc?: string | null; isPending: boolean; isUncertain: boolean; dependenciesSatisfied: boolean; blockingReason?: string | null }

async function request<T>(path: string, init?: RequestInit): Promise<T> {
  const response = await fetch(path, { ...init, headers: { 'Content-Type': 'application/json', ...init?.headers } })
  if (!response.ok) {
    let detail = `${response.status} ${response.statusText}`
    try { detail = (await response.json()).message ?? detail } catch { /* status text is enough */ }
    throw new Error(detail)
  }
  if (response.status === 204) return undefined as T
  return response.json() as Promise<T>
}
const post = (body: unknown): RequestInit => ({ method: 'POST', body: JSON.stringify(body) })
const idempotency = () => crypto.randomUUID()

export const sqlScriptsApi = {
  projects: () => request<Project[]>('/api/projects'),
  components: (projectId: string) => request<Component[]>(`/api/deployments/components?projectId=${projectId}`),
  repositories: () => request<Repository[]>('/api/repositories'),
  environments: (projectId: string) => request<Environment[]>(`/api/deployments/environments?projectId=${projectId}`),
  releases: (projectId: string) => request<Release[]>(`/api/deployments/releases?projectId=${projectId}`),
  search: (projectId: string, text: string) => {
    const query = new URLSearchParams({ projectId, search: text })
    return request<SqlScript[]>(`${base}?${query}`)
  },
  register: (data: { projectId: string; projectComponentId?: string | null; repositoryId: string; relativePath: string; scriptKey: string; name: string }) =>
    request<SqlScript>(base, post({ ...data, idempotencyKey: idempotency() })),
  scan: (id: string) => request<SqlScriptScan>(`${base}/${id}/scan`, post({})),
  revisions: (id: string) => request<SqlScriptRevision[]>(`${base}/${id}/revisions`),
  include: (releaseId: string, data: { sqlScriptId: string; revisionId: string; projectComponentId?: string | null; order: number }) =>
    request<ReleaseSqlScript>(`/api/deployments/releases/${releaseId}/sql-scripts`, post({ ...data, idempotencyKey: idempotency() })),
  releaseScripts: (releaseId: string) => request<ReleaseSqlScript[]>(`/api/deployments/releases/${releaseId}/sql-scripts`),
  addDependency: (releaseId: string, inclusionId: string, prerequisiteReleaseSqlScriptId: string) =>
    request<ReleaseSqlScript>(`/api/deployments/releases/${releaseId}/sql-scripts/${inclusionId}/dependencies`, post({ prerequisiteReleaseSqlScriptId, idempotencyKey: idempotency() })),
  status: (releaseId: string, environmentId: string) => request<SqlEnvironmentRow[]>(`${base}/environment-status?releaseId=${releaseId}&environmentId=${environmentId}`),
  history: (projectId: string, environmentId?: string) => {
    const query = new URLSearchParams({ projectId })
    if (environmentId) query.set('environmentId', environmentId)
    return request<SqlExecution[]>(`${executionBase}?${query}`)
  },
  createExecution: (releaseSqlScriptId: string, environmentId: string) => request<SqlExecution>(executionBase, post({ releaseSqlScriptId, environmentId, actor: 'User', declaredAtUtc: new Date().toISOString(), idempotencyKey: idempotency() })),
  addEvent: (executionId: string, state: SqlExecutionState, justification: string) => request<SqlExecutionEvent>(`${executionBase}/${executionId}/events`, post({ state, actor: 'User', declaredAtUtc: new Date().toISOString(), justification: justification || null, idempotencyKey: idempotency() })),
  addEvidence: (executionId: string, label: string, value: string) => request<SqlEvidence>(`${executionBase}/${executionId}/evidence`, post({ kind: 'Text', label, value, addedBy: 'User', declaredAtUtc: new Date().toISOString(), idempotencyKey: idempotency() })),
}
