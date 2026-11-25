import { useCallback, useEffect, useState, type FormEvent } from 'react'
import { githubApi, type Installation, type JiraAssociation, type LocalRepository, type Repository, type SyncOperation, type SyncRun, type SyncSummary, type SyncStatus } from './api'
import './github.css'

export function GitHubPage() {
  const [installations, setInstallations] = useState<Installation[]>([])
  const [repositories, setRepositories] = useState<Repository[]>([])
  const [locals, setLocals] = useState<LocalRepository[]>([])
  const [selected, setSelected] = useState('')
  const [localChoice, setLocalChoice] = useState<Record<number, string>>({})
  const [search, setSearch] = useState('')
  const [name, setName] = useState('')
  const [appId, setAppId] = useState('')
  const [installationId, setInstallationId] = useState('')
  const [privateKeyPem, setPrivateKeyPem] = useState('')
  const [associations, setAssociations] = useState<Record<number, JiraAssociation[]>>({})
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')
  const [busy, setBusy] = useState(false)
  const [diagnosticInstallationId, setDiagnosticInstallationId] = useState('')
  const [diagnosticRuns, setDiagnosticRuns] = useState<SyncRun[]>([])
  const [diagnosticSummary, setDiagnosticSummary] = useState<SyncSummary | null>(null)
  const [activeRunId, setActiveRunId] = useState('')
  const [diagnosticOperations, setDiagnosticOperations] = useState<SyncOperation[]>([])
  const [diagnosticCategory, setDiagnosticCategory] = useState('')
  const [diagnosticPage, setDiagnosticPage] = useState(1)
  const [diagnosticTotal, setDiagnosticTotal] = useState(0)
  const [diagnosticLoading, setDiagnosticLoading] = useState(false)
  const [diagnosticError, setDiagnosticError] = useState('')
  const [syncStatus, setSyncStatus] = useState<SyncStatus | null>(null)
  const [retrySelection, setRetrySelection] = useState<number[]>([])

  const reload = useCallback(async () => {
    const [nextInstallations, localRepositories] = await Promise.all([githubApi.installations(), githubApi.locals()])
    setInstallations(nextInstallations); setLocals(localRepositories)
    setSelected(current => current || nextInstallations[0]?.id || '')
    setRepositories(await githubApi.repositories({ search, installationId: selected || nextInstallations[0]?.id }))
  }, [search, selected])
  useEffect(() => {
    const timer = window.setTimeout(() => { void reload().catch(reason => setError(message(reason))) }, 0)
    return () => window.clearTimeout(timer)
  }, [reload])

  async function action(work: () => Promise<unknown>, success?: string) {
    setBusy(true); setError(''); setNotice('')
    try { await work(); if (success) setNotice(success); await reload() } catch (reason) { setError(message(reason)) } finally { setBusy(false) }
  }
  async function save(event: FormEvent) {
    event.preventDefault()
    await action(async () => { const saved = await githubApi.save({ name, appId: Number(appId), installationId: Number(installationId), privateKeyPem }); setPrivateKeyPem(''); setName(''); setSelected(saved.id) }, 'Configuración guardada; la clave solo se conserva en Windows Credential Manager.')
  }
  async function showJira(githubId: number) {
    try { const links = await githubApi.jiraLinks(githubId); setAssociations(current => ({ ...current, [githubId]: links })) } catch (reason) { setError(message(reason)) }
  }

  const loadSyncStatus = useCallback(async (id: string) => {
    if (!id) return
    try { setSyncStatus(await githubApi.syncStatus(id)) } catch { setSyncStatus(null) }
  }, [])

  useEffect(() => {
    const timer = window.setTimeout(() => { void loadSyncStatus(selected) }, 0)
    return () => window.clearTimeout(timer)
  }, [selected, loadSyncStatus])

  async function recover(scope: string, work: () => Promise<{ state: string; repositoriesSucceeded: number; repositoriesFailed: number }>) {
    if (!selected || !window.confirm(`Se reintentará ${scope}. Los demás repositorios conservarán su caché y no se sincronizarán. ¿Continuar?`)) return
    await action(async () => {
      const result = await work()
      setNotice(`Recuperación ${result.state}: ${result.repositoriesSucceeded} correctos, ${result.repositoriesFailed} con error.`)
      setRetrySelection([])
      await loadSyncStatus(selected)
    })
  }

  async function loadDiagnostics(installationId: string) {
    setDiagnosticInstallationId(installationId); setDiagnosticLoading(true); setDiagnosticError(''); setActiveRunId(''); setDiagnosticOperations([])
    try {
      const [nextRuns, nextSummary] = await Promise.all([githubApi.syncRuns(installationId), githubApi.syncSummary(installationId)])
      setDiagnosticRuns(nextRuns); setDiagnosticSummary(nextSummary)
    } catch (reason) { setDiagnosticError(message(reason)) } finally { setDiagnosticLoading(false) }
  }

  useEffect(() => {
    if (!activeRunId) return
    let current = true
    void githubApi.syncOperations(activeRunId, diagnosticPage, diagnosticCategory)
      .then(result => { if (current) { setDiagnosticError(''); setDiagnosticOperations(result.items); setDiagnosticTotal(result.totalCount) } })
      .catch(reason => { if (current) setDiagnosticError(message(reason)) })
      .finally(() => { if (current) setDiagnosticLoading(false) })
    return () => { current = false }
  }, [activeRunId, diagnosticCategory, diagnosticPage])

  return <div className="github-page">
    <header className="github-heading"><div><p className="eyebrow">READ ONLY INTEGRATION</p><h1>GitHub</h1><p>Repositorios permitidos, pull requests y verificaciones desde la instalación de GitHub App.</p></div><span className="local-badge">LOCAL CACHE</span></header>
    <div className="github-grid">
      <section className="panel github-connection"><div className="panel-heading"><div><p className="eyebrow">CONNECTION</p><h2>GitHub App</h2></div></div>
        {installations.map(item => <div className={`gh-install ${selected === item.id ? 'selected' : ''}`} key={item.id}>
          <button className="gh-select" type="button" onClick={() => { setSelected(item.id); setSyncStatus(null); setRetrySelection([]) }}><strong>{item.name}</strong><span>{item.accountLogin ?? `Installation ${item.installationId}`}</span><small>{item.state} · {item.repositoryCount} repos</small></button>
          <div className="gh-actions"><button disabled={busy || syncStatus?.isRunning} type="button" onClick={() => void action(async () => { await githubApi.test(item.id); await loadSyncStatus(item.id) }, 'Instalación autorizada y repositorios permitidos consultados.')}>Test access</button><button disabled={busy || syncStatus?.isRunning} type="button" onClick={() => { if (window.confirm(`Sync global: se consultarán ${item.repositoryCount} repositorios autorizados. ¿Continuar?`)) void action(async () => { const result = await githubApi.sync(item.id); setNotice(result.message ?? `${result.items} elementos sincronizados.`); await loadSyncStatus(item.id) }) }}>Sync global ({item.repositoryCount})</button><button disabled={busy || syncStatus?.isRunning || !syncStatus?.staleRepositoryCount} type="button" onClick={() => void recover(`${syncStatus?.staleRepositoryCount ?? 0} repositorios stale`, () => githubApi.retryStale(item.id))}>Retry all stale ({syncStatus?.staleRepositoryCount ?? 0})</button><button disabled={busy} type="button" onClick={() => void loadDiagnostics(item.id)}>Diagnóstico</button><button disabled={busy || syncStatus?.isRunning} type="button" className="danger-link" onClick={() => void action(() => githubApi.remove(item.id), 'Conexión local y credencial eliminadas.')}>Remove</button></div>
          {selected === item.id && syncStatus && <div className="gh-sync-status"><span>Conexión <b>{syncStatus.connectionState}</b></span><span>Último sync global <b>{syncStatus.latestGlobalSyncState ?? 'NeverSynced'}</b></span><span>Último intento global <b>{syncStatus.lastGlobalSyncAttemptAtUtc ? new Date(syncStatus.lastGlobalSyncAttemptAtUtc).toLocaleString() : '—'}</b></span><span>Último éxito global <b>{syncStatus.lastGlobalSyncSuccessAtUtc ? new Date(syncStatus.lastGlobalSyncSuccessAtUtc).toLocaleString() : '—'}</b></span><span>Última recuperación <b>{syncStatus.latestSelectiveRecoveryState ?? '—'}{syncStatus.lastSelectiveRecoveryAtUtc ? ` · ${new Date(syncStatus.lastSelectiveRecoveryAtUtc).toLocaleString()}` : ''}</b></span><span>Conectividad validada <b>{syncStatus.lastConnectionCheckAtUtc ? new Date(syncStatus.lastConnectionCheckAtUtc).toLocaleString() : '—'}</b></span>{syncStatus.isRunning && <b role="status">Ejecución activa</b>}</div>}
          {item.lastError && <p className="gh-error">{item.lastError}{item.rateLimitResetAtUtc ? ` · Límite reinicia ${new Date(item.rateLimitResetAtUtc).toLocaleString()}` : ''}</p>}
          {item.lastSuccessfulSyncAtUtc && <small>Última sincronización {new Date(item.lastSuccessfulSyncAtUtc).toLocaleString()}</small>}
        </div>)}
        <form className="gh-form" onSubmit={event => void save(event)}><h3>Agregar instalación</h3><label>Nombre<input required maxLength={160} value={name} onChange={e => setName(e.target.value)} /></label><div className="gh-numbers"><label>App ID<input required type="number" min="1" value={appId} onChange={e => setAppId(e.target.value)} /></label><label>Installation ID<input required type="number" min="1" value={installationId} onChange={e => setInstallationId(e.target.value)} /></label></div><label>Clave privada PEM<textarea required rows={5} autoComplete="off" value={privateKeyPem} onChange={e => setPrivateKeyPem(e.target.value)} placeholder="-----BEGIN RSA PRIVATE KEY-----" /></label><small>Se envía a la API local para guardarse en Windows Credential Manager. No se devuelve ni se persiste en SQLite.</small><button disabled={busy} type="submit">Save connection</button></form>
      </section>
      <section className="github-content">
        {diagnosticInstallationId && <div className="panel gh-diagnostics"><div className="panel-heading"><div><p className="eyebrow">LOCAL SYNC HISTORY</p><h2>Sync diagnostics</h2></div><button type="button" disabled={diagnosticLoading} onClick={() => void loadDiagnostics(diagnosticInstallationId)}>Refresh</button></div>
          {diagnosticSummary && <div className="gh-diagnostic-summary"><span>{diagnosticSummary.runs} runs</span><span>{diagnosticSummary.partialRuns} partial</span><span>{diagnosticSummary.failedRuns} failed</span><span>{diagnosticSummary.repositoriesFailed} repositorios con error</span><span>{diagnosticSummary.httpRequests} solicitudes</span></div>}
          {diagnosticLoading && <p role="status">Cargando diagnósticos…</p>}
          {diagnosticError && <p className="gh-error" role="alert">{diagnosticError}</p>}
          {!diagnosticLoading && diagnosticRuns.length === 0 && <p className="github-empty">No hay ejecuciones registradas para esta instalación.</p>}
          <div className="gh-run-list">{diagnosticRuns.map(run => <button type="button" className={`gh-run ${activeRunId === run.id ? 'active' : ''}`} key={run.id} onClick={() => { setDiagnosticLoading(true); setActiveRunId(run.id); setDiagnosticPage(1) }}><b>{run.state} · {run.mode}</b><span>{new Date(run.startedAtUtc).toLocaleString()}</span><span>{run.durationMilliseconds == null ? 'En curso' : `${(run.durationMilliseconds / 1000).toFixed(1)} s`}</span><span>{run.repositoriesSucceeded}/{run.repositoriesDiscovered} repos · {run.repositoriesFailed} fallidos</span><span>{run.httpRequestCount} solicitudes{run.targetRepositoryIds.length > 0 ? ` · alcance ${run.targetRepositoryIds.length}` : ''}</span></button>)}</div>
          {activeRunId && <div className="gh-operation-panel"><div className="gh-operation-heading"><h3>Operaciones por repositorio</h3><label>Filtrar categoría<select value={diagnosticCategory} onChange={event => { setDiagnosticLoading(true); setDiagnosticCategory(event.target.value); setDiagnosticPage(1) }}><option value="">Todas</option>{['AuthenticationFailed','PermissionDenied','PrimaryRateLimit','SecondaryRateLimit','NotFoundOrInaccessible','EmptyRepository','ValidationError','RemoteServiceError','NetworkError','Timeout','Cancelled','PersistenceError','Unknown'].map(value => <option key={value}>{value}</option>)}</select></label></div>
            {diagnosticOperations.length === 0 && !diagnosticLoading && <p className="github-empty">No hay operaciones para este filtro.</p>}
            {diagnosticOperations.map(operation => <article className="gh-operation" key={operation.id}><div><strong>{operation.repositoryName ?? 'Instalación'}</strong><span>{operation.operation} · {operation.httpMethod} · {operation.result}</span></div><div><b>{operation.errorCategory ?? (operation.httpStatusCode ? `HTTP ${operation.httpStatusCode}` : 'Sin error')}</b><span>{operation.httpStatusCode ? `HTTP ${operation.httpStatusCode}` : 'HTTP no disponible'} · {operation.requestCount} solicitudes · {operation.retryCount} reintentos · {operation.durationMilliseconds} ms</span></div>{operation.safeMessage && <p>{operation.safeMessage}</p>}{operation.gitHubRequestId && <small>GitHub request ID: {operation.gitHubRequestId}</small>}{(operation.rateLimitRemaining != null || operation.retryAfterSeconds != null) && <small>Rate limit restante: {operation.rateLimitRemaining ?? 'no informado'} · Retry-After: {operation.retryAfterSeconds ?? 'no informado'} s{operation.rateLimitResetAtUtc ? ` · reset ${new Date(operation.rateLimitResetAtUtc).toLocaleString()}` : ''}</small>}</article>)}
            {diagnosticTotal > 50 && <div className="gh-pagination"><button type="button" disabled={diagnosticPage <= 1 || diagnosticLoading} onClick={() => { setDiagnosticLoading(true); setDiagnosticPage(page => page - 1) }}>Anterior</button><span>Página {diagnosticPage} · {diagnosticTotal} resultados</span><button type="button" disabled={diagnosticPage * 50 >= diagnosticTotal || diagnosticLoading} onClick={() => { setDiagnosticLoading(true); setDiagnosticPage(page => page + 1) }}>Siguiente</button></div>}
          </div>}
        </div>}
        <div className="panel gh-repository-list"><div className="panel-heading"><div><p className="eyebrow">AUTHORIZED REPOSITORIES</p><h2>Repositories and activity</h2></div>{retrySelection.length > 0 && <button disabled={busy || syncStatus?.isRunning} type="button" onClick={() => void recover(`${retrySelection.length} repositorios seleccionados`, () => githubApi.retryRepositories(selected, retrySelection))}>Retry selection ({retrySelection.length})</button>}</div><input aria-label="Search GitHub repositories and activity" className="gh-search" value={search} onChange={e => setSearch(e.target.value)} placeholder="Search repositories, PRs, branches or commits" />
        {repositories.length === 0 ? <p className="github-empty">Prueba o sincroniza una instalación para cargar los repositorios que le fueron autorizados.</p> : repositories.map(repository => <article className="gh-repo" key={repository.gitHubId}><div className="gh-repo-head"><div>{repository.isStale && <label className="gh-retry-select"><input type="checkbox" checked={retrySelection.includes(repository.gitHubId)} onChange={event => setRetrySelection(ids => event.target.checked ? [...ids, repository.gitHubId] : ids.filter(id => id !== repository.gitHubId))} /> Seleccionar retry</label>}<a href={`https://github.com/${encodeURIComponent(repository.fullName).replace('%2F', '/')}`} target="_blank" rel="noreferrer">{repository.fullName}</a><small>{repository.isPrivate ? 'Private' : 'Public'}{repository.defaultBranch ? ` · ${repository.defaultBranch}` : ''} · ID {repository.gitHubId}</small><small>Último éxito de este repositorio: {repository.lastSuccessfulSyncAtUtc ? new Date(repository.lastSuccessfulSyncAtUtc).toLocaleString() : '—'}</small></div><span className={repository.isStale ? 'gh-stale' : 'gh-fresh'}>{repository.isStale ? 'Stale / partial' : 'Cached'}</span>{repository.isStale && <button disabled={busy || syncStatus?.isRunning} type="button" onClick={() => void recover(`el repositorio ${repository.fullName}`, () => githubApi.retryRepository(selected, repository.gitHubId))}>Retry repository</button>}</div>
          <div className="gh-link-row"><select aria-label={`Local repository for ${repository.fullName}`} value={localChoice[repository.gitHubId] ?? ''} onChange={e => setLocalChoice(current => ({ ...current, [repository.gitHubId]: e.target.value }))}><option value="">Link local repository…</option>{locals.map(local => <option key={local.id} value={local.id}>{local.projectName ? `${local.projectName} · ` : ''}{local.path}</option>)}</select><button disabled={busy || !localChoice[repository.gitHubId]} type="button" onClick={() => void action(() => githubApi.link(repository.gitHubId, localChoice[repository.gitHubId]), 'Asociación local confirmada.')}>Link</button><button type="button" onClick={() => void showJira(repository.gitHubId)}>Jira links</button></div>
          {(associations[repository.gitHubId] ?? []).map(link => <div className="gh-jira-row" key={link.id}><span><b>{link.jiraKey}</b> · {link.jiraIssue?.summary ?? link.evidence} · {link.state}</span><button disabled={busy || link.state === 'Confirmed'} type="button" onClick={() => void action(() => githubApi.setJira(repository.gitHubId, link.jiraIssueId, 'Confirmed'), 'Relación Jira confirmada.')}>Confirm</button><button disabled={busy || link.state === 'Dismissed'} type="button" onClick={() => void action(() => githubApi.setJira(repository.gitHubId, link.jiraIssueId, 'Dismissed'), 'Sugerencia descartada.')}>Dismiss</button></div>)}
          <div className="gh-items">{repository.items.slice(0, 14).map(item => <div className="gh-item" key={`${item.kind}-${item.externalKey}`}><span className="gh-kind">{item.kind}</span><span className="gh-item-title">{item.title ?? item.externalKey}</span><span className={`gh-state state-${(item.state ?? 'pending').toLowerCase()}`}>{item.state ?? 'pending'}</span>{item.url && <a href={item.url} target="_blank" rel="noreferrer">Open</a>}</div>)}</div>
        </article>)}
        </div></section>
    </div>
    {error && <div className="github-message error" role="alert">{error}</div>}{notice && <div className="github-message success" role="status">{notice}</div>}
  </div>
}

function message(error: unknown) { return error instanceof Error ? error.message : 'GitHub request failed.' }
