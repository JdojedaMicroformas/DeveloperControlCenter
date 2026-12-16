import { useLanguage } from '../../shared/language'
import { useProjectContext } from '../../shared/projectContext'
import { LinkFeedback } from '../../shared/LinkFeedback'
import { useLinkFeedback, type LinkFeedbackState } from '../../shared/useLinkFeedback'
import { Modal } from '../../shared/ui/Modal'
import { CloseIcon, SearchIcon } from '../../shared/ui/Icons'
import { useCallback, useEffect, useMemo, useState, type Dispatch, type FormEvent, type SetStateAction } from 'react'
import {
  jiraApi,
  type AuthMode,
  type JiraConnection,
  type JiraIssue,
  type JiraProject,
  type LocalProject,
  type LocalRepository,
  type LocalSession,
} from './api'
import './jira.css'

type ConnectionForm = {
  name: string
  siteUrl: string
  authenticationMode: AuthMode
  cloudId: string
  accountEmail: string
  apiToken: string
}

const emptyConnection: ConnectionForm = {
  name: '',
  siteUrl: 'https://',
  authenticationMode: 'PersonalApiTokenBasic',
  cloudId: '',
  accountEmail: '',
  apiToken: '',
}

export function JiraPage() {
  const { t, locale } = useLanguage()
  const { activeProjectId, setActiveProjectId } = useProjectContext()

  const [connections, setConnections] = useState<JiraConnection[]>([])
  const [projects, setProjects] = useState<LocalProject[]>([])
  const [repositories, setRepositories] = useState<LocalRepository[]>([])
  const [sessions, setSessions] = useState<LocalSession[]>([])
  const [issues, setIssues] = useState<JiraIssue[]>([])
  const [remoteProjects, setRemoteProjects] = useState<JiraProject[]>([])
  const [selectedConnectionId, setSelectedConnectionId] = useState('')
  const [selectedIssue, setSelectedIssue] = useState<JiraIssue | null>(null)
  const [connection, setConnection] = useState(emptyConnection)
  const [showConnectionModal, setShowConnectionModal] = useState(false)
  const [search, setSearch] = useState('')
  const [statusFilter, setStatusFilter] = useState('')
  const projectFilter = activeProjectId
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
  const [actionBusy, setBusy] = useState(false)
  const { feedback: linkFeedback, saveLink } = useLinkFeedback()
  const busy = actionBusy || linkFeedback?.phase === 'saving'

  const reload = useCallback(async () => {
    const [nextConnections, locals] = await Promise.all([jiraApi.connections(), jiraApi.locals()])
    setConnections(nextConnections)
    setProjects(locals.projects)
    setRepositories(locals.repositories)
    setSessions(locals.sessions)
    if (!selectedConnectionId && nextConnections.length) setSelectedConnectionId(nextConnections[0].id)
    const filters = {
      jiraInstanceId: selectedConnectionId || nextConnections[0]?.id,
      projectId: projectFilter || undefined,
      repositoryId: repositoryFilter || undefined,
      workSessionId: sessionFilter || undefined,
      search,
      status: statusFilter,
      includeStale: true,
    }
    setIssues(await jiraApi.issues(filters))
    setRemoteProjects(filters.jiraInstanceId ? await jiraApi.projects() : [])
  }, [selectedConnectionId, projectFilter, repositoryFilter, sessionFilter, search, statusFilter])

  useEffect(() => {
    const timer = window.setTimeout(() => {
      void reload().catch(reason => setError(errorText(reason)))
    }, 0)
    return () => window.clearTimeout(timer)
  }, [reload])

  const activeConnection = connections.find(item => item.id === selectedConnectionId) ?? connections[0]
  const availableRepos = useMemo(
    () => repositories.filter(item => !projectFilter || item.projectId === projectFilter),
    [repositories, projectFilter],
  )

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
      const saved = await jiraApi.saveConnection({
        ...connection,
        cloudId: connection.cloudId || null,
        accountEmail: connection.accountEmail || null,
      })
      setSelectedConnectionId(saved.id)
      setConnection({
        ...emptyConnection,
        siteUrl: saved.siteUrl,
        authenticationMode: saved.authenticationMode,
        cloudId: saved.cloudId ?? '',
        accountEmail: saved.accountEmail ?? '',
      })
      setShowConnectionModal(false)
    }, t('Conexión guardada; el token se almacena en Windows Credential Manager y no se devuelve al navegador.'))
  }

  async function importIssue(event: FormEvent) {
    event.preventDefault()
    if (!activeConnection) return
    await action(async () => {
      const issue = await jiraApi.importIssue(activeConnection.id, issueKey.trim())
      setIssueKey('')
      setSelectedIssue(issue)
    }, t('Tarea agregada a la caché local.'))
  }

  async function sync(full: boolean) {
    if (!activeConnection) return
    await action(async () => {
      const result = await jiraApi.sync(activeConnection.id, full)
      setNotice(
        result.isStale
          ? (result.message ?? t('La caché está desactualizada.'))
          : t('{0} tareas y {1} proyectos sincronizados.', result.issuesRead, result.projectsRead),
      )
    })
  }

  async function linkIssue(event: FormEvent) {
    event.preventDefault()
    if (!selectedIssue || busy) return
    const issueId = selectedIssue.id
    const target = linkProjectId
      ? { projectId: linkProjectId }
      : linkRepositoryId
        ? { repositoryId: linkRepositoryId }
        : linkSessionId
          ? { workSessionId: linkSessionId }
          : null
    const repository = repositories.find(item => item.id === linkRepositoryId)
    const name =
      projects.find(item => item.id === linkProjectId)?.name ??
      (repository ? lastPathSegment(repository.path) : sessions.find(item => item.id === linkSessionId)?.title)
    if (!target || !name) return
    const saved = await saveLink(`jira-issue-${issueId}`, name, async () => {
      const updated = await jiraApi.linkIssue(issueId, target)
      setSelectedIssue(current => (current?.id === issueId ? updated : current))
    })
    if (saved) void reload().catch(reason => setError(errorText(reason)))
  }

  const projectLinkScope = `jira-project-${mapProjectId}-${mapJiraProjectId}`

  async function mapProject() {
    const local = projects.find(project => project.id === mapProjectId)
    const remote = remoteProjects.find(project => project.id === mapJiraProjectId)
    if (!local || !remote || busy) return
    const saved = await saveLink(projectLinkScope, `${local.name} · ${remote.projectKey}`, async () => {
      const updated = await jiraApi.linkProject(local.id, remote.id)
      setRemoteProjects(current => current.map(project => (project.id === updated.id ? updated : project)))
    })
    if (saved) void reload().catch(reason => setError(errorText(reason)))
  }

  function chooseLinkProject(value: string) {
    setLinkProjectId(value)
    if (value) {
      setLinkRepositoryId('')
      setLinkSessionId('')
    }
  }

  function chooseLinkRepository(value: string) {
    setLinkRepositoryId(value)
    if (value) {
      setLinkProjectId('')
      setLinkSessionId('')
    }
  }

  function chooseLinkSession(value: string) {
    setLinkSessionId(value)
    if (value) {
      setLinkProjectId('')
      setLinkRepositoryId('')
    }
  }

  return (
    <section className="jira-page">
      <JiraHeading hasConnection={Boolean(activeConnection)} onOpenConnection={() => setShowConnectionModal(true)} />
      <Feedback error={error} notice={notice} onClearError={() => setError('')} onClearNotice={() => setNotice('')} />
      <ConnectionStatus
        connection={activeConnection}
        connections={connections}
        onSelect={setSelectedConnectionId}
        busy={busy}
        onTest={() =>
          activeConnection &&
          void action(async () => {
            const result = await jiraApi.test(activeConnection.id)
            setNotice(t(result.state))
            await reload()
          })
        }
        onSync={() => void sync(false)}
        onReconcile={() => void sync(true)}
      />
      {activeConnection?.lastError && (
        <p className="jira-last-error">
          {activeConnection.lastError}
          {activeConnection.lastTestedAtUtc ? ` · ${new Date(activeConnection.lastTestedAtUtc).toLocaleString(locale)}` : ''}
        </p>
      )}
      <div className={`jira-grid ${activeConnection ? '' : 'single-column'}`}>
        {activeConnection && (
          <JiraSidebar
            activeConnection={activeConnection}
            busy={busy}
            issueKey={issueKey}
            onIssueKeyChange={setIssueKey}
            onImport={importIssue}
            projects={projects}
            remoteProjects={remoteProjects}
            mapProjectId={mapProjectId}
            mapJiraProjectId={mapJiraProjectId}
            onMapProjectChange={setMapProjectId}
            onMapJiraProjectChange={setMapJiraProjectId}
            onMap={() => void mapProject()}
            projectLinkScope={projectLinkScope}
            linkFeedback={linkFeedback}
          />
        )}
        <main className="jira-main">
          <IssueFilters
            projects={projects}
            repositories={availableRepos}
            sessions={sessions}
            search={search}
            status={statusFilter}
            projectId={projectFilter}
            repositoryId={repositoryFilter}
            sessionId={sessionFilter}
            onSearch={setSearch}
            onStatus={setStatusFilter}
            onProject={value => {
              setActiveProjectId(value)
              setRepositoryFilter('')
            }}
            onRepository={setRepositoryFilter}
            onSession={setSessionFilter}
          />
          <IssueContent
            linkFeedback={linkFeedback}
            connection={activeConnection}
            issues={issues}
            selectedIssue={selectedIssue}
            onSelect={issue => void jiraApi.issue(issue.id).then(setSelectedIssue).catch(reason => setError(errorText(reason)))}
            projects={projects}
            repositories={repositories}
            sessions={sessions}
            busy={busy}
            linkProjectId={linkProjectId}
            linkRepositoryId={linkRepositoryId}
            linkSessionId={linkSessionId}
            onLinkProject={chooseLinkProject}
            onLinkRepository={chooseLinkRepository}
            onLinkSession={chooseLinkSession}
            onLink={linkIssue}
            onCloseDetail={() => setSelectedIssue(null)}
            onConnect={() => setShowConnectionModal(true)}
          />
        </main>
      </div>

      <ConnectionModal
        open={showConnectionModal}
        hasConnection={Boolean(activeConnection)}
        connection={connection}
        onConnectionChange={setConnection}
        onSave={saveConnection}
        busy={busy}
        onClose={() => setShowConnectionModal(false)}
      />
    </section>
  )
}

