export type Project = { id: string; name: string }
export type Repository = { id: string; projectId: string | null; path: string }
export type Session = { id: string; projectId: string; projectNameSnapshot: string; title: string; status: string; startedAtUtc: string; updatedAtUtc: string; repositoryCount: number; checkpointCount: number }
export type CheckpointContent = { formatVersion: number; title: string; summary: string; contentMarkdown: string; decisions: { title: string; description: string; rationale: string | null }[]; pendingItems: { title: string; description: string; status: string; priority: string }[]; evidence: { kind: string; label: string; repositoryId: string | null; relativePath: string | null; value: string | null }[] }

async function request<T>(url: string, init?: RequestInit): Promise<T> {
  const response = await fetch(url, { ...init, headers: { 'Content-Type': 'application/json', ...init?.headers } })
  if (!response.ok) { const detail = await response.json().catch(() => null) as { message?: string; title?: string } | null; throw new Error(detail?.message ?? detail?.title ?? `Request failed (${response.status})`) }
  if (response.status === 204) return undefined as T
  if (response.headers.get('content-type')?.includes('text/markdown')) return await response.text() as T
  return response.json() as Promise<T>
}
export const workApi = {
  projects: () => request<Project[]>('/api/projects'),
  repositories: () => request<Repository[]>('/api/repositories'),
  sessions: (search: string, status: string) => request<Session[]>(`/api/work-sessions?${new URLSearchParams({ search, status })}`),
  detail: (id: string) => request<any>(`/api/work-sessions/${id}`),
  create: (body: { projectId: string; title: string; repositoryIds: string[]; idempotencyKey: string }) => request('/api/work-sessions', { method: 'POST', body: JSON.stringify(body) }),
  transition: (id: string, action: 'close' | 'abandon' | 'resume') => request(`/api/work-sessions/${id}/${action}`, { method: 'POST' }),
  checkpoint: (id: string, content: CheckpointContent, checkpointId?: string) => request(`/api/work-sessions/${id}/checkpoints${checkpointId ? `/${checkpointId}/revisions` : ''}`, { method: 'POST', body: JSON.stringify({ idempotencyKey: crypto.randomUUID(), content }) }),
  context: (id: string) => request<string>(`/api/work-sessions/${id}/context.md`),
}
