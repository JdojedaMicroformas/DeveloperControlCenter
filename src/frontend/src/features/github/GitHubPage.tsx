import { useLanguage } from '../../shared/language'
import { useProjectContext } from '../../shared/projectContext'
import { LinkFeedback } from '../../shared/LinkFeedback'
import { useLinkFeedback } from '../../shared/useLinkFeedback'
import { Modal } from '../../shared/ui/Modal'
import { CloseIcon } from '../../shared/ui/Icons'
import { useCallback, useEffect, useMemo, useState, type FormEvent } from 'react'
import {
  githubApi,
  type CatalogRepository,
  type Installation,
  type Item,
  type JiraAssociation,
  type Project,
  type ProjectLocalRepository,
  type RepositoryCatalogPage,
  type SyncJobStatus,
  type SyncOperation,
  type SyncRun,
  type SyncStatus,
  type SyncSummary,
} from './api'
import './github.css'

const pageSize = 50
const activeJobStates = ['Queued', 'Running', 'CancelRequested']

export function GitHubPage() {
  const { t, locale } = useLanguage()
  const { activeProjectId, setActiveProjectId } = useProjectContext()

  const [installations, setInstallations] = useState<Installation[]>([])
  const [projects, setProjects] = useState<Project[]>([])
  const [installationId, setInstallationId] = useState('')
  const catalogProjectId = activeProjectId
  const [linkProjectId, setLinkProjectId] = useState('')
  const [search, setSearch] = useState('')
  const [visibility, setVisibility] = useState('')
  const [monitorFilter, setMonitorFilter] = useState('')
  const [availability, setAvailability] = useState('true')
  const [stale, setStale] = useState('')
  const [archived, setArchived] = useState('')
  const [pageNumber, setPageNumber] = useState(1)
  const [catalog, setCatalog] = useState<RepositoryCatalogPage | null>(null)
  const [selectedIds, setSelectedIds] = useState<number[]>([])
  const [expandedId, setExpandedId] = useState<number | null>(null)
  const [localLinks, setLocalLinks] = useState<ProjectLocalRepository[]>([])
  const [localRepositoryId, setLocalRepositoryId] = useState('')
  const [activity, setActivity] = useState<Record<number, Item[]>>({})
  const [jiraAssociations, setJiraAssociations] = useState<Record<number, JiraAssociation[]>>({})
  const [status, setStatus] = useState<SyncStatus | null>(null)
  const [diagnosticsOpen, setDiagnosticsOpen] = useState(false)
  const [diagnosticRuns, setDiagnosticRuns] = useState<SyncRun[]>([])
  const [diagnosticSummary, setDiagnosticSummary] = useState<SyncSummary | null>(null)
  const [activeRunId, setActiveRunId] = useState('')
  const [syncJob, setSyncJob] = useState<SyncJobStatus | null>(null)
  const [diagnosticOperations, setDiagnosticOperations] = useState<SyncOperation[]>([])
  const [actionBusy, setBusy] = useState(false)
  const { feedback, saveLink } = useLinkFeedback()
  const busy = actionBusy || feedback?.phase === 'saving'
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')
  const [name, setName] = useState('')
  const [appId, setAppId] = useState('')
  const [remoteInstallationId, setRemoteInstallationId] = useState('')
  const [privateKeyPem, setPrivateKeyPem] = useState('')
  const [showAddModal, setShowAddModal] = useState(false)
  const [confirmAction, setConfirmAction] = useState<'fullSync' | 'removeConnection' | null>(null)

  useEffect(() => {
    if (!notice) return
    const timer = window.setTimeout(() => setNotice(''), 4500)
    return () => window.clearTimeout(timer)
  }, [notice])

  const loadCatalog = useCallback(async () => {
    if (!installationId) {
      setCatalog(null)
      return
    }
    const result = await githubApi.catalog(installationId, {
      search: search.trim() || undefined,
      isPrivate: visibility ? visibility === 'private' : undefined,
      isMonitored: monitorFilter ? monitorFilter === 'monitored' : undefined,
      projectId: catalogProjectId || undefined,
      isStale: stale ? stale === 'stale' : undefined,
      isArchived: archived ? archived === 'archived' : undefined,
      isAvailable: availability ? availability === 'true' : undefined,
      page: pageNumber,
      pageSize,
    })
    setCatalog(result)
  }, [installationId, search, visibility, monitorFilter, catalogProjectId, stale, archived, availability, pageNumber])

  useEffect(() => {
    let active = true
    void Promise.all([githubApi.installations(), githubApi.projects()])
      .then(([nextInstallations, nextProjects]) => {
        if (!active) return
        setInstallations(nextInstallations)
        setProjects(nextProjects)
        setInstallationId(current => current || nextInstallations[0]?.id || '')
      })
      .catch(reason => {
        if (active) setError(message(reason))
      })
    return () => {
      active = false
    }
  }, [])

  useEffect(() => {
    const timer = window.setTimeout(() => {
      void loadCatalog().catch(reason => setError(message(reason)))
    }, 180)
    return () => window.clearTimeout(timer)
  }, [loadCatalog])

  useEffect(() => {
    if (!installationId) return
    void githubApi.syncStatus(installationId).then(setStatus).catch(() => setStatus(null))
    void githubApi.latestSyncJob(installationId).then(job => setSyncJob(job ?? null)).catch(() => undefined)
  }, [installationId, catalog?.summary.monitored, catalog?.summary.stale])

  const visibleIds = useMemo(
    () => catalog?.items.filter(item => item.isAvailableInInstallation).map(item => item.gitHubId) ?? [],
    [catalog],
  )
  const allVisibleSelected = visibleIds.length > 0 && visibleIds.every(id => selectedIds.includes(id))

  function updateSelection(ids: number[], selected: boolean) {
    const next = selected ? [...new Set([...selectedIds, ...ids])] : selectedIds.filter(id => !ids.includes(id))
    if (next.length > 300) {
      setError(t('La selección de sincronización admite hasta 300 repositorios.'))
      return
    }
    setSelectedIds(next)
  }

  const refresh = useCallback(async () => {
    setError('')
    await loadCatalog()
    if (installationId) setStatus(await githubApi.syncStatus(installationId))
  }, [loadCatalog, installationId])

  async function action(work: () => Promise<unknown>, success: string) {
    setBusy(true)
    setError('')
    setNotice('')
    try {
      await work()
      setNotice(success)
      await refresh()
    } catch (reason) {
      setError(message(reason))
    } finally {
      setBusy(false)
    }
  }

  async function startSync(mode: string, ids?: number[], project?: string) {
    if (!installationId || (syncJob && activeJobStates.includes(syncJob.job.state))) return
    setBusy(true)
    setError('')
    setNotice('')
    try {
      const job = project
        ? await githubApi.startProjectSync(installationId, project)
        : await githubApi.startSync(installationId, mode, ids)
      setSyncJob({ job, progress: null })
      setNotice(t('Sincronización aceptada; puedes continuar usando DCC mientras se procesa.'))
    } catch (reason) {
      setError(message(reason))
    } finally {
      setBusy(false)
    }
  }

  async function retryPreviousSync() {
    if (!syncJob || !installationId || activeJobStates.includes(syncJob.job.state)) return
    setBusy(true)
    setError('')
    setNotice('')
    try {
      const job = await githubApi.retrySyncJob(syncJob.job.jobId)
      setSyncJob({ job, progress: null })
      setNotice(t('Se creó una nueva ejecución con el alcance guardado.'))
    } catch (reason) {
      setError(message(reason))
    } finally {
      setBusy(false)
    }
  }

  async function removeConnection() {
    if (!installationId) return
    setBusy(true)
    setError('')
    setNotice('')
    try {
      await githubApi.remove(installationId)
      const remaining = installations.filter(item => item.id !== installationId)
      setInstallations(remaining)
      setInstallationId(remaining[0]?.id ?? '')
      setStatus(null)
      setCatalog(null)
      setExpandedId(null)
      selectLinkProject('')
      setNotice(t('Conexión local, credencial y caché de la instalación eliminadas.'))
    } catch (reason) {
      setError(message(reason))
    } finally {
      setBusy(false)
    }
  }

  async function saveConnection(event: FormEvent) {
    event.preventDefault()
    await action(async () => {
      const saved = await githubApi.save({
        name,
        appId: Number(appId),
        installationId: Number(remoteInstallationId),
        privateKeyPem,
      })
      const nextInstallations = await githubApi.installations()
      setInstallations(nextInstallations)
      setPrivateKeyPem('')
      setName('')
      setAppId('')
      setRemoteInstallationId('')
      setInstallationId(saved.id)
      setExpandedId(null)
      selectLinkProject('')
      setShowAddModal(false)
    }, t('Conexión guardada. La clave privada se conserva en Windows Credential Manager.'))
  }

  function selectLinkProject(nextProjectId: string) {
    setLinkProjectId(nextProjectId)
    setLocalLinks([])
    setLocalRepositoryId('')
  }

  function openLinks(repository: CatalogRepository) {
    setExpandedId(current => (current === repository.gitHubId ? null : repository.gitHubId))
    selectLinkProject('')
  }

  const selectedLocalRepository = localLinks.find(local => local.id === localRepositoryId)

  async function linkRepository(repository: CatalogRepository) {
    const local = selectedLocalRepository
    if (!local || local.isLinked || busy) return
    const scope = `gh-local-${repository.gitHubId}-${linkProjectId}-${local.id}`
    const saved = await saveLink(scope, local.path, () =>
      githubApi.linkForInstallation(installationId, repository.gitHubId, local.id),
    )
    if (!saved) return
    setLocalLinks(current => current.map(item => (item.id === local.id ? { ...item, isLinked: true } : item)))
    void loadCatalog().catch(reason => setError(message(reason)))
  }

  async function updateJiraLink(repositoryId: number, link: JiraAssociation, state: 'Confirmed' | 'Dismissed') {
    if (busy) return
    const saved = await saveLink(
      `gh-jira-${repositoryId}-${link.id}`,
      link.jiraKey,
      () => githubApi.setJira(repositoryId, link.jiraIssueId, state),
      state === 'Dismissed',
    )
    if (saved) {
      setJiraAssociations(current => ({
        ...current,
        [repositoryId]: current[repositoryId]?.map(item => (item.id === link.id ? { ...item, state } : item)) ?? [],
      }))
    }
  }

  useEffect(() => {
    if (!installationId || expandedId === null || !linkProjectId) return
    let active = true
    void githubApi
      .projectRepositories(linkProjectId, expandedId)
      .then(repositories => {
        if (active) setLocalLinks(repositories)
      })
      .catch(reason => {
        if (active) setError(message(reason))
      })
    return () => {
      active = false
    }
  }, [installationId, expandedId, linkProjectId])

  const loadDiagnostics = useCallback(async () => {
    if (!installationId) return
    setError('')
    try {
      const [runs, summary] = await Promise.all([
        githubApi.syncRuns(installationId),
        githubApi.syncSummary(installationId),
      ])
      setDiagnosticRuns(runs)
      setDiagnosticSummary(summary)
      setDiagnosticsOpen(true)
    } catch (reason) {
      setError(message(reason))
    }
  }, [installationId])

  useEffect(() => {
    if (!syncJob || !activeJobStates.includes(syncJob.job.state)) return
    const timer = window.setTimeout(() => {
      void githubApi
        .syncJob(syncJob.job.jobId)
        .then(job => {
          setSyncJob(job)
          if (!activeJobStates.includes(job.job.state)) {
            void refresh()
            void loadDiagnostics()
          }
        })
        .catch(reason => setError(message(reason)))
    }, 1500)
    return () => window.clearTimeout(timer)
  }, [syncJob, refresh, loadDiagnostics])

  async function showRun(runId: string) {
    setActiveRunId(runId)
    setError('')
    try {
      const result = await githubApi.syncOperations(runId)
      setDiagnosticOperations(result.items)
    } catch (reason) {
      setError(message(reason))
      setDiagnosticOperations([])
    }
  }

  async function loadActivity(repositoryId: number) {
    setError('')
    try {
      const [repositories, associations] = await Promise.all([
        githubApi.repositories({ installationId, githubRepositoryId: String(repositoryId) }),
        githubApi.jiraLinks(repositoryId),
      ])
      setActivity(current => ({ ...current, [repositoryId]: repositories[0]?.items ?? [] }))
      setJiraAssociations(current => ({ ...current, [repositoryId]: associations }))
    } catch (reason) {
      setError(message(reason))
    }
  }

  return (
    <main className="github-page">
      <header className="github-heading">
        <div>
          <p className="eyebrow">{t('READ ONLY INTEGRATION')}</p>
          <h1>GitHub</h1>
          <p>
            {t(
              'Descubre repositorios autorizados y elige cuáles monitorear. La actividad detallada se consulta solo para el alcance seleccionado.',
            )}
          </p>
        </div>
        <div className="github-heading-actions">
          <span className="local-badge">{t('CACHÉ LOCAL')}</span>
          <button type="button" className="primary-button" onClick={() => setShowAddModal(true)}>
            ＋ {t('Agregar GitHub App')}
          </button>
        </div>
      </header>

      <section className="panel gh-connection-panel">
        <div className="panel-heading">
          <div>
            <p className="eyebrow">{t('CONEXIÓN')}</p>
            <h2>GitHub App</h2>
          </div>
          <span>{status?.connectionState ?? t('Sin conexión seleccionada')}</span>
        </div>
        <div className="gh-installation-controls">
          <label>
            {t('Instalación')}
            <select
              aria-label={t('Instalación GitHub')}
              value={installationId}
              onChange={event => {
                setInstallationId(event.target.value)
                setStatus(null)
                setPageNumber(1)
                setSelectedIds([])
                setExpandedId(null)
                selectLinkProject('')
              }}
            >
              <option value="">{t('Selecciona una instalación')}</option>
              {installations.map(item => (
                <option key={item.id} value={item.id}>
                  {item.name} · {item.accountLogin ?? t('Installation {0}', item.installationId)}
                </option>
              ))}
            </select>
          </label>
          <button
            type="button"
            disabled={!installationId || busy || status?.isRunning}
            onClick={() => void action(() => githubApi.test(installationId), t('Acceso validado.'))}
          >
            {t('Test access')}
          </button>
          <button
            type="button"
            disabled={!installationId || busy || status?.isRunning}
            onClick={() => void startSync('discover')}
          >
            {t('Discover repositories')}
          </button>
          <button
            type="button"
            disabled={!installationId || busy || status?.isRunning || !catalog?.summary.monitored}
            onClick={() => void startSync('monitored')}
          >
            {t('Sync monitored (')}
            {catalog?.summary.monitored ?? 0})
          </button>
          <button
            type="button"
            disabled={!installationId || busy || status?.isRunning}
            onClick={() => setConfirmAction('fullSync')}
          >
            {t('Sync global')}
          </button>
          <button
            type="button"
            disabled={!installationId || busy || status?.isRunning || !status?.staleRepositoryCount}
            onClick={() => void startSync('retry-stale')}
          >
            {t('Reintentar stale (')}
            {status?.staleRepositoryCount ?? 0})
          </button>
          <button type="button" disabled={!installationId || busy} onClick={() => void loadDiagnostics()}>
            {t('Diagnóstico')}
          </button>
          <button
            type="button"
            disabled={!installationId || busy || status?.isRunning}
            className="danger-link"
            onClick={() => setConfirmAction('removeConnection')}
          >
            {t('Eliminar conexión')}
          </button>
        </div>

        {status && (
          <div className="gh-status-strip">
            <span>
              {t('Último resultado global:')}{' '}
              <b>{status.latestGlobalSyncState ? t(status.latestGlobalSyncState) : t('Sin sincronización')}</b>
            </span>
            <span>
              {t('Éxito global:')}{' '}
              <b>
                {status.lastGlobalSyncSuccessAtUtc
                  ? new Date(status.lastGlobalSyncSuccessAtUtc).toLocaleString(locale)
                  : '—'}
              </b>
            </span>
            <span>
              {t('Stale:')} <b>{status.staleRepositoryCount}</b>
            </span>
            {status.isRunning && <b role="status">{t('Sincronización activa')}</b>}
          </div>
        )}

        {syncJob && activeJobStates.includes(syncJob.job.state) && (
          <section className="gh-sync-progress" aria-live="polite">
            <strong>
              {t('Sincronización')}{' '}
              {syncJob.job.state === 'Queued'
                ? t('en cola')
                : syncJob.job.state === 'CancelRequested'
                  ? t('cancelando')
                  : t('en proceso')}{' '}
              · {t(syncJob.job.mode)}
            </strong>
            <span>
              {t('Solicitada')} {new Date(syncJob.job.requestedAtUtc).toLocaleTimeString(locale)}
            </span>
            {syncJob.progress && (
              <>
                <span>
                  {syncJob.progress.repositoriesSucceeded}/{syncJob.progress.repositoriesDiscovered}{' '}
                  {t('correctos ·')} {syncJob.progress.repositoriesFailed} {t('fallidos ·')}{' '}
                  {syncJob.progress.repositoriesPending} {t('pendientes ·')}{' '}
                  {syncJob.progress.repositoriesInProgress} {t('en proceso')}
                </span>
                <span>
                  {syncJob.progress.httpRequestCount} {t('solicitudes HTTP ·')}{' '}
                  {syncJob.progress.durationMilliseconds ?? '—'} ms
                </span>
                {syncJob.progress.currentOperation && (
                  <span>
                    {t('Operación actual:')} {t(syncJob.progress.currentOperation)}
                    {syncJob.progress.currentRepositoryId
                      ? t('· repositorio {0}', syncJob.progress.currentRepositoryId)
                      : ''}
                  </span>
                )}
                {syncJob.progress.rateLimitResetAtUtc && (
                  <span>
                    {t('Rate limit hasta')} {new Date(syncJob.progress.rateLimitResetAtUtc).toLocaleTimeString(locale)}
                  </span>
                )}
              </>
            )}
            <button
              type="button"
              disabled={syncJob.job.state === 'CancelRequested'}
              onClick={() =>
                void githubApi
                  .cancelSyncJob(syncJob.job.jobId)
                  .then(() => {
                    setNotice(t('Cancelación solicitada; los repositorios completados se conservan.'))
                    void githubApi.syncJob(syncJob.job.jobId).then(setSyncJob)
                  })
                  .catch(reason => setError(message(reason)))
              }
            >
              {t('Cancelar')}
            </button>
          </section>
        )}

        {syncJob && !activeJobStates.includes(syncJob.job.state) && (
          <p className="gh-sync-result" role="status">
            {t('Última ejecución:')} {t(syncJob.job.state)}
            {syncJob.job.message ? ` · ${syncJob.job.message}` : ''}
            {['Interrupted', 'Failed', 'Cancelled', 'PartialSuccess'].includes(syncJob.job.state) && (
              <button type="button" disabled={busy} onClick={() => void retryPreviousSync()}>
                {t('Repetir alcance guardado')}
              </button>
            )}
          </p>
        )}
      </section>

      {diagnosticsOpen && (
        <section className="panel gh-diagnostics-panel">
          <div className="panel-heading">
            <div>
              <p className="eyebrow">{t('HISTORIAL LOCAL')}</p>
              <h2>{t('Diagnóstico de sincronización')}</h2>
            </div>
            <button type="button" onClick={() => void loadDiagnostics()}>
              {t('Actualizar')}
            </button>
          </div>
          {diagnosticSummary && (
            <div className="gh-catalog-summary">
              <span>
                {diagnosticSummary.runs} {t('ejecuciones')}
              </span>
              <span>
                {diagnosticSummary.partialRuns} {t('parciales')}
              </span>
              <span>
                {diagnosticSummary.failedRuns} {t('fallidas')}
              </span>
              <span>
                {diagnosticSummary.repositoriesFailed} {t('fallos repo')}
              </span>
              <span>
                {diagnosticSummary.httpRequests} {t('solicitudes')}
              </span>
            </div>
          )}
          <div className="gh-diagnostic-runs">
            {diagnosticRuns.map(run => (
              <button
                type="button"
                className={activeRunId === run.id ? 'active' : ''}
                key={run.id}
                onClick={() => void showRun(run.id)}
              >
                <b>
                  {t(run.state)} · {t(run.mode)}
                </b>
                <span>{new Date(run.startedAtUtc).toLocaleString(locale)}</span>
                <span>
                  {run.repositoriesSucceeded}/{run.repositoriesDiscovered} {t('correctos ·')}{' '}
                  {run.repositoriesFailed} {t('fallidos')}
                </span>
              </button>
            ))}
          </div>
          {activeRunId && (
            <div className="gh-diagnostic-operations">
              <h3>{t('Operaciones')}</h3>
              {diagnosticOperations.map(operation => (
                <article key={operation.id}>
                  <b>
                    {operation.repositoryName ?? t('Instalación')} · {t(operation.operation)}
                  </b>
                  <span>
                    {t(operation.result)} ·{' '}
                    {operation.httpStatusCode ? `HTTP ${operation.httpStatusCode}` : t('HTTP no disponible')} ·{' '}
                    {operation.durationMilliseconds} ms
                  </span>
                  {operation.safeMessage && <small>{operation.safeMessage}</small>}
                </article>
              ))}
            </div>
          )}
        </section>
      )}

      <section className="panel gh-catalog-panel">
        <div className="panel-heading">
          <div>
            <p className="eyebrow">{t('CATÁLOGO AUTORIZADO')}</p>
            <h2>{t('Repositorios')}</h2>
          </div>
          {catalog && (
            <span>
              {catalog.totalCount} {t('resultados')}
            </span>
          )}
        </div>
        {catalog && (
          <div className="gh-catalog-summary">
            <span>
              {catalog.summary.available} {t('disponibles')}
            </span>
            <span>
              {catalog.summary.monitored} {t('monitoreados')}
            </span>
            <span>
              {catalog.summary.linked} {t('vinculados')}
            </span>
            <span>{catalog.summary.stale} stale</span>
            <span>
              {catalog.summary.archived} {t('archivados')}
            </span>
            <span>
              {catalog.summary.unavailable} {t('no disponibles')}
            </span>
          </div>
        )}
        <div className="gh-catalog-filters">
          <label>
            {t('Buscar')}
            <input
              value={search}
              onChange={event => {
                setSearch(event.target.value)
                setPageNumber(1)
              }}
              placeholder={t('Nombre u organización')}
            />
          </label>
          <label>
            {t('Visibilidad')}
            <select
              value={visibility}
              onChange={event => {
                setVisibility(event.target.value)
                setPageNumber(1)
              }}
            >
              <option value="">{t('Todas')}</option>
              <option value="private">{t('Privado')}</option>
              <option value="public">{t('Público')}</option>
            </select>
          </label>
          <label>
            {t('Monitoreo')}
            <select
              value={monitorFilter}
              onChange={event => {
                setMonitorFilter(event.target.value)
                setPageNumber(1)
              }}
            >
              <option value="">{t('Todos')}</option>
              <option value="monitored">{t('Monitoreados')}</option>
              <option value="unmonitored">{t('No monitoreados')}</option>
            </select>
          </label>
          <label>
            {t('Disponibilidad')}
            <select
              value={availability}
              onChange={event => {
                setAvailability(event.target.value)
                setPageNumber(1)
              }}
            >
              <option value="true">{t('Disponibles')}</option>
              <option value="false">{t('No disponibles')}</option>
              <option value="">{t('Todas')}</option>
            </select>
          </label>
          <label>
            {t('Estado')}
            <select
              value={stale}
              onChange={event => {
                setStale(event.target.value)
                setPageNumber(1)
              }}
            >
              <option value="">{t('Todo estado')}</option>
              <option value="stale">{t('Stale')}</option>
              <option value="fresh">{t('Actualizado')}</option>
            </select>
          </label>
          <label>
            {t('Archivado')}
            <select
              value={archived}
              onChange={event => {
                setArchived(event.target.value)
                setPageNumber(1)
              }}
            >
              <option value="">{t('Todos')}</option>
              <option value="archived">{t('Archivados')}</option>
              <option value="active">{t('Activos')}</option>
            </select>
          </label>
          <label>
            {t('Proyecto')}
            <select
              value={catalogProjectId}
              onChange={event => {
                setActiveProjectId(event.target.value)
                setPageNumber(1)
              }}
            >
              <option value="">{t('Todos los proyectos')}</option>
              {projects.map(project => (
                <option key={project.id} value={project.id}>
                  {project.name}
                </option>
              ))}
            </select>
          </label>
        </div>

        <div className="gh-catalog-actions">
          <label>
            <input
              type="checkbox"
              checked={allVisibleSelected}
              onChange={event => updateSelection(visibleIds, event.target.checked)}
            />{' '}
            {t('Seleccionar página disponible')}
          </label>
          <span>
            {selectedIds.length}
            {t('/300 seleccionados')}
          </span>
          <button
            type="button"
            disabled={!installationId || busy || selectedIds.length === 0}
            onClick={() =>
              void action(
                () => githubApi.setMonitoring(installationId, selectedIds, true),
                t('{0} repositorios marcados para monitoreo.', selectedIds.length),
              )
            }
          >
            {t('Monitorear selección (')}
            {selectedIds.length})
          </button>
          <button
            type="button"
            disabled={!installationId || busy || selectedIds.length === 0}
            onClick={() =>
              void action(
                () => githubApi.setMonitoring(installationId, selectedIds, false),
                t('{0} repositorios retirados del monitoreo.', selectedIds.length),
              )
            }
          >
            {t('Dejar de monitorear')}
          </button>
          <button
            type="button"
            disabled={!installationId || busy || status?.isRunning || selectedIds.length === 0}
            onClick={() => void startSync('selected', selectedIds)}
          >
            {t('Sync selección')}
          </button>
        </div>

        {!installationId && <p className="github-empty">{t('Selecciona una instalación para consultar su catálogo.')}</p>}

        {catalog?.items.map(repository => (
          <article className="gh-catalog-repository" key={repository.gitHubId}>
            <label className="gh-repository-select">
              <input
                type="checkbox"
                disabled={
                  !repository.isAvailableInInstallation ||
                  (selectedIds.length >= 300 && !selectedIds.includes(repository.gitHubId))
                }
                checked={selectedIds.includes(repository.gitHubId)}
                onChange={event => updateSelection([repository.gitHubId], event.target.checked)}
              />
              <span className="sr-only">
                {t('Seleccionar')} {repository.fullName}
              </span>
            </label>
            <div className="gh-catalog-main">
              <div className="gh-catalog-title">
                <strong>{repository.fullName}</strong>
                {repository.isPrivate && <span>{t('Privado')}</span>}
                {repository.isArchived && <span>{t('Archivado')}</span>}
                {!repository.isAvailableInInstallation && <span className="gh-stale">{t('No disponible')}</span>}
                {repository.isStale && <span className="gh-stale">{t('Stale')}</span>}
              </div>
              <small>
                ID {repository.gitHubId} · {repository.defaultBranch ?? t('sin rama principal')} ·{' '}
                {repository.itemCount} {t('elementos cacheados')}
              </small>
              <small>
                {t('Descubierto:')}{' '}
                {repository.lastDiscoveredAtUtc ? new Date(repository.lastDiscoveredAtUtc).toLocaleString(locale) : '—'}{' '}
                {t('· Último sync:')}{' '}
                {repository.lastSuccessfulSyncAtUtc
                  ? new Date(repository.lastSuccessfulSyncAtUtc).toLocaleString(locale)
                  : '—'}
              </small>
              {repository.lastError && <small className="gh-error">{repository.lastError}</small>}
              {repository.linkedProjectNames.length > 0 && (
                <small>
                  {t('Proyectos:')} {repository.linkedProjectNames.join(', ')}
                </small>
              )}
            </div>
            <div className="gh-catalog-row-actions">
              <button
                type="button"
                disabled={busy || !repository.isAvailableInInstallation}
                onClick={() =>
                  void action(
                    () => githubApi.setMonitoring(installationId, [repository.gitHubId], !repository.isMonitored),
                    repository.isMonitored
                      ? t('Monitoreo desactivado; caché y asociaciones conservadas.')
                      : t('Repositorio agregado al monitoreo.'),
                  )
                }
              >
                {repository.isMonitored ? t('Monitoreado') : t('Monitorear')}
              </button>
              <button
                type="button"
                disabled={busy || !repository.isAvailableInInstallation}
                onClick={() => openLinks(repository)}
              >
                {expandedId === repository.gitHubId ? t('Cerrar vínculos') : t('Vincular local')}
              </button>
              <button
                type="button"
                disabled={!repository.itemCount}
                onClick={() => void loadActivity(repository.gitHubId)}
              >
                {t('Ver actividad')}
              </button>
              {repository.isStale && repository.isAvailableInInstallation && (
                <button
                  type="button"
                  disabled={busy || status?.isRunning}
                  onClick={() => void startSync('retry-selected', [repository.gitHubId])}
                >
                  {t('Reintentar')}
                </button>
              )}
            </div>

            {activity[repository.gitHubId] && (
              <div className="gh-activity-panel">
                <strong>{t('Actividad en caché')}</strong>
                {activity[repository.gitHubId].length === 0 && <span>{t('Sin actividad disponible.')}</span>}
                {activity[repository.gitHubId].map(item => (
                  <div className="gh-catalog-activity" key={`${item.kind}-${item.externalKey}`}>
                    <span>{item.kind}</span>
                    <span>{item.title ?? item.externalKey}</span>
                    <span>{item.state ?? '—'}</span>
                    {item.url && (
                      <a href={item.url} target="_blank" rel="noreferrer">
                        {t('Abrir')}
                      </a>
                    )}
                  </div>
                ))}
                {(jiraAssociations[repository.gitHubId] ?? []).map(link => (
                  <div className="gh-jira-link" key={link.id}>
                    <div className="gh-catalog-activity">
                      <b>{link.jiraKey}</b>
                      <span>{link.jiraIssue?.summary ?? link.evidence}</span>
                      <span>{t(link.state)}</span>
                      <button
                        type="button"
                        disabled={busy || link.state === 'Confirmed'}
                        onClick={() => void updateJiraLink(repository.gitHubId, link, 'Confirmed')}
                      >
                        {t('Confirmar')}
                      </button>
                      <button
                        type="button"
                        disabled={busy || link.state === 'Dismissed'}
                        onClick={() => void updateJiraLink(repository.gitHubId, link, 'Dismissed')}
                      >
                        {t('Descartar')}
                      </button>
                    </div>
                    <LinkFeedback feedback={feedback} scope={`gh-jira-${repository.gitHubId}-${link.id}`} />
                  </div>
                ))}
              </div>
            )}

            {expandedId === repository.gitHubId && (
              <div className="gh-local-link-editor">
                <label>
                  {t('Proyecto')}
                  <select disabled={busy} value={linkProjectId} onChange={event => selectLinkProject(event.target.value)}>
                    <option value="">{t('Selecciona proyecto')}</option>
                    {projects.map(project => (
                      <option key={project.id} value={project.id}>
                        {project.name}
                      </option>
                    ))}
                  </select>
                </label>
                <label>
                  {t('Repositorio local')}
                  <select
                    disabled={busy}
                    value={localRepositoryId}
                    onChange={event => setLocalRepositoryId(event.target.value)}
                  >
                    <option value="">{t('Selecciona repositorio')}</option>
                    {localLinks.map(local => (
                      <option key={local.id} value={local.id}>
                        {local.componentName ? `${local.componentName} · ` : ''}
                        {local.path}
                        {local.isLinked ? t('· vinculado') : ''}
                      </option>
                    ))}
                  </select>
                </label>
                <button
                  type="button"
                  disabled={!linkProjectId || !selectedLocalRepository || selectedLocalRepository.isLinked || busy}
                  onClick={() => void linkRepository(repository)}
                >
                  {selectedLocalRepository?.isLinked ? t('Linked') : t('Vincular')}
                </button>
                <button
                  type="button"
                  disabled={!linkProjectId || busy}
                  onClick={() => void startSync('Project', undefined, linkProjectId)}
                >
                  {t('Sync proyecto')}
                </button>
                <LinkFeedback
                  feedback={feedback}
                  scope={`gh-local-${repository.gitHubId}-${linkProjectId}-${localRepositoryId}`}
                />
                <small>{t('La vinculación no activa monitoreo automáticamente.')}</small>
              </div>
            )}
          </article>
        ))}

        {catalog && (
          <div className="gh-pagination">
            <button
              type="button"
              disabled={pageNumber <= 1 || busy}
              onClick={() => setPageNumber(current => current - 1)}
            >
              {t('Anterior')}
            </button>
            <span>
              {t('Página')} {catalog.page} · {catalog.totalCount} {t('repositorios')}
            </span>
            <button
              type="button"
              disabled={pageNumber * pageSize >= catalog.totalCount || busy}
              onClick={() => setPageNumber(current => current + 1)}
            >
              {t('Siguiente')}
            </button>
          </div>
        )}
      </section>

      <Modal
        open={showAddModal}
        eyebrow={t('CONEXIÓN')}
        title={t('Agregar GitHub App')}
        description={t(
          'Se envía a la API local para guardarse en Windows Credential Manager. No se devuelve ni se persiste en SQLite.',
        )}
        closeLabel={t('Close dialog')}
        onClose={() => setShowAddModal(false)}
      >
        <form className="ui-modal-form" onSubmit={event => void saveConnection(event)}>
          <label>
            {t('Nombre')}
            <input required maxLength={160} value={name} onChange={event => setName(event.target.value)} />
          </label>
          <div className="gh-numbers">
            <label>
              {t('App ID')}
              <input required type="number" min="1" value={appId} onChange={event => setAppId(event.target.value)} />
            </label>
            <label>
              {t('Installation ID')}
              <input
                required
                type="number"
                min="1"
                value={remoteInstallationId}
                onChange={event => setRemoteInstallationId(event.target.value)}
              />
            </label>
          </div>
          <label>
            {t('Clave privada PEM')}
            <textarea
              className="gh-pem-input"
              required
              rows={4}
              autoComplete="off"
              value={privateKeyPem}
              onChange={event => setPrivateKeyPem(event.target.value)}
            />
          </label>
          <div className="ui-modal-actions">
            <button type="button" className="secondary-button" onClick={() => setShowAddModal(false)}>
              {t('Cancel')}
            </button>
            <button type="submit" className="primary-button" disabled={busy}>
              {t('Guardar conexión')}
            </button>
          </div>
        </form>
      </Modal>

      <Modal
        open={confirmAction !== null}
        eyebrow="GitHub App"
        title={confirmAction === 'removeConnection' ? t('Remove GitHub connection') : t('Confirm global sync')}
        description={
          confirmAction === 'removeConnection'
            ? t(
                'Eliminar la conexión local, la credencial de Windows Credential Manager y la caché local de esta instalación?',
              )
            : t(
                'Sync global consultará todos los repositorios autorizados ({0}). ¿Continuar?',
                installations.find(item => item.id === installationId)?.repositoryCount ?? 0,
              )
        }
        closeLabel={t('Close dialog')}
        onClose={() => setConfirmAction(null)}
      >
        <div className="ui-modal-actions">
          <button type="button" className="secondary-button" onClick={() => setConfirmAction(null)}>
            {t('Cancel')}
          </button>
          <button
            type="button"
            className={confirmAction === 'removeConnection' ? 'alerts-button danger-solid' : 'primary-button'}
            disabled={busy}
            onClick={() => {
              const actionKind = confirmAction
              setConfirmAction(null)
              if (actionKind === 'removeConnection') void removeConnection()
              else if (actionKind === 'fullSync') void startSync('full')
            }}
          >
            {t('Confirm')}
          </button>
        </div>
      </Modal>

      {error && (
        <div className="github-message error" role="alert">
          <span>{error}</span>
          <button
            type="button"
            className="gh-toast-close"
            aria-label={t('Dismiss notification')}
            onClick={() => setError('')}
          >
            <CloseIcon size={14} />
          </button>
        </div>
      )}
      {notice && (
        <div className="github-message success" role="status">
          <span>{notice}</span>
          <button
            type="button"
            className="gh-toast-close"
            aria-label={t('Dismiss notification')}
            onClick={() => setNotice('')}
          >
            <CloseIcon size={14} />
          </button>
        </div>
      )}
    </main>
  )
}

function message(error: unknown) {
  return error instanceof Error ? error.message : 'GitHub request failed.'
}