function JiraHeading({ hasConnection, onOpenConnection }: { hasConnection: boolean; onOpenConnection: () => void }) {
  const { t } = useLanguage()

  return (
    <div className="jira-heading">
      <div>
        <p className="eyebrow">{t('READ-ONLY ATLASSIAN CONNECTOR')}</p>
        <h1>{t('Jira tasks')}</h1>
        <p className="subtitle">
          {t('Keep Jira work available locally and connect it to projects, repositories, and Codex sessions.')}
        </p>
      </div>
      <div className="jira-heading-actions">
        <span className="local-badge">{t('READ ONLY')}</span>
        <button type="button" className="primary-button" onClick={onOpenConnection}>
          {hasConnection ? t('Connection settings') : t('Connect Jira Cloud')}
        </button>
      </div>
    </div>
  )
}

function Feedback({
  error,
  notice,
  onClearError,
  onClearNotice,
}: {
  error: string
  notice: string
  onClearError: () => void
  onClearNotice: () => void
}) {
  const { t } = useLanguage()

  return (
    <>
      {error && (
        <div className="jira-alert error" role="alert">
          <span>{error}</span>
          <button type="button" aria-label={t('Dismiss error')} onClick={onClearError}>
            <CloseIcon size={14} />
          </button>
        </div>
      )}
      {notice && (
        <div className="jira-alert notice" role="status">
          <span>{notice}</span>
          <button type="button" aria-label={t('Dismiss notice')} onClick={onClearNotice}>
            <CloseIcon size={14} />
          </button>
        </div>
      )}
    </>
  )
}

