import { useCallback, useEffect, useMemo, useState, type Dispatch, type FormEvent, type SetStateAction } from 'react'
import { jiraApi, type AuthMode, type JiraConnection, type JiraIssue, type JiraProject, type LocalProject, type LocalRepository, type LocalSession } from './api'
import './jira.css'

type ConnectionForm = { name: string; siteUrl: string; authenticationMode: AuthMode; cloudId: string; accountEmail: string; apiToken: string }
const emptyConnection: ConnectionForm = { name: '', siteUrl: 'https://', authenticationMode: 'PersonalApiTokenBasic', cloudId: '', accountEmail: '', apiToken: '' }

export function JiraPage() {
  const [connections, setConnections] = useState<JiraConnection[]>([])
  const [projects, setProjects] = useState<LocalProject[]>([])
  const [repositories, setRepositories] = useState<LocalRepository[]>([])
  const [sessions, setSessions] = useState<LocalSession[]>([])
  const [issues, setIssues] = useState<JiraIssue[]>([])
  const [remoteProjects, setRemoteProjects] = useState<JiraProject[]>([])
  const [selectedConnectionId, setSelectedConnectionId] = useState('')
  const [selectedIssue, setSelectedIssue] = useState<JiraIssue | null>(null)
  const [connection, setConnection] = useState(emptyConnection)
  const [search, setSearch] = useState('')
  const [statusFilter, setStatusFilter] = useState('')
  const [projectFilter, setProjectFilter] = useState('')
  const [repositoryFilter, setRepositoryFilter] = useState('')
  const [sessionFilter, setSessionFilter] = useState('')
  const [issueKey, setIssueKey] = useState('')
  const [mapProjectId, setMapProjectId] = useState('')
  const [mapJiraProjectId, setMapJiraProjectId] = useState('')
  const [linkProjectId, setLinkProjectId] = useState('')
  const [linkRepositoryId, setLinkRepositoryId] = useState('')
  const [linkSessionId, setLinkSessionId] = useState('')
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')
  const [busy, setBusy] = useState(false)

  const reload = useCallback(async () => {
    const [nextConnections, locals] = await Promise.all([jiraApi.connections(), jiraApi.locals()])
    setConnections(nextConnections)
    setProjects(locals.projects)
    setRepositories(locals.repositories)
    setSessions(locals.sessions)
    if (!selectedConnectionId && nextConnections.length) setSelectedConnectionId(nextConnections[0].id)
    const filters = { jiraInstanceId: selectedConnectionId || nextConnections[0]?.id, projectId: projectFilter || undefined, repositoryId: repositoryFilter || undefined, workSessionId: sessionFilter || undefined, search, status: statusFilter, includeStale: true }
    setIssues(await jiraApi.issues(filters))
    setRemoteProjects(filters.jiraInstanceId ? await jiraApi.projects() : [])
  }, [selectedConnectionId, projectFilter, repositoryFilter, sessionFilter, search, statusFilter])

  useEffect(() => {
    const timer = window.setTimeout(() => { void reload().catch(reason => setError(errorText(reason))) }, 0)
    return () => window.clearTimeout(timer)
  }, [reload])

  const activeConnection = connections.find(item => item.id === selectedConnectionId) ?? connections[0]
  const availableRepos = useMemo(() => repositories.filter(item => !projectFilter || item.projectId === projectFilter), [repositories, projectFilter])

  async function action(work: () => Promise<unknown>, message?: string) {
    setBusy(true)
    setError('')
    setNotice('')
    try {
      await work()
      if (message) setNotice(message)
      await reload()
      if (selectedIssue) setSelectedIssue(await jiraApi.issue(selectedIssue.id))
    } catch (reason) {
      setError(errorText(reason))
    } finally {
      setBusy(false)
    }
  }

  async function saveConnection(event: FormEvent) {
    event.preventDefault()
    await action(async () => {
      const saved = await jiraApi.saveConnection({ ...connection, cloudId: connection.cloudId || null, accountEmail: connection.accountEmail || null })
      setSelectedConnectionId(saved.id)
      setConnection({ ...emptyConnection, siteUrl: saved.siteUrl, authenticationMode: saved.authenticationMode, cloudId: saved.cloudId ?? '', accountEmail: saved.accountEmail ?? '' })
    }, 'Conexión guardada; el token se almacena en Windows Credential Manager y no se devuelve al navegador.')
  }

  async function importIssue(event: FormEvent) {
    event.preventDefault()
    if (!activeConnection) return
    await action(async () => {
      const issue = await jiraApi.importIssue(activeConnection.id, issueKey.trim())
      setIssueKey('')
      setSelectedIssue(issue)
    }, 'Tarea agregada a la caché local.')
  }

  async function sync(full: boolean) {
    if (!activeConnection) return
    await action(async () => {
      const result = await jiraApi.sync(activeConnection.id, full)
      setNotice(result.isStale ? (result.message ?? 'La caché está desactualizada.') : `${result.issuesRead} tareas y ${result.projectsRead} proyectos sincronizados.`)
    })
  }

  async function linkIssue(event: FormEvent) {
    event.preventDefault()
    if (!selectedIssue) return
    const target = linkProjectId ? { projectId: linkProjectId } : linkRepositoryId ? { repositoryId: linkRepositoryId } : linkSessionId ? { workSessionId: linkSessionId } : null
    if (!target) {
      setError('Selecciona un proyecto, repositorio o sesión.')
      return
    }
    await action(async () => {
      setSelectedIssue(await jiraApi.linkIssue(selectedIssue.id, target))
      setLinkProjectId('')
      setLinkRepositoryId('')
      setLinkSessionId('')
    }, 'Asociación local guardada.')
  }

  function chooseLinkProject(value: string) {
    setLinkProjectId(value)
    if (value) { setLinkRepositoryId(''); setLinkSessionId('') }
  }

  function chooseLinkRepository(value: string) {
    setLinkRepositoryId(value)
    if (value) { setLinkProjectId(''); setLinkSessionId('') }
  }

  function chooseLinkSession(value: string) {
    setLinkSessionId(value)
    if (value) { setLinkProjectId(''); setLinkRepositoryId('') }
  }

  return (
    <section className="jira-page">
      <JiraHeading />
      <Feedback error={error} notice={notice} onClearError={() => setError('')} onClearNotice={() => setNotice('')} />
      <ConnectionStatus connection={activeConnection} connections={connections} onSelect={setSelectedConnectionId} busy={busy} onTest={() => activeConnection && void action(async () => { const result = await jiraApi.test(activeConnection.id); setNotice(connectionState(result.state)); await reload() })} onSync={() => void sync(false)} onReconcile={() => void sync(true)} />
      {activeConnection?.lastError && <p className="jira-last-error">{activeConnection.lastError}{activeConnection.lastTestedAtUtc ? ` · ${new Date(activeConnection.lastTestedAtUtc).toLocaleString()}` : ''}</p>}
      <div className="jira-grid">
        <JiraSidebar connection={connection} onConnectionChange={setConnection} onSave={saveConnection} activeConnection={activeConnection} busy={busy} issueKey={issueKey} onIssueKeyChange={setIssueKey} onImport={importIssue} projects={projects} remoteProjects={remoteProjects} mapProjectId={mapProjectId} mapJiraProjectId={mapJiraProjectId} onMapProjectChange={setMapProjectId} onMapJiraProjectChange={setMapJiraProjectId} onMap={() => void action(() => jiraApi.linkProject(mapProjectId, mapJiraProjectId), 'Jira project linked to the local project.')} />
        <main className="jira-main">
          <IssueFilters projects={projects} repositories={availableRepos} sessions={sessions} search={search} status={statusFilter} projectId={projectFilter} repositoryId={repositoryFilter} sessionId={sessionFilter} onSearch={setSearch} onStatus={setStatusFilter} onProject={value => { setProjectFilter(value); setRepositoryFilter('') }} onRepository={setRepositoryFilter} onSession={setSessionFilter} />
          <IssueContent connection={activeConnection} issues={issues} selectedIssue={selectedIssue} onSelect={issue => void jiraApi.issue(issue.id).then(setSelectedIssue).catch(reason => setError(errorText(reason)))} projects={projects} repositories={repositories} sessions={sessions} busy={busy} linkProjectId={linkProjectId} linkRepositoryId={linkRepositoryId} linkSessionId={linkSessionId} onLinkProject={chooseLinkProject} onLinkRepository={chooseLinkRepository} onLinkSession={chooseLinkSession} onLink={linkIssue} onCloseDetail={() => setSelectedIssue(null)} />
        </main>
      </div>
    </section>
  )
}

