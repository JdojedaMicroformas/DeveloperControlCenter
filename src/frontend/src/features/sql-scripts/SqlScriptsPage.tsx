import { useCallback, useEffect, useMemo, useState, type FormEvent } from 'react'
import { sqlScriptsApi, type ReleaseSqlScript, type SqlExecution, type SqlExecutionState, type SqlScript, type SqlScriptRevision, type SqlEnvironmentRow } from './api'
import type { Component, Environment, Project, Release, Repository } from '../deployments/api'
import './sql-scripts.css'

export function SqlScriptsPage() {
  const [projects, setProjects] = useState<Project[]>([])
  const [projectId, setProjectId] = useState('')
  const [components, setComponents] = useState<Component[]>([])
  const [repositories, setRepositories] = useState<Repository[]>([])
  const [environments, setEnvironments] = useState<Environment[]>([])
  const [releases, setReleases] = useState<Release[]>([])
  const [scripts, setScripts] = useState<SqlScript[]>([])
  const [selectedScriptId, setSelectedScriptId] = useState('')
  const [revisions, setRevisions] = useState<SqlScriptRevision[]>([])
  const [releaseId, setReleaseId] = useState('')
  const [releaseScripts, setReleaseScripts] = useState<ReleaseSqlScript[]>([])
  const [environmentId, setEnvironmentId] = useState('')
  const [statusRows, setStatusRows] = useState<SqlEnvironmentRow[]>([])
  const [history, setHistory] = useState<SqlExecution[]>([])
  const [executionId, setExecutionId] = useState('')
  const [search, setSearch] = useState('')
  const [scriptKey, setScriptKey] = useState('')
  const [scriptName, setScriptName] = useState('')
  const [repositoryId, setRepositoryId] = useState('')
  const [relativePath, setRelativePath] = useState('')
  const [componentId, setComponentId] = useState('')
  const [revisionId, setRevisionId] = useState('')
  const [includeComponentId, setIncludeComponentId] = useState('')
  const [order, setOrder] = useState('1')
  const [dependentId, setDependentId] = useState('')
  const [prerequisiteId, setPrerequisiteId] = useState('')
  const [justification, setJustification] = useState('')
  const [evidenceLabel, setEvidenceLabel] = useState('Operator note')
  const [evidenceText, setEvidenceText] = useState('')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')

  const selectedScript = useMemo(() => scripts.find(x => x.id === selectedScriptId), [scripts, selectedScriptId])
  const selectedRelease = useMemo(() => releases.find(x => x.id === releaseId), [releases, releaseId])
  const selectedExecution = useMemo(() => history.find(x => x.id === executionId), [history, executionId])
  const selectedAttemptState = selectedExecution?.state

  async function refresh() {
    if (!projectId) return
    const data = await fetchCatalog(projectId, search)
    applyCatalog(data)
  }

  const applyCatalog = useCallback((data: Awaited<ReturnType<typeof fetchCatalog>>) => {
    setScripts(data.scripts)
    setComponents(data.components)
    setRepositories(data.repositories.filter(repository => repository.projectId === projectId))
    setEnvironments(data.environments)
    setReleases(data.releases)
    setReleaseId(current => data.releases.some(item => item.id === current) ? current : '')
  }, [projectId])

  useEffect(() => {
    let active = true
    void sqlScriptsApi.projects().then(items => {
      if (!active) return
      setProjects(items)
      if (items[0]) setProjectId(items[0].id)
    }).catch(reason => { if (active) setError(message(reason)) })
    return () => { active = false }
  }, [])

  useEffect(() => {
    if (!projectId) return
    let active = true
    void fetchCatalog(projectId, search).then(data => { if (active) applyCatalog(data) }).catch(reason => { if (active) setError(message(reason)) })
    return () => { active = false }
  }, [projectId, search, applyCatalog])

  useEffect(() => {
    if (!selectedScriptId) return
    let active = true
    void sqlScriptsApi.revisions(selectedScriptId).then(items => { if (active) setRevisions(items) }).catch(reason => { if (active) setError(message(reason)) })
    return () => { active = false }
  }, [selectedScriptId])

  const applyReleaseData = useCallback((data: Awaited<ReturnType<typeof fetchReleaseData>>) => {
    setReleaseScripts(data.releaseScripts)
    setDependentId(current => data.releaseScripts.some(item => item.id === current) ? current : '')
    if (data.statusRows) setStatusRows(data.statusRows)
    if (data.history) setHistory(data.history)
  }, [])

  const refreshRelease = useCallback(async () => {
    if (!releaseId) return
    applyReleaseData(await fetchReleaseData(releaseId, environmentId, projectId))
  }, [releaseId, environmentId, projectId, applyReleaseData])

  useEffect(() => {
    if (!releaseId) return
    let active = true
    void fetchReleaseData(releaseId, environmentId, projectId).then(data => { if (active) applyReleaseData(data) }).catch(reason => { if (active) setError(message(reason)) })
    return () => { active = false }
  }, [releaseId, environmentId, projectId, applyReleaseData])

  async function run(work: () => Promise<unknown>, success: string) {
    setBusy(true); setError(''); setNotice('')
    try { await work(); setNotice(success); await Promise.all([refresh(), refreshRelease()]) }
    catch (reason) { setError(message(reason)) }
    finally { setBusy(false) }
  }

  async function register(event: FormEvent) {
    event.preventDefault()
    await run(async () => {
      const script = await sqlScriptsApi.register({ projectId, projectComponentId: componentId || null, repositoryId, relativePath, scriptKey, name: scriptName })
      setSelectedScriptId(script.id); setRevisionId(''); setScriptKey(''); setScriptName(''); setRelativePath('')
    }, 'SQL script registered by hash; content was not stored.')
  }

  async function include(event: FormEvent) {
    event.preventDefault()
    if (!selectedScript || !revisionId) return
    await run(async () => {
      await sqlScriptsApi.include(releaseId, { sqlScriptId: selectedScript.id, revisionId, projectComponentId: includeComponentId || null, order: Number(order) })
    }, 'Exact script revision added to the release.')
  }

  async function addDependency(event: FormEvent) {
    event.preventDefault()
    await run(() => sqlScriptsApi.addDependency(releaseId, dependentId, prerequisiteId), 'Dependency added; release order is checked against the DAG.')
  }

  async function createExecution() {
    if (!dependentId || !environmentId) return
    await run(async () => { const created = await sqlScriptsApi.createExecution(dependentId, environmentId); setExecutionId(created.id) }, 'Execution declaration recorded as Planned; no SQL was run.')
  }

  async function declareState(state: SqlExecutionState) {
    if (!selectedExecution) return
    await run(() => sqlScriptsApi.addEvent(selectedExecution.id, state, justification), `${state} recorded as a local declaration.`)
  }

  async function addEvidence(event: FormEvent) {
    event.preventDefault()
    if (!selectedExecution) return
    await run(async () => { await sqlScriptsApi.addEvidence(selectedExecution.id, evidenceLabel, evidenceText); setEvidenceText('') }, 'Evidence declaration added to append-only history.')
  }

  const attemptsForSelection = history.filter(item => item.releaseSqlScriptId === dependentId && item.environmentId === environmentId)

  return <div className="sql-page">
    <header className="sql-heading"><div><p className="eyebrow">LOCAL SQL CHANGE CATALOG</p><h1>SQL scripts</h1><p>Track exact file revisions and operator declarations. The application never executes SQL or connects to SQL Server.</p></div><span className="local-badge">NO SQL CONNECTION</span></header>
    <section className="panel sql-project"><label>Project<select value={projectId} onChange={event => { setProjectId(event.target.value); setSelectedScriptId(''); setReleaseId(''); setEnvironmentId('') }}><option value="">Select a project</option>{projects.map(item => <option key={item.id} value={item.id}>{item.name}</option>)}</select></label></section>
    {!projectId ? <section className="panel sql-empty">Add a project and inventory its repositories to register SQL script paths.</section> : <>
      <div className="sql-columns">
        <section className="panel sql-panel">
          <div className="panel-heading"><div><p className="eyebrow">CATALOG</p><h2>Register a script</h2></div></div>
          <p className="sql-note">Only inventoried repositories are accepted. Registration stores SHA-256 and metadata, never the SQL body.</p>
          <form className="sql-form" onSubmit={event => void register(event)}>
            <label>Repository<select required value={repositoryId} onChange={event => setRepositoryId(event.target.value)}><option value="">Select a repository</option>{repositories.map(item => <option key={item.id} value={item.id}>{item.path}</option>)}</select></label>
            <label>Relative .sql path<input required maxLength={1024} value={relativePath} onChange={event => setRelativePath(event.target.value)} placeholder="database/changes/001-create-table.sql" /></label>
            <label>Script key<input required maxLength={200} value={scriptKey} onChange={event => setScriptKey(event.target.value)} placeholder="database.001.create-table" /></label>
            <label>Display name<input required maxLength={200} value={scriptName} onChange={event => setScriptName(event.target.value)} placeholder="Create Example table" /></label>
            <label>Component (optional)<select value={componentId} onChange={event => setComponentId(event.target.value)}><option value="">No component</option>{components.filter(item => item.repositoryIds.includes(repositoryId)).map(item => <option key={item.id} value={item.id}>{item.name} · {item.kind}</option>)}</select></label>
            <button type="submit" disabled={busy || !repositoryId}>Register file fingerprint</button>
          </form>
          <div className="sql-list-heading"><h3>Registered scripts</h3><input aria-label="Search scripts" value={search} onChange={event => setSearch(event.target.value)} placeholder="Search by name, key, or path" /></div>
          <div className="sql-script-list">{scripts.map(script => <button type="button" key={script.id} className={`sql-script-choice ${script.id === selectedScriptId ? 'selected' : ''}`} onClick={() => { setSelectedScriptId(script.id); setRevisionId('') }}><b>{script.name}</b><span>{script.scriptKey}</span><small>{script.relativePath} · {script.sourceState}</small></button>)}{scripts.length === 0 && <p className="sql-note">No scripts registered for this project.</p>}</div>
        </section>

        <section className="panel sql-panel">
          <div className="panel-heading"><div><p className="eyebrow">CONTENT IDENTITY</p><h2>{selectedScript?.name ?? 'Select a script'}</h2></div>{selectedScript && <button type="button" disabled={busy} onClick={() => void run(async () => { const result = await sqlScriptsApi.scan(selectedScript.id); if (result.revisionAdded) setNotice('Content change detected; a new immutable revision was recorded.') }, 'Scan complete; content was not executed.')}>Scan source</button>}</div>
          {selectedScript ? <>
            <div className="sql-source-summary"><span>{selectedScript.repositoryPath}\{selectedScript.relativePath}</span><b className={`sql-source-state ${selectedScript.sourceState.toLowerCase()}`}>{selectedScript.sourceState}</b><code>{selectedScript.currentSha256 ?? 'No revision'}</code>{selectedScript.lastScanMessage && <small>{selectedScript.lastScanMessage}</small>}</div>
            <h3>Immutable revisions</h3>
            <div className="sql-revisions">{revisions.map(item => <article key={item.id}><div><b>{item.sha256}</b><small>{item.byteLength} bytes · {item.encodingName} · {new Date(item.recordedAtUtc).toLocaleString()}</small><small>Source snapshot: {item.sourcePathSnapshot}</small></div></article>)}{revisions.length === 0 && <p className="sql-note">No revision fingerprints yet.</p>}</div>
          </> : <p className="sql-note">Choose an item to inspect its source state and revision fingerprints.</p>}
        </section>
      </div>

      <section className="panel sql-panel sql-release">
        <div className="panel-heading"><div><p className="eyebrow">RELEASE PLAN</p><h2>Revisions, order and dependencies</h2></div></div>
        <div className="sql-form-grid">
          <label>Release<select value={releaseId} onChange={event => setReleaseId(event.target.value)}><option value="">Select a release</option>{releases.map(item => <option key={item.id} value={item.id}>{item.name} · {item.status}</option>)}</select></label>
          <label>Environment<select value={environmentId} onChange={event => setEnvironmentId(event.target.value)}><option value="">Select an environment</option>{environments.map(item => <option key={item.id} value={item.id}>{item.name}</option>)}</select></label>
        </div>
        {selectedRelease && selectedRelease.status !== 'Closed' && <form className="sql-form-grid sql-include-form" onSubmit={event => void include(event)}>
          <label>Catalog script<select required value={selectedScriptId} onChange={event => { setSelectedScriptId(event.target.value); setRevisionId('') }}><option value="">Select script</option>{scripts.map(item => <option key={item.id} value={item.id}>{item.name}</option>)}</select></label>
          <label>Exact revision<select required value={revisionId} onChange={event => setRevisionId(event.target.value)}><option value="">Select revision</option>{revisions.map(item => <option key={item.id} value={item.id}>{item.sha256.slice(0, 12)} · {new Date(item.recordedAtUtc).toLocaleDateString()}</option>)}</select></label>
          <label>Component<select value={includeComponentId} onChange={event => setIncludeComponentId(event.target.value)}><option value="">No component</option>{components.map(item => <option key={item.id} value={item.id}>{item.name}</option>)}</select></label>
          <label>Order<input type="number" min="1" required value={order} onChange={event => setOrder(event.target.value)} /></label>
          <button type="submit" disabled={busy || !revisionId || !releaseId}>Include immutable revision</button>
        </form>}
        {releaseId && <>
          <div className="sql-release-list">{releaseScripts.map(item => <article key={item.id}><div><b>{item.order}. {item.scriptName}</b><small>{item.relativePath} · revision {item.sha256}</small><small>Prerequisites: {item.prerequisiteIds.length || 'None'}</small></div></article>)}{releaseScripts.length === 0 && <p className="sql-note">No SQL scripts in this release.</p>}</div>
          {selectedRelease?.status !== 'Closed' && releaseScripts.length > 1 && <form className="sql-form-grid sql-dependency-form" onSubmit={event => void addDependency(event)}>
            <label>Dependent script<select required value={dependentId} onChange={event => setDependentId(event.target.value)}><option value="">Select dependent</option>{releaseScripts.map(item => <option key={item.id} value={item.id}>{item.order}. {item.scriptName}</option>)}</select></label>
            <label>Prerequisite revision<select required value={prerequisiteId} onChange={event => setPrerequisiteId(event.target.value)}><option value="">Select prerequisite</option>{releaseScripts.filter(item => item.id !== dependentId).map(item => <option key={item.id} value={item.id}>{item.order}. {item.scriptName} · {item.sha256.slice(0, 12)}</option>)}</select></label>
            <button type="submit" disabled={busy || !dependentId || !prerequisiteId}>Add dependency</button>
          </form>}
        </>}
      </section>

      {releaseId && environmentId && <section className="panel sql-panel sql-status">
        <div className="panel-heading"><div><p className="eyebrow">DECLARED ENVIRONMENT STATE</p><h2>Execution tracking</h2></div></div>
        <p className="sql-note">These are local operator declarations, not remote execution checks. The app does not connect to SQL Server.</p>
        <div className="sql-table-wrap"><table><thead><tr><th>Order / script</th><th>Exact revision</th><th>Latest declaration</th><th>Dependency</th><th>Pending / uncertainty</th></tr></thead><tbody>{statusRows.map(row => <tr key={row.releaseSqlScriptId}><td>{row.order}. {row.scriptName}</td><td><code>{row.sha256}</code></td><td>{row.latestState ?? 'No declaration'}<small>{row.lastDeclaredAtUtc ? `Declared ${new Date(row.lastDeclaredAtUtc).toLocaleString()}` : ''}</small></td><td>{row.dependenciesSatisfied ? 'Ready' : row.blockingReason}</td><td>{row.isPending ? 'Pending' : 'No pending declaration'}{row.isUncertain && <small className="sql-uncertain">Uncertain</small>}</td></tr>)}</tbody></table></div>
        <div className="sql-form-grid sql-execution-tools">
          <label>Release script<select value={dependentId} onChange={event => { setDependentId(event.target.value); setExecutionId('') }}><option value="">Select release script</option>{releaseScripts.map(item => <option key={item.id} value={item.id}>{item.order}. {item.scriptName} · {item.sha256.slice(0, 12)}</option>)}</select></label>
          <button type="button" disabled={busy || !dependentId || selectedRelease?.status === 'Closed'} onClick={() => void createExecution()}>Record Planned declaration</button>
          <label>Execution history<select value={executionId} onChange={event => setExecutionId(event.target.value)}><option value="">Select recorded attempt</option>{attemptsForSelection.map(item => <option key={item.id} value={item.id}>{item.state} · {new Date(item.capturedAtUtc).toLocaleString()}</option>)}</select></label>
          {selectedExecution && <div className="sql-state-actions"><span>Current declaration: <b>{selectedAttemptState}</b></span>{nextStates(selectedAttemptState).map(state => <button type="button" key={state} disabled={busy || (['Skipped', 'NotApplicable'].includes(state) && !justification.trim())} onClick={() => void declareState(state)}>{state}</button>)}</div>}
        </div>
        {selectedExecution && <>
          {nextStates(selectedAttemptState).some(state => state === 'Skipped' || state === 'NotApplicable') && <label className="sql-justification">Reason for Skipped / NotApplicable<textarea maxLength={2000} value={justification} onChange={event => setJustification(event.target.value)} /></label>}
          <form className="sql-form-grid sql-evidence-form" onSubmit={event => void addEvidence(event)}><label>Evidence label<input required maxLength={200} value={evidenceLabel} onChange={event => setEvidenceLabel(event.target.value)} /></label><label>Evidence note<textarea required maxLength={2048} value={evidenceText} onChange={event => setEvidenceText(event.target.value)} /></label><button type="submit" disabled={busy}>Add text evidence</button></form>
          <div className="sql-evidence-list">{selectedExecution.evidence.map(item => <article key={item.id}><b>{item.label}</b><span>{item.value}</span><small>Declared {new Date(item.declaredAtUtc).toLocaleString()} · captured {new Date(item.capturedAtUtc).toLocaleString()}</small></article>)}</div>
        </>}
        <div className="sql-history"><h3>Append-only history</h3>{attemptsForSelection.map(item => <article key={item.id}><div><b>{item.scriptName} · {item.state}</b><small>{item.sha256} · {item.environmentName}</small></div><div>{item.events.map(event => <small key={event.id}>{event.state} — declared {new Date(event.declaredAtUtc).toLocaleString()} · captured {new Date(event.capturedAtUtc).toLocaleString()}{event.justification ? ` · ${event.justification}` : ''}</small>)}</div></article>)}</div>
      </section>}
    </>}
    {error && <div role="alert" className="sql-toast error">{error}</div>}{notice && <div role="status" className="sql-toast">{notice}</div>}
  </div>
}

