import { useCallback, useEffect, useMemo, useState, type FormEvent } from 'react'
import { githubApi, type CatalogRepository, type Installation, type Item, type JiraAssociation, type Project, type ProjectLocalRepository, type RepositoryCatalogPage, type SyncJobStatus, type SyncOperation, type SyncRun, type SyncStatus, type SyncSummary } from './api'
import './github.css'

const pageSize = 50
const activeJobStates = ['Queued', 'Running', 'CancelRequested']

export function GitHubPage() {
  const [installations, setInstallations] = useState<Installation[]>([])
  const [projects, setProjects] = useState<Project[]>([])
  const [installationId, setInstallationId] = useState('')
  const [projectId, setProjectId] = useState('')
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
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')
  const [name, setName] = useState('')
  const [appId, setAppId] = useState('')
  const [remoteInstallationId, setRemoteInstallationId] = useState('')
  const [privateKeyPem, setPrivateKeyPem] = useState('')

  const loadCatalog = useCallback(async () => {
    if (!installationId) { setCatalog(null); return }
    const result = await githubApi.catalog(installationId, {
      search: search.trim() || undefined,
      isPrivate: visibility ? visibility === 'private' : undefined,
      isMonitored: monitorFilter ? monitorFilter === 'monitored' : undefined,
      projectId: projectId || undefined,
      isStale: stale ? stale === 'stale' : undefined,
      isArchived: archived ? archived === 'archived' : undefined,
      isAvailable: availability ? availability === 'true' : undefined,
      page: pageNumber,
      pageSize,
    })
    setCatalog(result)
  }, [installationId, search, visibility, monitorFilter, projectId, stale, archived, availability, pageNumber])

  useEffect(() => {
    let active = true
    void Promise.all([githubApi.installations(), githubApi.projects()]).then(([nextInstallations, nextProjects]) => {
      if (!active) return
      setInstallations(nextInstallations)
      setProjects(nextProjects)
      setInstallationId(current => current || nextInstallations[0]?.id || '')
    }).catch(reason => { if (active) setError(message(reason)) })
    return () => { active = false }
  }, [])
  useEffect(() => { const timer = window.setTimeout(() => { void loadCatalog().catch(reason => setError(message(reason))) }, 180); return () => window.clearTimeout(timer) }, [loadCatalog])
  useEffect(() => {
    if (!installationId) return
    void githubApi.syncStatus(installationId).then(setStatus).catch(() => setStatus(null))
    void githubApi.latestSyncJob(installationId).then(job => setSyncJob(job ?? null)).catch(() => undefined)
  }, [installationId, catalog?.summary.monitored, catalog?.summary.stale])

  const visibleIds = useMemo(() => catalog?.items.filter(item => item.isAvailableInInstallation).map(item => item.gitHubId) ?? [], [catalog])
  const allVisibleSelected = visibleIds.length > 0 && visibleIds.every(id => selectedIds.includes(id))

  function updateSelection(ids: number[], selected: boolean) {
    const next = selected ? [...new Set([...selectedIds, ...ids])] : selectedIds.filter(id => !ids.includes(id))
    if (next.length > 300) { setError('La selección de sincronización admite hasta 300 repositorios.'); return }
    setSelectedIds(next)
  }

  const refresh = useCallback(async () => {
    setError('')
    await loadCatalog()
    if (installationId) setStatus(await githubApi.syncStatus(installationId))
  }, [loadCatalog, installationId])

  async function action(work: () => Promise<unknown>, success: string) {
    setBusy(true); setError(''); setNotice('')
    try { await work(); setNotice(success); await refresh() }
    catch (reason) { setError(message(reason)) }
    finally { setBusy(false) }
  }

  async function startSync(mode: string, ids?: number[], project?: string) {
    if (!installationId || syncJob && activeJobStates.includes(syncJob.job.state)) return
    setBusy(true); setError(''); setNotice('')
    try {
      const job = project ? await githubApi.startProjectSync(installationId, project) : await githubApi.startSync(installationId, mode, ids)
      setSyncJob({ job, progress: null }); setNotice('Sincronización aceptada; puedes continuar usando DCC mientras se procesa.')
    } catch (reason) { setError(message(reason)) }
    finally { setBusy(false) }
  }

  async function retryPreviousSync() {
    if (!syncJob || !installationId || activeJobStates.includes(syncJob.job.state)) return
    setBusy(true); setError(''); setNotice('')
    try {
      const job = await githubApi.retrySyncJob(syncJob.job.jobId)
      setSyncJob({ job, progress: null })
      setNotice('Se creó una nueva ejecución con el alcance guardado.')
    } catch (reason) { setError(message(reason)) }
    finally { setBusy(false) }
  }

  async function removeConnection() {
    if (!installationId) return
    setBusy(true); setError(''); setNotice('')
    try {
      await githubApi.remove(installationId)
      const remaining = installations.filter(item => item.id !== installationId)
      setInstallations(remaining); setInstallationId(remaining[0]?.id ?? ''); setStatus(null); setCatalog(null)
      setNotice('Conexión local, credencial y caché de la instalación eliminadas.')
    } catch (reason) { setError(message(reason)) }
    finally { setBusy(false) }
  }

  async function saveConnection(event: FormEvent) {
    event.preventDefault()
    await action(async () => {
      const saved = await githubApi.save({ name, appId: Number(appId), installationId: Number(remoteInstallationId), privateKeyPem })
      setPrivateKeyPem(''); setName(''); setAppId(''); setRemoteInstallationId(''); setInstallationId(saved.id)
    }, 'Conexión guardada. La clave privada se conserva en Windows Credential Manager.')
  }

  async function openLinks(repository: CatalogRepository) {
    setExpandedId(current => current === repository.gitHubId ? null : repository.gitHubId)
    setLocalLinks([]); setLocalRepositoryId('')
    if (projectId) {
      try { setLocalLinks(await githubApi.projectRepositories(projectId, repository.gitHubId)) }
      catch (reason) { setError(message(reason)) }
    }
  }

  const loadDiagnostics = useCallback(async () => {
    if (!installationId) return
    setError('')
    try {
      const [runs, summary] = await Promise.all([githubApi.syncRuns(installationId), githubApi.syncSummary(installationId)])
      setDiagnosticRuns(runs); setDiagnosticSummary(summary); setDiagnosticsOpen(true)
    } catch (reason) { setError(message(reason)) }
  }, [installationId])

  useEffect(() => {
    if (!syncJob || !activeJobStates.includes(syncJob.job.state)) return
    const timer = window.setTimeout(() => {
      void githubApi.syncJob(syncJob.job.jobId).then(job => {
        setSyncJob(job)
        if (!activeJobStates.includes(job.job.state)) { void refresh(); void loadDiagnostics() }
      }).catch(reason => setError(message(reason)))
    }, 1500)
    return () => window.clearTimeout(timer)
  }, [syncJob, refresh, loadDiagnostics])

  async function showRun(runId: string) {
    setActiveRunId(runId); setError('')
    try { const result = await githubApi.syncOperations(runId); setDiagnosticOperations(result.items) }
    catch (reason) { setError(message(reason)); setDiagnosticOperations([]) }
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
    } catch (reason) { setError(message(reason)) }
  }

  async function reloadProjectLinks(repositoryId: number, nextProjectId: string) {
    setProjectId(nextProjectId)
    setLocalLinks([]); setLocalRepositoryId('')
    if (!nextProjectId) return
    try { setLocalLinks(await githubApi.projectRepositories(nextProjectId, repositoryId)) }
    catch (reason) { setError(message(reason)) }
  }

  return <main className="github-page">
    <header className="github-heading"><div><p className="eyebrow">READ ONLY INTEGRATION</p><h1>GitHub</h1><p>Descubre repositorios autorizados y elige cuáles monitorear. La actividad detallada se consulta solo para el alcance seleccionado.</p></div><span className="local-badge">CACHÉ LOCAL</span></header>

    <section className="panel gh-connection-panel"><div className="panel-heading"><div><p className="eyebrow">CONEXIÓN</p><h2>GitHub App</h2></div><span>{status?.connectionState ?? 'Sin conexión seleccionada'}</span></div>
      <div className="gh-installation-controls"><label>Instalación<select aria-label="Instalación GitHub" value={installationId} onChange={event => { setInstallationId(event.target.value); setStatus(null); setPageNumber(1); setSelectedIds([]) }}><option value="">Selecciona una instalación</option>{installations.map(item => <option key={item.id} value={item.id}>{item.name} · {item.accountLogin ?? `Installation ${item.installationId}`}</option>)}</select></label>
        <button disabled={!installationId || busy || status?.isRunning} onClick={() => void action(() => githubApi.test(installationId), 'Acceso validado.')}>Test access</button>
        <button disabled={!installationId || busy || status?.isRunning} onClick={() => void startSync('discover')}>Discover repositories</button>
        <button disabled={!installationId || busy || status?.isRunning || !catalog?.summary.monitored} onClick={() => void startSync('monitored')}>Sync monitored ({catalog?.summary.monitored ?? 0})</button>
        <button disabled={!installationId || busy || status?.isRunning} onClick={() => { if (window.confirm(`Sync global consultará todos los repositorios autorizados (${installations.find(item => item.id === installationId)?.repositoryCount ?? 0}). ¿Continuar?`)) void startSync('full') }}>Sync global</button>
        <button disabled={!installationId || busy || status?.isRunning || !status?.staleRepositoryCount} onClick={() => void startSync('retry-stale')}>Reintentar stale ({status?.staleRepositoryCount ?? 0})</button>
        <button disabled={!installationId || busy} onClick={() => void loadDiagnostics()}>Diagnóstico</button>
        <button disabled={!installationId || busy || status?.isRunning} className="danger-link" onClick={() => { if (window.confirm('Eliminar la conexión local, la credencial de Windows Credential Manager y la caché local de esta instalación?')) void removeConnection() }}>Eliminar conexión</button>
      </div>
      {status && <div className="gh-status-strip"><span>Último resultado global: <b>{status.latestGlobalSyncState ?? 'Sin sincronización'}</b></span><span>Éxito global: <b>{status.lastGlobalSyncSuccessAtUtc ? new Date(status.lastGlobalSyncSuccessAtUtc).toLocaleString() : '—'}</b></span><span>Stale: <b>{status.staleRepositoryCount}</b></span>{status.isRunning && <b role="status">Sincronización activa</b>}</div>}
      {syncJob && activeJobStates.includes(syncJob.job.state) && <section className="gh-sync-progress" aria-live="polite"><strong>Sincronización {syncJob.job.state === 'Queued' ? 'en cola' : syncJob.job.state === 'CancelRequested' ? 'cancelando' : 'en proceso'} · {syncJob.job.mode}</strong><span>Solicitada {new Date(syncJob.job.requestedAtUtc).toLocaleTimeString()}</span>{syncJob.progress && <><span>{syncJob.progress.repositoriesSucceeded}/{syncJob.progress.repositoriesDiscovered} correctos · {syncJob.progress.repositoriesFailed} fallidos · {syncJob.progress.repositoriesPending} pendientes · {syncJob.progress.repositoriesInProgress} en proceso</span><span>{syncJob.progress.httpRequestCount} solicitudes HTTP · {syncJob.progress.durationMilliseconds ?? '—'} ms</span>{syncJob.progress.currentOperation && <span>Operación actual: {syncJob.progress.currentOperation}{syncJob.progress.currentRepositoryId ? ` · repositorio ${syncJob.progress.currentRepositoryId}` : ''}</span>}{syncJob.progress.rateLimitResetAtUtc && <span>Rate limit hasta {new Date(syncJob.progress.rateLimitResetAtUtc).toLocaleTimeString()}</span>}</>}<button disabled={syncJob.job.state === 'CancelRequested'} onClick={() => void githubApi.cancelSyncJob(syncJob.job.jobId).then(() => { setNotice('Cancelación solicitada; los repositorios completados se conservan.'); void githubApi.syncJob(syncJob.job.jobId).then(setSyncJob) }).catch(reason => setError(message(reason)))}>Cancelar</button></section>}
      {syncJob && !activeJobStates.includes(syncJob.job.state) && <p className="gh-sync-result" role="status">Última ejecución: {syncJob.job.state}{syncJob.job.message ? ` · ${syncJob.job.message}` : ''}{['Interrupted', 'Failed', 'Cancelled', 'PartialSuccess'].includes(syncJob.job.state) && <button disabled={busy} onClick={() => void retryPreviousSync()}>Repetir alcance guardado</button>}</p>}
      <details className="gh-add-connection"><summary>Agregar GitHub App</summary><form className="gh-form" onSubmit={event => void saveConnection(event)}><label>Nombre<input required maxLength={160} value={name} onChange={event => setName(event.target.value)} /></label><div className="gh-numbers"><label>App ID<input required type="number" min="1" value={appId} onChange={event => setAppId(event.target.value)} /></label><label>Installation ID<input required type="number" min="1" value={remoteInstallationId} onChange={event => setRemoteInstallationId(event.target.value)} /></label></div><label>Clave privada PEM<textarea required rows={4} autoComplete="off" value={privateKeyPem} onChange={event => setPrivateKeyPem(event.target.value)} /></label><small>Se envía a la API local para guardarse en Windows Credential Manager. No se devuelve ni se persiste en SQLite.</small><button disabled={busy}>Guardar conexión</button></form></details>
    </section>

    {diagnosticsOpen && <section className="panel gh-diagnostics-panel"><div className="panel-heading"><div><p className="eyebrow">HISTORIAL LOCAL</p><h2>Diagnóstico de sincronización</h2></div><button onClick={() => void loadDiagnostics()}>Actualizar</button></div>{diagnosticSummary && <div className="gh-catalog-summary"><span>{diagnosticSummary.runs} ejecuciones</span><span>{diagnosticSummary.partialRuns} parciales</span><span>{diagnosticSummary.failedRuns} fallidas</span><span>{diagnosticSummary.repositoriesFailed} fallos repo</span><span>{diagnosticSummary.httpRequests} solicitudes</span></div>}<div className="gh-diagnostic-runs">{diagnosticRuns.map(run => <button className={activeRunId === run.id ? 'active' : ''} key={run.id} onClick={() => void showRun(run.id)}><b>{run.state} · {run.mode}</b><span>{new Date(run.startedAtUtc).toLocaleString()}</span><span>{run.repositoriesSucceeded}/{run.repositoriesDiscovered} correctos · {run.repositoriesFailed} fallidos</span></button>)}</div>{activeRunId && <div className="gh-diagnostic-operations"><h3>Operaciones</h3>{diagnosticOperations.map(operation => <article key={operation.id}><b>{operation.repositoryName ?? 'Instalación'} · {operation.operation}</b><span>{operation.result} · {operation.httpStatusCode ? `HTTP ${operation.httpStatusCode}` : 'HTTP no disponible'} · {operation.durationMilliseconds} ms</span>{operation.safeMessage && <small>{operation.safeMessage}</small>}</article>)}</div>}</section>}

    <section className="panel gh-catalog-panel"><div className="panel-heading"><div><p className="eyebrow">CATÁLOGO AUTORIZADO</p><h2>Repositorios</h2></div>{catalog && <span>{catalog.totalCount} resultados</span>}</div>
      {catalog && <div className="gh-catalog-summary"><span>{catalog.summary.available} disponibles</span><span>{catalog.summary.monitored} monitoreados</span><span>{catalog.summary.linked} vinculados</span><span>{catalog.summary.stale} stale</span><span>{catalog.summary.archived} archivados</span><span>{catalog.summary.unavailable} no disponibles</span></div>}
      <div className="gh-catalog-filters"><label>Buscar<input value={search} onChange={event => { setSearch(event.target.value); setPageNumber(1) }} placeholder="Nombre u organización" /></label><label>Visibilidad<select value={visibility} onChange={event => { setVisibility(event.target.value); setPageNumber(1) }}><option value="">Todas</option><option value="private">Privado</option><option value="public">Público</option></select></label><label>Monitoreo<select value={monitorFilter} onChange={event => { setMonitorFilter(event.target.value); setPageNumber(1) }}><option value="">Todos</option><option value="monitored">Monitoreados</option><option value="unmonitored">No monitoreados</option></select></label><label>Disponibilidad<select value={availability} onChange={event => { setAvailability(event.target.value); setPageNumber(1) }}><option value="true">Disponibles</option><option value="false">No disponibles</option><option value="">Todas</option></select></label><label>Estado<select value={stale} onChange={event => { setStale(event.target.value); setPageNumber(1) }}><option value="">Todo estado</option><option value="stale">Stale</option><option value="fresh">Actualizado</option></select></label><label>Archivado<select value={archived} onChange={event => { setArchived(event.target.value); setPageNumber(1) }}><option value="">Todos</option><option value="archived">Archivados</option><option value="active">Activos</option></select></label><label>Proyecto<select value={projectId} onChange={event => { setProjectId(event.target.value); setPageNumber(1) }}><option value="">Todos los proyectos</option>{projects.map(project => <option key={project.id} value={project.id}>{project.name}</option>)}</select></label></div>
      <div className="gh-catalog-actions"><label><input type="checkbox" checked={allVisibleSelected} onChange={event => updateSelection(visibleIds, event.target.checked)} /> Seleccionar página disponible</label><span>{selectedIds.length}/300 seleccionados</span><button disabled={!installationId || busy || selectedIds.length === 0} onClick={() => void action(() => githubApi.setMonitoring(installationId, selectedIds, true), `${selectedIds.length} repositorios marcados para monitoreo.`)}>Monitorear selección ({selectedIds.length})</button><button disabled={!installationId || busy || selectedIds.length === 0} onClick={() => void action(() => githubApi.setMonitoring(installationId, selectedIds, false), `${selectedIds.length} repositorios retirados del monitoreo.`)}>Dejar de monitorear</button><button disabled={!installationId || busy || status?.isRunning || selectedIds.length === 0} onClick={() => void startSync('selected', selectedIds)}>Sync selección</button></div>
      {!installationId && <p className="github-empty">Selecciona una instalación para consultar su catálogo.</p>}
      {catalog?.items.map(repository => <article className="gh-catalog-repository" key={repository.gitHubId}>
        <label className="gh-repository-select"><input type="checkbox" disabled={!repository.isAvailableInInstallation || (selectedIds.length >= 300 && !selectedIds.includes(repository.gitHubId))} checked={selectedIds.includes(repository.gitHubId)} onChange={event => updateSelection([repository.gitHubId], event.target.checked)} /><span className="sr-only">Seleccionar {repository.fullName}</span></label>
        <div className="gh-catalog-main"><div className="gh-catalog-title"><strong>{repository.fullName}</strong>{repository.isPrivate && <span>Privado</span>}{repository.isArchived && <span>Archivado</span>}{!repository.isAvailableInInstallation && <span className="gh-stale">No disponible</span>}{repository.isStale && <span className="gh-stale">Stale</span>}</div><small>ID {repository.gitHubId} · {repository.defaultBranch ?? 'sin rama principal'} · {repository.itemCount} elementos cacheados</small><small>Descubierto: {repository.lastDiscoveredAtUtc ? new Date(repository.lastDiscoveredAtUtc).toLocaleString() : '—'} · Último sync: {repository.lastSuccessfulSyncAtUtc ? new Date(repository.lastSuccessfulSyncAtUtc).toLocaleString() : '—'}</small>{repository.lastError && <small className="gh-error">{repository.lastError}</small>}{repository.linkedProjectNames.length > 0 && <small>Proyectos: {repository.linkedProjectNames.join(', ')}</small>}</div>
        <div className="gh-catalog-row-actions"><button disabled={busy || !repository.isAvailableInInstallation} onClick={() => void action(() => githubApi.setMonitoring(installationId, [repository.gitHubId], !repository.isMonitored), repository.isMonitored ? 'Monitoreo desactivado; caché y asociaciones conservadas.' : 'Repositorio agregado al monitoreo.')}>{repository.isMonitored ? 'Monitoreado' : 'Monitorear'}</button><button disabled={busy || !repository.isAvailableInInstallation} onClick={() => void openLinks(repository)}>{expandedId === repository.gitHubId ? 'Cerrar vínculos' : 'Vincular local'}</button><button disabled={!repository.itemCount} onClick={() => void loadActivity(repository.gitHubId)}>Ver actividad</button>{repository.isStale && repository.isAvailableInInstallation && <button disabled={busy || status?.isRunning} onClick={() => void startSync('retry-selected', [repository.gitHubId])}>Reintentar</button>}</div>
        {activity[repository.gitHubId] && <div className="gh-activity-panel"><strong>Actividad en caché</strong>{activity[repository.gitHubId].length === 0 && <span>Sin actividad disponible.</span>}{activity[repository.gitHubId].map(item => <div className="gh-catalog-activity" key={`${item.kind}-${item.externalKey}`}><span>{item.kind}</span><span>{item.title ?? item.externalKey}</span><span>{item.state ?? '—'}</span>{item.url && <a href={item.url} target="_blank" rel="noreferrer">Abrir</a>}</div>)}{(jiraAssociations[repository.gitHubId] ?? []).map(link => <div className="gh-catalog-activity" key={link.id}><b>{link.jiraKey}</b><span>{link.jiraIssue?.summary ?? link.evidence}</span><span>{link.state}</span><button disabled={busy || link.state === 'Confirmed'} onClick={() => void action(() => githubApi.setJira(repository.gitHubId, link.jiraIssueId, 'Confirmed'), 'Asociación Jira confirmada.')}>Confirmar</button><button disabled={busy || link.state === 'Dismissed'} onClick={() => void action(() => githubApi.setJira(repository.gitHubId, link.jiraIssueId, 'Dismissed'), 'Sugerencia Jira descartada.')}>Descartar</button></div>)}</div>}
        {expandedId === repository.gitHubId && <div className="gh-local-link-editor"><label>Proyecto<select value={projectId} onChange={event => void reloadProjectLinks(repository.gitHubId, event.target.value)}><option value="">Selecciona proyecto</option>{projects.map(project => <option key={project.id} value={project.id}>{project.name}</option>)}</select></label><label>Repositorio local<select value={localRepositoryId} onChange={event => setLocalRepositoryId(event.target.value)}><option value="">Selecciona repositorio</option>{localLinks.map(local => <option key={local.id} value={local.id}>{local.componentName ? `${local.componentName} · ` : ''}{local.path}{local.isLinked ? ' · vinculado' : ''}</option>)}</select></label><button disabled={!projectId || !localRepositoryId || busy} onClick={() => void action(() => githubApi.linkForInstallation(installationId, repository.gitHubId, localRepositoryId), 'Asociación local guardada.')}>Vincular</button><button disabled={!projectId || busy} onClick={() => void startSync('Project', undefined, projectId)}>Sync proyecto</button><small>La vinculación no activa monitoreo automáticamente.</small></div>}
      </article>)}
      {catalog && <div className="gh-pagination"><button disabled={pageNumber <= 1 || busy} onClick={() => setPageNumber(current => current - 1)}>Anterior</button><span>Página {catalog.page} · {catalog.totalCount} repositorios</span><button disabled={pageNumber * pageSize >= catalog.totalCount || busy} onClick={() => setPageNumber(current => current + 1)}>Siguiente</button></div>}
    </section>
    {error && <div className="github-message error" role="alert">{error}</div>}{notice && <div className="github-message success" role="status">{notice}</div>}
  </main>
}

function message(error: unknown) { return error instanceof Error ? error.message : 'GitHub request failed.' }