function JiraHeading() {
  return <div className="jira-heading"><div><p className="eyebrow">READ-ONLY ATLASSIAN CONNECTOR</p><h1>Jira tasks</h1><p className="subtitle">Keep Jira work available locally and connect it to projects, repositories, and Codex sessions.</p></div><span className="local-badge">READ ONLY</span></div>
}

function Feedback({ error, notice, onClearError, onClearNotice }: { error: string; notice: string; onClearError: () => void; onClearNotice: () => void }) {
  return <>
    {error && <div className="jira-alert error" role="alert">{error}<button type="button" aria-label="Dismiss error" onClick={onClearError}>×</button></div>}
    {notice && <div className="jira-alert notice" role="status">{notice}<button type="button" aria-label="Dismiss notice" onClick={onClearNotice}>×</button></div>}
  </>
}

function ConnectionStatus({ connection, connections, onSelect, busy, onTest, onSync, onReconcile }: { connection?: JiraConnection; connections: JiraConnection[]; onSelect: (id: string) => void; busy: boolean; onTest: () => void; onSync: () => void; onReconcile: () => void }) {
  return <div className="jira-connection-row"><label>Connection<select aria-label="Active Jira connection" value={connection?.id ?? ''} onChange={event => onSelect(event.target.value)}><option value="">No connection</option>{connections.map(item => <option key={item.id} value={item.id}>{item.name} · {connectionState(item.state)}</option>)}</select></label>{connection && <div className="jira-connection-status"><span className={`jira-state ${connection.state.toLowerCase()}`}>{connectionState(connection.state)}</span><small>{connection.displayName ?? connection.siteUrl}{connection.lastSuccessfulSyncAtUtc ? ` · Last sync ${new Date(connection.lastSuccessfulSyncAtUtc).toLocaleString()}` : ' · Not synced yet'}</small><button type="button" className="secondary-button" disabled={busy} onClick={onTest}>Test connection</button><button type="button" className="secondary-button" disabled={busy} onClick={onSync}>Sync now</button><button type="button" className="text-button" disabled={busy} onClick={onReconcile}>Full reconcile</button></div>}</div>
}

