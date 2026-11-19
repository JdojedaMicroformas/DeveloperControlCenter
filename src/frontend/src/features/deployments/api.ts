const base = '/api/deployments'
export type Project = { id: string; name: string }
export type Environment = { id: string; projectId: string; name: string; code: string; sortOrder: number; isActive: boolean }
export type Component = { id: string; projectId: string; name: string; kind: string; description?: string | null; isActive: boolean; repositoryIds: string[] }
export type ReleaseComponent = { id: string; projectComponentId: string; componentName: string; componentKind: string; sourceCommitSha?: string | null; artifactVersion?: string | null; artifactHashSha256?: string | null; artifactIdentifier?: string | null; jiraKeys: string[]; gitHubKeys: string[] }
export type Release = { id: string; projectId: string; name: string; description?: string | null; status: string; createdAtUtc: string; closedAtUtc?: string | null; components: ReleaseComponent[] }
export type LinkOptions = { jiraIssues: { id: string; key: string; summary: string }[]; gitHubItems: { id: number; key: string; kind: string; title?: string | null }[] }
export type Evidence = { id: string; kind: string; label: string; value?: string | null; relativePath?: string | null; addedBy: string; addedAtUtc: string }
export type Verification = { id: string; kind: string; outcome: string; verifiedBy: string; observedArtifactVersion?: string | null; observedArtifactHashSha256?: string | null; observedArtifactIdentifier?: string | null; verifiedAtUtc: string; evidenceIds: string[]; hasSufficientEvidence: boolean }
export type Event = { id: string; kind: string; declaredStatus?: string | null; actor: string; message?: string | null; occurredAtUtc: string }
export type Attempt = { id: string; releaseComponentId: string; environmentId: string; releaseName: string; componentName: string; environmentName: string; kind: string; rollbackSourceDeploymentId?: string | null; sourceCommitSha?: string | null; artifactVersion?: string | null; artifactHashSha256?: string | null; artifactIdentifier?: string | null; responsiblePerson: string; declaredStatus: string; createdAtUtc: string; events: Event[]; evidence: Evidence[]; verifications: Verification[] }
export type MatrixRow = { releaseComponentId: string; componentName: string; desiredVersion?: string | null; desiredHash?: string | null; environmentId: string; environmentName: string; latestAttemptId?: string | null; latestAttemptStatus?: string | null; latestAttemptVersion?: string | null; latestAttemptHash?: string | null; lastSuccessfulDeclaredAttemptId?: string | null; lastSuccessfulDeclaredVersion?: string | null; lastSuccessfulDeclaredHash?: string | null; lastVerifiedVersion?: string | null; lastVerifiedHash?: string | null; lastVerifiedAtUtc?: string | null; confidence: string; isDeploymentPending: boolean; isVerificationPending: boolean; isUncertain: boolean; uncertaintyReason?: string | null }
export type EnvironmentComparison = { leftEnvironment: string; rightEnvironment: string; components: { componentName: string; leftVersion?: string | null; leftHash?: string | null; leftConfidence: string; rightVersion?: string | null; rightHash?: string | null; rightConfidence: string; comparison: string }[] }
export type Repository = { id: string; projectId?: string | null; path: string }
async function request<T>(path: string, init?: RequestInit): Promise<T> {
  const response = await fetch(path, { ...init, headers: { 'Content-Type': 'application/json', ...init?.headers } })
  if (!response.ok) { let detail = `${response.status} ${response.statusText}`; try { detail = (await response.json()).message ?? detail } catch { /* status text is enough */ } throw new Error(detail) }
  if (response.status === 204) return undefined as T
  return response.json() as Promise<T>
}
const json = (body: unknown): RequestInit => ({ method: 'POST', body: JSON.stringify(body) })
export const deploymentsApi = {
  projects: () => request<Project[]>('/api/projects'),
  repositories: () => request<Repository[]>('/api/repositories'),
  environments: (projectId: string) => request<Environment[]>(`${base}/environments?projectId=${projectId}`),
  saveEnvironment: (data: unknown) => request<Environment>(`${base}/environments`, json(data)),
  setEnvironmentActive: (id: string, active: boolean) => request<void>(`${base}/environments/${id}/active`, { method: 'PUT', body: JSON.stringify({ active }) }),
  setComponentActive: (id: string, active: boolean) => request<void>(`${base}/components/${id}/active`, { method: 'PUT', body: JSON.stringify({ active }) }),
  components: (projectId: string) => request<Component[]>(`${base}/components?projectId=${projectId}`),
  saveComponent: (data: unknown) => request<Component>(`${base}/components`, json(data)),
  updateComponent: (id: string, data: unknown) => request<Component>(`${base}/components/${id}`, { method: 'PUT', body: JSON.stringify(data) }),
  linkRepository: (componentId: string, repositoryId: string) => request<void>(`${base}/components/${componentId}/repositories/${repositoryId}`, { method: 'PUT' }),
  releases: (projectId: string) => request<Release[]>(`${base}/releases?projectId=${projectId}`),
  linkOptions: (projectId: string) => request<LinkOptions>(`${base}/link-options?projectId=${projectId}`),
  createRelease: (data: unknown) => request<Release>(`${base}/releases`, json(data)),
  addReleaseComponent: (releaseId: string, data: unknown) => request<ReleaseComponent>(`${base}/releases/${releaseId}/components`, json(data)),
  linkReleaseComponent: (id: string, data: unknown) => request<void>(`${base}/release-components/${id}/links`, { method: 'PUT', body: JSON.stringify(data) }),
  setReleaseStatus: (id: string, status: string) => request<void>(`${base}/releases/${id}/status`, { method: 'PUT', body: JSON.stringify({ status, actor: 'User', idempotencyKey: crypto.randomUUID() }) }),
  createAttempt: (data: unknown) => request<Attempt>(`${base}/attempts`, json(data)),
  addEvent: (id: string, data: unknown) => request<Event>(`${base}/attempts/${id}/events`, json(data)),
  addEvidence: (id: string, data: unknown) => request<Evidence>(`${base}/attempts/${id}/evidence`, json(data)),
  addVerification: (id: string, data: unknown) => request<Verification>(`${base}/attempts/${id}/verifications`, json(data)),
  history: (releaseId: string) => request<Attempt[]>(`${base}/releases/${releaseId}/history`),
  matrix: (releaseId: string) => request<MatrixRow[]>(`${base}/releases/${releaseId}/matrix`),
  compare: (leftEnvironmentId: string, rightEnvironmentId: string) => request<EnvironmentComparison>(`${base}/compare?leftEnvironmentId=${leftEnvironmentId}&rightEnvironmentId=${rightEnvironmentId}`),
}