function ConnectionStatus({
  connection,
  connections,
  onSelect,
  busy,
  onTest,
  onSync,
  onReconcile,
}: {
  connection?: JiraConnection
  connections: JiraConnection[]
  onSelect: (id: string) => void
  busy: boolean
  onTest: () => void
  onSync: () => void
  onReconcile: () => void
}) {
  const { t, locale } = useLanguage()

  return (
    <div className="jira-connection-row">
      <label>
        {t('Connection')}
        <select
          aria-label={t('Active Jira connection')}
          value={connection?.id ?? ''}
          onChange={event => onSelect(event.target.value)}
        >
          <option value="">{t('No connection')}</option>
          {connections.map(item => (
            <option key={item.id} value={item.id}>
              {item.name} · {t(item.state)}
            </option>
          ))}
        </select>
      </label>
      {connection && (
        <div className="jira-connection-status">
          <span className={`jira-state ${connection.state.toLowerCase()}`}>{t(connection.state)}</span>
          <small>
            {connection.displayName ?? connection.siteUrl}
            {connection.lastSuccessfulSyncAtUtc
              ? t('· Last sync {0}', new Date(connection.lastSuccessfulSyncAtUtc).toLocaleString(locale))
              : t('· Not synced yet')}
          </small>
          <button type="button" className="secondary-button" disabled={busy} onClick={onTest}>
            {t('Test connection')}
          </button>
          <button type="button" className="secondary-button" disabled={busy} onClick={onSync}>
            {t('Sync now')}
          </button>
          <button type="button" className="text-button" disabled={busy} onClick={onReconcile}>
            {t('Full reconcile')}
          </button>
        </div>
      )}
    </div>
  )
}