function JiraSidebar({ connection, onConnectionChange, onSave, activeConnection, busy, issueKey, onIssueKeyChange, onImport, projects, remoteProjects, mapProjectId, mapJiraProjectId, onMapProjectChange, onMapJiraProjectChange, onMap }: { connection: ConnectionForm; onConnectionChange: Dispatch<SetStateAction<ConnectionForm>>; onSave: (event: FormEvent) => void; activeConnection?: JiraConnection; busy: boolean; issueKey: string; onIssueKeyChange: (value: string) => void; onImport: (event: FormEvent) => void; projects: LocalProject[]; remoteProjects: JiraProject[]; mapProjectId: string; mapJiraProjectId: string; onMapProjectChange: (value: string) => void; onMapJiraProjectChange: (value: string) => void; onMap: () => void }) {
  const change = (patch: Partial<ConnectionForm>) => onConnectionChange(current => ({ ...current, ...patch }))
  return <aside className="jira-sidebar">
    <form className="jira-form" onSubmit={onSave}>
      <h2>{activeConnection ? 'Connection settings' : 'Connect Jira Cloud'}</h2>
      <label>Connection name<input required maxLength={120} value={connection.name} onChange={event => change({ name: event.target.value })} placeholder="Work Jira" /></label>
      <label>Site URL<input required value={connection.siteUrl} onChange={event => change({ siteUrl: event.target.value })} placeholder="https://company.atlassian.net" /></label>
      <label>Token mode<select value={connection.authenticationMode} onChange={event => change({ authenticationMode: event.target.value as AuthMode })}><option value="PersonalApiTokenBasic">Personal token · site URL · Basic</option><option value="ScopedUserApiTokenBasic">Scoped user token · gateway · Basic</option><option value="ScopedServiceAccountBearer">Scoped service account · gateway · Bearer</option></select></label>
      {connection.authenticationMode !== 'PersonalApiTokenBasic' && <label>Jira Cloud ID<input required value={connection.cloudId} onChange={event => change({ cloudId: event.target.value })} placeholder="UUID from the Atlassian site" /></label>}
      {connection.authenticationMode !== 'ScopedServiceAccountBearer' && <label>Atlassian account email<input type="email" required value={connection.accountEmail} onChange={event => change({ accountEmail: event.target.value })} /></label>}
      <label>API token<input type="password" required autoComplete="new-password" value={connection.apiToken} onChange={event => change({ apiToken: event.target.value })} /></label>
      <button type="submit" className="primary-button" disabled={busy}>Save secure connection</button>
      <small>Only read access is used. The token is sent to the local API, stored in Windows Credential Manager, and never returned to this page.</small>
    </form>
    {activeConnection && <form className="jira-form compact" onSubmit={onImport}><h3>Link a Jira issue by key</h3><label>Issue key<input required value={issueKey} onChange={event => onIssueKeyChange(event.target.value.toUpperCase())} placeholder="PROJ-123" /></label><button type="submit" className="secondary-button" disabled={busy}>Fetch into local cache</button></form>}
    {projects.length > 0 && remoteProjects.length > 0 && <form className="jira-form compact" onSubmit={event => { event.preventDefault(); if (mapProjectId && mapJiraProjectId) onMap() }}><h3>Map Jira project</h3><select required aria-label="Local project mapping" value={mapProjectId} onChange={event => onMapProjectChange(event.target.value)}><option value="">Local project</option>{projects.map(project => <option key={project.id} value={project.id}>{project.name}</option>)}</select><select required aria-label="Jira project mapping" value={mapJiraProjectId} onChange={event => onMapJiraProjectChange(event.target.value)}><option value="">Jira project</option>{remoteProjects.map(project => <option key={project.id} value={project.id}>{project.projectKey} · {project.name}</option>)}</select><button type="submit" className="secondary-button" disabled={busy}>Map projects</button></form>}
  </aside>
}

