export type AuthMode = 'PersonalApiTokenBasic' | 'ScopedUserApiTokenBasic' | 'ScopedServiceAccountBearer'
export type JiraConnection = { id: string; name: string; siteUrl: string; authenticationMode: AuthMode; cloudId: string | null; accountEmail: string | null; accountId: string | null; displayName: string | null; state: string; lastError: string | null; lastTestedAtUtc: string | null; lastSuccessfulSyncAtUtc: string | null; lastFullSyncAtUtc: string | null }
export type JiraProject = { id: string; jiraInstanceId: string; externalProjectId: string; projectKey: string; name: string; isLinkedToLocalProject: boolean }
export type JiraIssue = { id: string; jiraInstanceId: string; externalIssueId: string; issueKey: string; summary: string; descriptionText: string | null; statusName: string | null; issueTypeName: string | null; projectKey: string | null; projectName: string | null; assigneeDisplayName: string | null; reporterDisplayName: string | null; jiraUpdatedAtUtc: string | null; syncedAtUtc: string; isStale: boolean; projectIds: string[]; repositoryIds: string[]; workSessionIds: string[] }
export type LocalProject = { id: string; name: string }
export type LocalRepository = { id: string; projectId: string | null; path: string }
export type LocalSession = { id: string; title: string; projectNameSnapshot: string }

async function request<T>(url: string, init?: RequestInit): Promise<T> {
  const response = await fetch(url, { ...init, headers: { 'Content-Type': 'application/json', ...init?.headers } })
  if (!response.ok) { const body = await response.json().catch(() => null) as { message?: string; title?: string; detail?: string } | null; throw new Error(body?.message ?? body?.detail ?? body?.title ?? httpMessage(response.status)) }
  if (response.status === 204) return undefined as T
  return response.json() as Promise<T>
}
function httpMessage(status: number) { return status === 401 ? 'Credenciales de Jira inválidas.' : status === 403 ? 'El token o el usuario no tiene permisos de lectura.' : status === 429 ? 'Jira limitó las solicitudes; espera antes de reintentar.' : status === 503 ? 'Jira no está disponible. Se conserva la caché local.' : status === 502 ? 'Se bloqueó una redirección inesperada de Atlassian.' : `Error de solicitud (${status}).` }

export const jiraApi = {
  connections: () => request<JiraConnection[]>('/api/jira/connections'),
  saveConnection: (body: { name: string; siteUrl: string; authenticationMode: AuthMode; cloudId: string | null; accountEmail: string | null; apiToken: string }) => request<JiraConnection>('/api/jira/connections', { method: 'POST', body: JSON.stringify(body) }),
  deleteConnection: (id: string) => request<void>(`/api/jira/connections/${id}`, { method: 'DELETE' }),
  test: (id: string) => request<JiraConnection>(`/api/jira/connections/${id}/test`, { method: 'POST' }),
  sync: (id: string, full: boolean) => request<{ issuesRead: number; projectsRead: number; isStale: boolean; message: string | null }>(`/api/jira/connections/${id}/sync?full=${full}`, { method: 'POST' }),
  projects: (projectId?: string) => request<JiraProject[]>(`/api/jira/projects${projectId ? `?projectId=${projectId}` : ''}`),
  linkProject: (projectId: string, jiraProjectId: string, remove = false) => request<JiraProject>('/api/jira/project-links', { method: 'PUT', body: JSON.stringify({ projectId, jiraProjectId, remove }) }),
  issues: (filter: { jiraInstanceId?: string; projectId?: string; repositoryId?: string; workSessionId?: string; search?: string; status?: string; includeStale: boolean }) => { const q = new URLSearchParams(); Object.entries(filter).forEach(([key, value]) => { if (value !== undefined && value !== '') q.set(key, String(value)) }); return request<JiraIssue[]>(`/api/jira/issues?${q}`) },
  issue: (id: string) => request<JiraIssue>(`/api/jira/issues/${id}`),
  importIssue: (instanceId: string, issueKey: string) => request<JiraIssue>(`/api/jira/connections/${instanceId}/issues/${encodeURIComponent(issueKey)}/cache`, { method: 'POST' }),
  linkIssue: (id: string, target: { projectId?: string; repositoryId?: string; workSessionId?: string }, remove = false) => request<JiraIssue>(`/api/jira/issues/${id}/links`, { method: 'PUT', body: JSON.stringify({ ...target, remove }) }),
  locals: async () => { const [projects, repositories, sessions] = await Promise.all([request<LocalProject[]>('/api/projects'), request<LocalRepository[]>('/api/repositories'), request<LocalSession[]>('/api/work-sessions')]); return { projects, repositories, sessions } },
}