function ConnectionModal({
  open,
  hasConnection,
  connection,
  onConnectionChange,
  onSave,
  busy,
  onClose,
}: {
  open: boolean
  hasConnection: boolean
  connection: ConnectionForm
  onConnectionChange: Dispatch<SetStateAction<ConnectionForm>>
  onSave: (event: FormEvent) => void
  busy: boolean
  onClose: () => void
}) {
  const { t } = useLanguage()
  const change = (patch: Partial<ConnectionForm>) => onConnectionChange(current => ({ ...current, ...patch }))

  return (
    <Modal
      open={open}
      eyebrow={t('READ-ONLY ATLASSIAN CONNECTOR')}
      title={hasConnection ? t('Connection settings') : t('Connect Jira Cloud')}
      description={t(
        'Only read access is used. The token is sent to the local API, stored in Windows Credential Manager, and never returned to this page.',
      )}
      closeLabel={t('Close dialog')}
      onClose={onClose}
    >
      <form className="ui-modal-form" onSubmit={onSave}>
        <label>
          {t('Connection name')}
          <input
            required
            maxLength={120}
            value={connection.name}
            onChange={event => change({ name: event.target.value })}
            placeholder={t('Work Jira')}
          />
        </label>
        <label>
          {t('Site URL')}
          <input
            required
            value={connection.siteUrl}
            onChange={event => change({ siteUrl: event.target.value })}
            placeholder="https://company.atlassian.net"
          />
        </label>
        <label>
          {t('Token mode')}
          <select
            value={connection.authenticationMode}
            onChange={event => change({ authenticationMode: event.target.value as AuthMode })}
          >
            <option value="PersonalApiTokenBasic">{t('Personal token · site URL · Basic')}</option>
            <option value="ScopedUserApiTokenBasic">{t('Scoped user token · gateway · Basic')}</option>
            <option value="ScopedServiceAccountBearer">{t('Scoped service account · gateway · Bearer')}</option>
          </select>
        </label>
        {connection.authenticationMode !== 'PersonalApiTokenBasic' && (
          <label>
            Jira Cloud ID
            <input
              required
              value={connection.cloudId}
              onChange={event => change({ cloudId: event.target.value })}
              placeholder={t('UUID from the Atlassian site')}
            />
          </label>
        )}
        {connection.authenticationMode !== 'ScopedServiceAccountBearer' && (
          <label>
            {t('Atlassian account email')}
            <input
              type="email"
              required
              value={connection.accountEmail}
              onChange={event => change({ accountEmail: event.target.value })}
            />
          </label>
        )}
        <label>
          {t('API token')}
          <input
            type="password"
            required
            autoComplete="new-password"
            value={connection.apiToken}
            onChange={event => change({ apiToken: event.target.value })}
          />
        </label>
        <div className="ui-modal-actions">
          <button type="button" className="secondary-button" onClick={onClose}>
            {t('Cancel')}
          </button>
          <button type="submit" className="primary-button" disabled={busy}>
            {t('Save secure connection')}
          </button>
        </div>
      </form>
    </Modal>
  )
}

