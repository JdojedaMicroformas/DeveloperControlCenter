export type Installation = { id: string; name: string; appId: number; installationId: number; accountLogin: string | null; state: string; lastError: string | null; lastTestedAtUtc: string | null; lastSuccessfulSyncAtUtc: string | null; rateLimitResetAtUtc: string | null; repositoryCount: number }
export type Item = { kind: string; externalKey: string; title: string | null; state: string | null; sha: string | null; branch: string | null; url: string | null; updatedAtUtc: string | null; isStale: boolean }
export type Repository = { gitHubId: number; ownerLogin: string; name: string; fullName: string; isPrivate: boolean; defaultBranch: string | null; syncedAtUtc: string; isStale: boolean; localRepositoryIds: string[]; items: Item[] }
export type LocalRepository = { id: string; path: string; remoteUrl: string | null; projectName: string | null }
export type JiraAssociation = { id: number; jiraIssueId: string; jiraKey: string; state: 'Suggested' | 'Confirmed' | 'Dismissed'; evidence: string; jiraIssue?: { summary: string } }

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
  repositories: (filters: { search?: string; localRepositoryId?: string }) => { const query = new URLSearchParams(); Object.entries(filters).forEach(([k, v]) => { if (v) query.set(k, v) }); return request<Repository[]>(`/api/github/repositories?${query}`) },
  locals: () => request<LocalRepository[]>('/api/repositories'),
  link: (githubId: number, localId: string, remove = false) => request<void>(`/api/github/repositories/${githubId}/local-links/${localId}?remove=${remove}`, { method: 'PUT' }),
  jiraLinks: (githubId: number) => request<JiraAssociation[]>(`/api/github/repositories/${githubId}/jira-associations`),
  setJira: (githubId: number, jiraIssueId: string, state: JiraAssociation['state']) => request<void>(`/api/github/repositories/${githubId}/jira-associations`, { method: 'PUT', body: JSON.stringify({ jiraIssueId, state }) }),
}