function nextStates(state?: SqlExecutionState | null): SqlExecutionState[] {
  if (state === 'Planned') return ['Started', 'Skipped', 'NotApplicable']
  if (state === 'Started') return ['Succeeded', 'Failed', 'Cancelled', 'Skipped']
  return []
}
async function fetchCatalog(projectId: string, search: string) {
  const [scripts, components, repositories, environments, releases] = await Promise.all([
    sqlScriptsApi.search(projectId, search), sqlScriptsApi.components(projectId), sqlScriptsApi.repositories(),
    sqlScriptsApi.environments(projectId), sqlScriptsApi.releases(projectId),
  ])
  return { scripts, components, repositories, environments, releases }
}
async function fetchReleaseData(releaseId: string, environmentId: string, projectId: string) {
  const releaseScripts = await sqlScriptsApi.releaseScripts(releaseId)
  if (!environmentId) return { releaseScripts, statusRows: undefined, history: undefined }
  const [statusRows, history] = await Promise.all([sqlScriptsApi.status(releaseId, environmentId), sqlScriptsApi.history(projectId, environmentId)])
  return { releaseScripts, statusRows, history: history.filter(item => releaseScripts.some(script => script.id === item.releaseSqlScriptId)) }
}
function message(error: unknown) { return error instanceof Error ? error.message : 'SQL script request failed.' }
