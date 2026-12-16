export type Project = { id: string; name: string; description: string | null; createdAtUtc: string; repositoryCount: number }
export type ScanRoot = { id: string; name: string; path: string; maxDepth: number; maxDirectories: number; followLinks: boolean; isAccessible: boolean; lastScannedAtUtc: string | null; lastError: string | null }
export type Repository = {
  id: string; projectId: string | null; projectName: string | null; path: string; remoteUrl: string | null
  currentBranch: string | null; lastCommitSha: string | null; lastCommitMessage: string | null
  lastCommitAtUtc: string | null; status: string; kind: string; isAccessible: boolean
  lastScannedAtUtc: string | null; technologies: string[]; remotes?: { name: string; url: string; isFetch: boolean; isPush: boolean }[]
}
export type ScanJob = { id: string; rootId: string; status: string; repositoriesFound: number; issues: { path: string; message: string }[]; startedAtUtc: string; completedAtUtc: string | null }

async function request<T>(url: string, init?: RequestInit): Promise<T> {
  const response = await fetch(url, { ...init, headers: { 'Content-Type': 'application/json', ...init?.headers } })
  if (!response.ok) {
    const problem = await response.json().catch(() => null) as { message?: string; title?: string } | null
    throw new Error(problem?.message ?? problem?.title ?? `Request failed (${response.status})`)
  }
  if (response.status === 204) return undefined as T
  return response.json() as Promise<T>
}

export const inventoryApi = {
  projects: () => request<Project[]>('/api/projects'),
  createProject: (name: string, description: string | null = null) =>
    request<Project>('/api/projects', { method: 'POST', body: JSON.stringify({ name, description }) }),
  updateProject: (id: string, name: string, description: string | null) =>
    request<void>(`/api/projects/${id}`, { method: 'PUT', body: JSON.stringify({ name, description }) }),
  roots: () => request<ScanRoot[]>('/api/scan-roots'),
  createRoot: (body: { path: string; maxDepth: number; maxDirectories: number; followLinks: boolean }) => request<ScanRoot>('/api/scan-roots', { method: 'POST', body: JSON.stringify(body) }),
  updateRoot: (id: string, body: { maxDepth: number; maxDirectories: number; followLinks: boolean }) => request<void>(`/api/scan-roots/${id}`, { method: 'PUT', body: JSON.stringify(body) }),
  deleteRoot: (id: string) => request<void>(`/api/scan-roots/${id}`, { method: 'DELETE' }),
  repositories: (filters: { search?: string; projectId?: string; technology?: string; status?: string }) => {
    const query = new URLSearchParams()
    Object.entries(filters).forEach(([key, value]) => { if (value) query.set(key, value) })
    return request<Repository[]>(`/api/repositories?${query}`)
  },
  assign: (id: string, projectId: string | null) => request<void>(`/api/repositories/${id}/project`, { method: 'PUT', body: JSON.stringify({ projectId }) }),
  open: (id: string, target: 'explorer' | 'vscode' | 'terminal' = 'explorer') =>
    request<void>(`/api/repositories/${id}/open?target=${encodeURIComponent(target)}`, { method: 'POST' }),
  startScan: (rootId: string) => request<ScanJob>(`/api/scan-roots/${rootId}/scans`, { method: 'POST' }),
  scan: (id: string) => request<ScanJob>(`/api/scans/${id}`),
  cancelScan: (id: string) => request<{ status: string }>(`/api/scans/${id}`, { method: 'DELETE' }),
}