function IssueFilters({ projects, repositories, sessions, search, status, projectId, repositoryId, sessionId, onSearch, onStatus, onProject, onRepository, onSession }: { projects: LocalProject[]; repositories: LocalRepository[]; sessions: LocalSession[]; search: string; status: string; projectId: string; repositoryId: string; sessionId: string; onSearch: (value: string) => void; onStatus: (value: string) => void; onProject: (value: string) => void; onRepository: (value: string) => void; onSession: (value: string) => void }) {
  return <div className="jira-filters"><label className="jira-search"><span>⌕</span><input aria-label="Search Jira issues" value={search} onChange={event => onSearch(event.target.value)} placeholder="Search key, title, status, project…" /></label><select aria-label="Filter Jira project" value={projectId} onChange={event => onProject(event.target.value)}><option value="">All local projects</option>{projects.map(project => <option key={project.id} value={project.id}>{project.name}</option>)}</select><select aria-label="Filter Jira repository" value={repositoryId} onChange={event => onRepository(event.target.value)}><option value="">All repositories</option>{repositories.map(repository => <option key={repository.id} value={repository.id}>{lastPathSegment(repository.path)}</option>)}</select><select aria-label="Filter Codex session" value={sessionId} onChange={event => onSession(event.target.value)}><option value="">All Codex sessions</option>{sessions.map(session => <option key={session.id} value={session.id}>{session.title}</option>)}</select><input aria-label="Filter by Jira status" value={status} onChange={event => onStatus(event.target.value)} placeholder="Status" /></div>
}

function IssueContent(props: { connection?: JiraConnection; issues: JiraIssue[]; selectedIssue: JiraIssue | null; onSelect: (issue: JiraIssue) => void; projects: LocalProject[]; repositories: LocalRepository[]; sessions: LocalSession[]; busy: boolean; linkProjectId: string; linkRepositoryId: string; linkSessionId: string; onLinkProject: (value: string) => void; onLinkRepository: (value: string) => void; onLinkSession: (value: string) => void; onLink: (event: FormEvent) => void; onCloseDetail: () => void }) {
  if (!props.connection) return <div className="jira-empty"><h2>Connect a Jira Cloud site</h2><p>Use a read-only API token. No Jira changes are made by this integration.</p></div>
  return <>
    {props.issues.length === 0 ? <div className="jira-empty"><h2>No cached tasks</h2><p>Test the connection and synchronize tasks assigned to or reported by your Jira user, or fetch a task by key.</p></div> : <IssueList issues={props.issues} selectedIssueId={props.selectedIssue?.id} onSelect={props.onSelect} />}
    {props.selectedIssue && <IssueDetail issue={props.selectedIssue} projects={props.projects} repositories={props.repositories} sessions={props.sessions} busy={props.busy} linkProjectId={props.linkProjectId} linkRepositoryId={props.linkRepositoryId} linkSessionId={props.linkSessionId} onLinkProject={props.onLinkProject} onLinkRepository={props.onLinkRepository} onLinkSession={props.onLinkSession} onLink={props.onLink} onClose={props.onCloseDetail} />}
  </>
}

function IssueList({ issues, selectedIssueId, onSelect }: { issues: JiraIssue[]; selectedIssueId?: string; onSelect: (issue: JiraIssue) => void }) {
  return <div className="jira-issue-list">{issues.map(issue => <button type="button" className={`jira-issue-row ${selectedIssueId === issue.id ? 'selected' : ''}`} key={issue.id} onClick={() => onSelect(issue)}><span className="jira-issue-key">{issue.issueKey}</span><strong>{issue.summary}</strong><span>{issue.projectKey ?? '—'} · {issue.statusName ?? 'Unknown status'}</span><small>{issue.assigneeDisplayName ? `Assigned to ${issue.assigneeDisplayName}` : issue.reporterDisplayName ? `Reported by ${issue.reporterDisplayName}` : 'Manually linked'} · {issue.isStale ? 'Cached · may be stale' : `Updated ${issue.jiraUpdatedAtUtc ? new Date(issue.jiraUpdatedAtUtc).toLocaleDateString() : 'unknown'}`}</small></button>)}</div>
}