function JiraSidebar({
  activeConnection,
  busy,
  issueKey,
  onIssueKeyChange,
  onImport,
  projects,
  remoteProjects,
  mapProjectId,
  mapJiraProjectId,
  onMapProjectChange,
  onMapJiraProjectChange,
  onMap,
  projectLinkScope,
  linkFeedback,
}: {
  activeConnection?: JiraConnection
  busy: boolean
  issueKey: string
  onIssueKeyChange: (value: string) => void
  onImport: (event: FormEvent) => void
  projects: LocalProject[]
  remoteProjects: JiraProject[]
  mapProjectId: string
  mapJiraProjectId: string
  onMapProjectChange: (value: string) => void
  onMapJiraProjectChange: (value: string) => void
  onMap: () => void
  projectLinkScope: string
  linkFeedback: LinkFeedbackState | null
}) {
  const { t } = useLanguage()

  return (
    <aside className="jira-sidebar">
      {activeConnection && (
        <form className="jira-form compact" onSubmit={onImport}>
          <h3>{t('Link a Jira issue by key')}</h3>
          <label>
            {t('Issue key')}
            <input
              required
              value={issueKey}
              onChange={event => onIssueKeyChange(event.target.value.toUpperCase())}
              placeholder="PROJ-123"
            />
          </label>
          <button type="submit" className="secondary-button" disabled={busy}>
            {t('Fetch into local cache')}
          </button>
        </form>
      )}
      {projects.length > 0 && remoteProjects.length > 0 && (
        <form
          className="jira-form compact"
          onSubmit={event => {
            event.preventDefault()
            if (mapProjectId && mapJiraProjectId) onMap()
          }}
        >
          <h3>{t('Map Jira project')}</h3>
          <select
            required
            disabled={busy}
            aria-label={t('Local project mapping')}
            value={mapProjectId}
            onChange={event => onMapProjectChange(event.target.value)}
          >
            <option value="">{t('Local project')}</option>
            {projects.map(project => (
              <option key={project.id} value={project.id}>
                {project.name}
              </option>
            ))}
          </select>
          <select
            required
            disabled={busy}
            aria-label={t('Jira project mapping')}
            value={mapJiraProjectId}
            onChange={event => onMapJiraProjectChange(event.target.value)}
          >
            <option value="">{t('Jira project')}</option>
            {remoteProjects.map(project => (
              <option key={project.id} value={project.id}>
                {project.projectKey} · {project.name}
              </option>
            ))}
          </select>
          <button
            type="submit"
            className="secondary-button"
            disabled={
              busy ||
              !mapProjectId ||
              !mapJiraProjectId ||
              (linkFeedback?.scope === projectLinkScope && linkFeedback.phase === 'saved')
            }
          >
            {linkFeedback?.scope === projectLinkScope && linkFeedback.phase === 'saved'
              ? t('Linked')
              : t('Map projects')}
          </button>
          <LinkFeedback feedback={linkFeedback} scope={projectLinkScope} />
        </form>
      )}
    </aside>
  )
}