function IssueDetail({ issue, projects, repositories, sessions, busy, linkProjectId, linkRepositoryId, linkSessionId, onLinkProject, onLinkRepository, onLinkSession, onLink, onClose }: { issue: JiraIssue; projects: LocalProject[]; repositories: LocalRepository[]; sessions: LocalSession[]; busy: boolean; linkProjectId: string; linkRepositoryId: string; linkSessionId: string; onLinkProject: (value: string) => void; onLinkRepository: (value: string) => void; onLinkSession: (value: string) => void; onLink: (event: FormEvent) => void; onClose: () => void }) {
  const projectNames = issue.projectIds.map(id => projects.find(project => project.id === id)?.name).filter(Boolean).join(', ')
  return <article className="jira-detail"><header><div><span className="jira-issue-key">{issue.issueKey}</span><span className={`jira-state ${issue.isStale ? 'offline' : 'connected'}`}>{issue.isStale ? 'STALE CACHE' : issue.statusName ?? 'Jira issue'}</span><h2>{issue.summary}</h2><p>{issue.projectKey} · {issue.issueTypeName ?? 'Issue type unknown'} · {issue.jiraUpdatedAtUtc ? new Date(issue.jiraUpdatedAtUtc).toLocaleString() : 'No Jira update date'}</p></div><button type="button" className="text-button" onClick={onClose}>Close detail</button></header><dl><dt>Assignee</dt><dd>{issue.assigneeDisplayName ?? 'Unassigned'}</dd><dt>Reporter</dt><dd>{issue.reporterDisplayName ?? 'Unknown'}</dd><dt>Description</dt><dd className="jira-description">{issue.descriptionText ?? 'No description'}</dd><dt>Local associations</dt><dd>{projectNames || 'No project'} · {issue.repositoryIds.length} repositories · {issue.workSessionIds.length} Codex sessions</dd></dl><AssociationForm issue={issue} projects={projects} repositories={repositories} sessions={sessions} busy={busy} projectId={linkProjectId} repositoryId={linkRepositoryId} sessionId={linkSessionId} onProject={onLinkProject} onRepository={onLinkRepository} onSession={onLinkSession} onSubmit={onLink} /></article>
}

function AssociationForm({ issue, projects, repositories, sessions, busy, projectId, repositoryId, sessionId, onProject, onRepository, onSession, onSubmit }: { issue: JiraIssue; projects: LocalProject[]; repositories: LocalRepository[]; sessions: LocalSession[]; busy: boolean; projectId: string; repositoryId: string; sessionId: string; onProject: (value: string) => void; onRepository: (value: string) => void; onSession: (value: string) => void; onSubmit: (event: FormEvent) => void }) {
  return <form className="jira-link-form" onSubmit={onSubmit}><h3>Add local association</h3><select aria-label="Associate with local project" value={projectId} onChange={event => onProject(event.target.value)}><option value="">Project</option>{projects.map(project => <option key={project.id} value={project.id}>{project.name}</option>)}</select><select aria-label="Associate with repository" value={repositoryId} onChange={event => onRepository(event.target.value)}><option value="">Repository</option>{repositories.map(repository => <option key={repository.id} value={repository.id}>{lastPathSegment(repository.path)}</option>)}</select><select aria-label="Associate with Codex session" value={sessionId} onChange={event => onSession(event.target.value)}><option value="">Codex session</option>{sessions.map(session => <option key={session.id} value={session.id}>{session.title} · {session.projectNameSnapshot}</option>)}</select><button type="submit" className="secondary-button" disabled={busy} aria-label={`Link ${issue.issueKey} locally`}>Link locally</button></form>
}

function lastPathSegment(path: string) { return path.split(/[\\/]/).filter(Boolean).at(-1) ?? path }
function connectionState(state: string) { return ({ NotTested: 'Not tested', Connected: 'Connected', InvalidCredentials: 'Invalid credentials', InsufficientPermissions: 'Permissions missing', Offline: 'Offline', RedirectBlocked: 'Redirect blocked', RateLimited: 'Rate limited', Error: 'Error' } as Record<string, string>)[state] ?? state }
function errorText(reason: unknown) { return reason instanceof Error ? reason.message : 'An unexpected error occurred.' }