function IssueFilters({
  projects,
  repositories,
  sessions,
  search,
  status,
  projectId,
  repositoryId,
  sessionId,
  onSearch,
  onStatus,
  onProject,
  onRepository,
  onSession,
}: {
  projects: LocalProject[]
  repositories: LocalRepository[]
  sessions: LocalSession[]
  search: string
  status: string
  projectId: string
  repositoryId: string
  sessionId: string
  onSearch: (value: string) => void
  onStatus: (value: string) => void
  onProject: (value: string) => void
  onRepository: (value: string) => void
  onSession: (value: string) => void
}) {
  const { t } = useLanguage()

  return (
    <div className="jira-filters">
      <label className="jira-search">
        <SearchIcon size={15} />
        <input
          aria-label={t('Search Jira issues')}
          value={search}
          onChange={event => onSearch(event.target.value)}
          placeholder={t('Search key, title, status, project…')}
        />
      </label>
      <select
        aria-label={t('Filter Jira project')}
        value={projectId}
        onChange={event => onProject(event.target.value)}
      >
        <option value="">{t('All local projects')}</option>
        {projects.map(project => (
          <option key={project.id} value={project.id}>
            {project.name}
          </option>
        ))}
      </select>
      <select
        aria-label={t('Filter Jira repository')}
        value={repositoryId}
        onChange={event => onRepository(event.target.value)}
      >
        <option value="">{t('All repositories')}</option>
        {repositories.map(repository => (
          <option key={repository.id} value={repository.id}>
            {lastPathSegment(repository.path)}
          </option>
        ))}
      </select>
      <select
        aria-label={t('Filter Codex session')}
        value={sessionId}
        onChange={event => onSession(event.target.value)}
      >
        <option value="">{t('All Codex sessions')}</option>
        {sessions.map(session => (
          <option key={session.id} value={session.id}>
            {session.title}
          </option>
        ))}
      </select>
      <input
        aria-label={t('Filter by Jira status')}
        value={status}
        onChange={event => onStatus(event.target.value)}
        placeholder={t('Status')}
      />
    </div>
  )
}

function IssueContent(props: {
  linkFeedback: LinkFeedbackState | null
  connection?: JiraConnection
  issues: JiraIssue[]
  selectedIssue: JiraIssue | null
  onSelect: (issue: JiraIssue) => void
  projects: LocalProject[]
  repositories: LocalRepository[]
  sessions: LocalSession[]
  busy: boolean
  linkProjectId: string
  linkRepositoryId: string
  linkSessionId: string
  onLinkProject: (value: string) => void
  onLinkRepository: (value: string) => void
  onLinkSession: (value: string) => void
  onLink: (event: FormEvent) => void
  onCloseDetail: () => void
  onConnect: () => void
}) {
  const { t } = useLanguage()

  if (!props.connection) {
    return (
      <div className="jira-empty">
        <h2>{t('Connect a Jira Cloud site')}</h2>
        <p>{t('Use a read-only API token. No Jira changes are made by this integration.')}</p>
        <button type="button" className="primary-button" onClick={props.onConnect}>
          {t('Connect Jira Cloud')}
        </button>
      </div>
    )
  }

  return (
    <>
      {props.issues.length === 0 ? (
        <div className="jira-empty">
          <h2>{t('No cached tasks')}</h2>
          <p>
            {t(
              'Test the connection and synchronize tasks assigned to or reported by your Jira user, or fetch a task by key.',
            )}
          </p>
        </div>
      ) : (
        <IssueList issues={props.issues} selectedIssueId={props.selectedIssue?.id} onSelect={props.onSelect} />
      )}
      {props.selectedIssue && (
        <IssueDetail
          linkFeedback={props.linkFeedback}
          issue={props.selectedIssue}
          projects={props.projects}
          repositories={props.repositories}
          sessions={props.sessions}
          busy={props.busy}
          linkProjectId={props.linkProjectId}
          linkRepositoryId={props.linkRepositoryId}
          linkSessionId={props.linkSessionId}
          onLinkProject={props.onLinkProject}
          onLinkRepository={props.onLinkRepository}
          onLinkSession={props.onLinkSession}
          onLink={props.onLink}
          onClose={props.onCloseDetail}
        />
      )}
    </>
  )
}

function IssueList({
  issues,
  selectedIssueId,
  onSelect,
}: {
  issues: JiraIssue[]
  selectedIssueId?: string
  onSelect: (issue: JiraIssue) => void
}) {
  const { t, locale } = useLanguage()

  return (
    <div className="jira-issue-list">
      {issues.map(issue => (
        <button
          type="button"
          className={`jira-issue-row ${selectedIssueId === issue.id ? 'selected' : ''}`}
          key={issue.id}
          onClick={() => onSelect(issue)}
        >
          <span className="jira-issue-key">{issue.issueKey}</span>
          <strong>{issue.summary}</strong>
          <span>
            {issue.projectKey ?? '—'} · {issue.statusName ?? t('Unknown status')}
          </span>
          <small>
            {issue.assigneeDisplayName
              ? t('Assigned to {0}', issue.assigneeDisplayName)
              : issue.reporterDisplayName
                ? t('Reported by {0}', issue.reporterDisplayName)
                : t('Manually linked')}{' '}
            ·{' '}
            {issue.isStale
              ? t('Cached · may be stale')
              : t('Updated {0}', issue.jiraUpdatedAtUtc ? new Date(issue.jiraUpdatedAtUtc).toLocaleDateString(locale) : 'unknown')}
          </small>
        </button>
      ))}
    </div>
  )
}

function IssueDetail({
  linkFeedback,
  issue,
  projects,
  repositories,
  sessions,
  busy,
  linkProjectId,
  linkRepositoryId,
  linkSessionId,
  onLinkProject,
  onLinkRepository,
  onLinkSession,
  onLink,
  onClose,
}: {
  linkFeedback: LinkFeedbackState | null
  issue: JiraIssue
  projects: LocalProject[]
  repositories: LocalRepository[]
  sessions: LocalSession[]
  busy: boolean
  linkProjectId: string
  linkRepositoryId: string
  linkSessionId: string
  onLinkProject: (value: string) => void
  onLinkRepository: (value: string) => void
  onLinkSession: (value: string) => void
  onLink: (event: FormEvent) => void
  onClose: () => void
}) {
  const { t, locale } = useLanguage()

  const projectNames = issue.projectIds
    .map(id => projects.find(project => project.id === id)?.name)
    .filter(Boolean)
    .join(', ')

  return (
    <article className="jira-detail">
      <header>
        <div>
          <span className="jira-issue-key">{issue.issueKey}</span>{' '}
          <span className={`jira-state ${issue.isStale ? 'offline' : 'connected'}`}>
            {issue.isStale ? t('STALE CACHE') : (issue.statusName ?? t('Jira issue'))}
          </span>
          <h2>{issue.summary}</h2>
          <p>
            {issue.projectKey} · {issue.issueTypeName ?? t('Issue type unknown')} ·{' '}
            {issue.jiraUpdatedAtUtc ? new Date(issue.jiraUpdatedAtUtc).toLocaleString(locale) : t('No Jira update date')}
          </p>
        </div>
        <button type="button" className="text-button" onClick={onClose}>
          {t('Close detail')}
        </button>
      </header>
      <dl>
        <dt>{t('Assignee')}</dt>
        <dd>{issue.assigneeDisplayName ?? t('Unassigned')}</dd>
        <dt>{t('Reporter')}</dt>
        <dd>{issue.reporterDisplayName ?? t('Unknown')}</dd>
        <dt>{t('Description')}</dt>
        <dd className="jira-description">{issue.descriptionText ?? t('No description')}</dd>
        <dt>{t('Local associations')}</dt>
        <dd>
          {projectNames || t('No project')} · {issue.repositoryIds.length} {t('repositories ·')}{' '}
          {issue.workSessionIds.length} {t('Codex sessions')}
        </dd>
      </dl>
      <AssociationForm
        linkFeedback={linkFeedback}
        issue={issue}
        projects={projects}
        repositories={repositories}
        sessions={sessions}
        busy={busy}
        projectId={linkProjectId}
        repositoryId={linkRepositoryId}
        sessionId={linkSessionId}
        onProject={onLinkProject}
        onRepository={onLinkRepository}
        onSession={onLinkSession}
        onSubmit={onLink}
      />
    </article>
  )
}

function AssociationForm({
  linkFeedback,
  issue,
  projects,
  repositories,
  sessions,
  busy,
  projectId,
  repositoryId,
  sessionId,
  onProject,
  onRepository,
  onSession,
  onSubmit,
}: {
  linkFeedback: LinkFeedbackState | null
  issue: JiraIssue
  projects: LocalProject[]
  repositories: LocalRepository[]
  sessions: LocalSession[]
  busy: boolean
  projectId: string
  repositoryId: string
  sessionId: string
  onProject: (value: string) => void
  onRepository: (value: string) => void
  onSession: (value: string) => void
  onSubmit: (event: FormEvent) => void
}) {
  const { t } = useLanguage()

  const alreadyLinked = Boolean(
    (projectId && issue.projectIds.includes(projectId)) ||
      (repositoryId && issue.repositoryIds.includes(repositoryId)) ||
      (sessionId && issue.workSessionIds.includes(sessionId)),
  )

  return (
    <form className="jira-link-form" onSubmit={onSubmit}>
      <h3>{t('Add local association')}</h3>
      <select
        disabled={busy}
        aria-label={t('Associate with local project')}
        value={projectId}
        onChange={event => onProject(event.target.value)}
      >
        <option value="">{t('Project')}</option>
        {projects.map(project => (
          <option key={project.id} value={project.id}>
            {project.name}
          </option>
        ))}
      </select>
      <select
        disabled={busy}
        aria-label={t('Associate with repository')}
        value={repositoryId}
        onChange={event => onRepository(event.target.value)}
      >
        <option value="">{t('Repository')}</option>
        {repositories.map(repository => (
          <option key={repository.id} value={repository.id}>
            {lastPathSegment(repository.path)}
          </option>
        ))}
      </select>
      <select
        disabled={busy}
        aria-label={t('Associate with Codex session')}
        value={sessionId}
        onChange={event => onSession(event.target.value)}
      >
        <option value="">{t('Codex session')}</option>
        {sessions.map(session => (
          <option key={session.id} value={session.id}>
            {session.title} · {session.projectNameSnapshot}
          </option>
        ))}
      </select>
      <button
        type="submit"
        className="secondary-button"
        disabled={busy || alreadyLinked || (!projectId && !repositoryId && !sessionId)}
        aria-label={t(alreadyLinked ? 'Linked' : 'Link {0} locally', issue.issueKey)}
      >
        {t(alreadyLinked ? 'Linked' : 'Link locally')}
      </button>
      <LinkFeedback feedback={linkFeedback} scope={`jira-issue-${issue.id}`} />
    </form>
  )
}

function lastPathSegment(path: string) {
  return path.split(/[\\/]/).filter(Boolean).at(-1) ?? path
}

function errorText(reason: unknown) {
  return reason instanceof Error ? reason.message : 'An unexpected error occurred.'
}
