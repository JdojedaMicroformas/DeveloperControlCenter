import { useCallback, useEffect, useState, type FormEvent, type ReactNode } from 'react'
import { alertsApi, type AlertItem, type ProjectDashboard, type RolloutEnvironment, type RolloutPolicy, type RolloutRelease, type Rule, type Summary } from './api'
import './alerts.css'
import './alerts-policy.css'

type View = 'overview' | 'inbox' | 'rules' | 'policies'
export function AlertsDashboardPage({ initialView = 'overview' }: { initialView?: View }) {
  const [view, setView] = useState<View>(initialView)
  const [summaries, setSummaries] = useState<Summary[]>([])
  const [selectedProject, setSelectedProject] = useState('')
  const [dashboard, setDashboard] = useState<ProjectDashboard | null>(null)
  const [items, setItems] = useState<AlertItem[]>([])
  const [alertPage, setAlertPage] = useState({ page: 1, pageSize: 50, totalCount: 0 })
  const [rules, setRules] = useState<Rule[]>([])
  const [environments, setEnvironments] = useState<RolloutEnvironment[]>([])
  const [releases, setReleases] = useState<RolloutRelease[]>([])
  const [policies, setPolicies] = useState<RolloutPolicy[]>([])
  const [policyDraft, setPolicyDraft] = useState({ releaseId: '', environmentId: '', targetAtUtc: '', gracePeriodMinutes: 0, requiredReleaseComponentIds: [] as string[], compareAgainstEnvironmentId: '', notes: '' })
  const [selected, setSelected] = useState<AlertItem | null>(null)
  const [status, setStatus] = useState('Loading local data…')
  const [error, setError] = useState('')
  const [query, setQuery] = useState('')
  const load = useCallback(async () => {
    setError('')
    try {
      const [projectRows, alertRows, ruleRows] = await Promise.all([alertsApi.summaries(), alertsApi.list('', alertPage.page), alertsApi.rules()])
      setSummaries(projectRows); setItems(alertRows.items); setAlertPage({ page: alertRows.page, pageSize: alertRows.pageSize, totalCount: alertRows.totalCount }); setRules(ruleRows)
      const projectId = selectedProject || projectRows[0]?.projectId || ''
      if (projectId) { setSelectedProject(projectId); setDashboard(await alertsApi.dashboard(projectId)) } else setDashboard(null)
      setStatus(`Local snapshot · ${new Date().toLocaleTimeString()}`)
    } catch (e) { setError(e instanceof Error ? e.message : 'Could not load local dashboard'); setStatus('Local data unavailable') }
  }, [selectedProject, alertPage.page])
  useEffect(() => { const timer = window.setTimeout(() => { void load() }, 0); return () => window.clearTimeout(timer) }, [load])
  useEffect(() => {
    if (view !== 'policies' || !selectedProject) return
    let alive = true
    void Promise.all([alertsApi.environments(selectedProject), alertsApi.releases(selectedProject), alertsApi.policies(selectedProject)])
      .then(([envRows, releaseRows, policyRows]) => { if (!alive) return; setEnvironments(envRows); setReleases(releaseRows); setPolicies(policyRows); setError('') })
      .catch(e => { if (alive) setError(e instanceof Error ? e.message : 'Could not load rollout policies') })
    return () => { alive = false }
  }, [view, selectedProject])
  const changeProject = async (id: string) => { setSelectedProject(id); try { setDashboard(id ? await alertsApi.dashboard(id) : null) } catch (e) { setError(e instanceof Error ? e.message : 'Could not load project') } }
  const act = async (action: 'acknowledge' | 'suppress' | 'resolve', alert: AlertItem) => {
    const reason = action === 'acknowledge' ? (window.prompt('Optional note for the history:') ?? '') : window.prompt(action === 'resolve' ? 'Reason for resolving this episode:' : 'Reason for suppressing this condition:')
    if (reason === null || (action !== 'acknowledge' && !reason.trim())) return
    const expiryText = action === 'suppress' ? window.prompt('Optional suppression expiry (date and time). Leave empty for no expiry:') : null
    let expiresAtUtc: string | null = null
    if (expiryText?.trim()) { const date = new Date(expiryText); if (Number.isNaN(date.getTime())) { setError('Enter a valid expiry date and time.'); return } expiresAtUtc = date.toISOString() }
    try { const updated = action === 'acknowledge' ? await alertsApi.acknowledge(alert.id, 'Local user', reason) : action === 'resolve' ? await alertsApi.resolve(alert.id, 'Local user', reason) : await alertsApi.suppress(alert.id, 'Local user', reason, expiresAtUtc); setSelected(updated); await load() }
    catch (e) { setError(e instanceof Error ? e.message : 'Action failed') }
  }
  const filteredAlerts = items.filter(item => `${item.title} ${item.description} ${item.ruleName} ${item.sourceKey}`.toLowerCase().includes(query.toLowerCase()))
  const filteredRules = rules.filter(rule => `${rule.name} ${rule.code} ${rule.description}`.toLowerCase().includes(query.toLowerCase()))
  const requiredComponentIds = new Set(policyDraft.requiredReleaseComponentIds)
  const runEvaluation = async (full: boolean) => { try { await alertsApi.evaluate(full); await load() } catch (e) { setError(e instanceof Error ? e.message : 'Evaluation failed') } }
  const saveRule = async (rule: Rule) => { try { await alertsApi.updateRule(rule); await load() } catch (e) { setError(e instanceof Error ? e.message : 'Could not save rule') } }
  const savePolicy = async (event: FormEvent) => {
    event.preventDefault()
    if (!policyDraft.releaseId || !policyDraft.environmentId || policyDraft.requiredReleaseComponentIds.length === 0 || !policyDraft.targetAtUtc) { setError('Choose a release, target environment, date and at least one required component.'); return }
    try {
      await alertsApi.savePolicy({ releaseId: policyDraft.releaseId, environmentId: policyDraft.environmentId,
        targetAtUtc: new Date(policyDraft.targetAtUtc).toISOString(), gracePeriodMinutes: policyDraft.gracePeriodMinutes,
        requiredReleaseComponentIds: policyDraft.requiredReleaseComponentIds, compareAgainstEnvironmentId: policyDraft.compareAgainstEnvironmentId || null,
        requireArtifactEquality: Boolean(policyDraft.compareAgainstEnvironmentId), isActive: true, notes: policyDraft.notes })
      setPolicies(await alertsApi.policies(selectedProject)); setStatus('Rollout policy saved locally'); setError('')
    } catch (e) { setError(e instanceof Error ? e.message : 'Could not save rollout policy') }
  }
  const deactivatePolicy = async (policy: RolloutPolicy) => {
    const reason = window.prompt('Reason for deactivating this policy:')
    if (!reason?.trim()) return
    try { await alertsApi.deactivatePolicy(policy.id, reason); setPolicies(await alertsApi.policies(selectedProject)) }
    catch (e) { setError(e instanceof Error ? e.message : 'Could not deactivate policy') }
  }
  return <div className="alerts-page">
    <div className="alerts-heading"><div><p className="eyebrow">LOCAL SIGNALS</p><h1>{view === 'inbox' ? 'Alert inbox' : view === 'rules' ? 'Alert settings' : 'Delivery dashboard'}</h1><p className="subtitle">A local view of cached Jira, GitHub, Codex, release and SQL data.</p></div><div className="alerts-toolbar"><span className="alerts-freshness">{status}</span><button className="alerts-button secondary" onClick={() => void load()}>Refresh view</button><button className="alerts-button" onClick={() => void runEvaluation(false)}>Evaluate local data</button></div></div>
    {error && <div role="alert" className="alerts-error">{error}</div>}
    <div className="alerts-tabs" role="tablist"><button className={view === 'overview' ? 'selected' : ''} onClick={() => setView('overview')}>Overview</button><button className={view === 'inbox' ? 'selected' : ''} onClick={() => setView('inbox')}>Alert inbox <b>{items.filter(x => x.state !== 'Resolved').length}</b></button><button className={view === 'rules' ? 'selected' : ''} onClick={() => setView('rules')}>Rules</button><button className={view === 'policies' ? 'selected' : ''} onClick={() => setView('policies')}>Rollout policies</button></div>
    {view === 'overview' && <>
      <section className="alerts-stat-grid"><Stat label="Active alerts" value={summaries.reduce((n, x) => n + x.activeAlerts, 0)} detail="Current local episodes" /><Stat label="Critical" value={summaries.reduce((n, x) => n + x.criticalAlerts, 0)} detail="Requires attention" tone="red" /><Stat label="Open pull requests" value={summaries.reduce((n, x) => n + x.openPullRequests, 0)} detail="From GitHub cache" /><Stat label="Pending deployments" value={summaries.reduce((n, x) => n + x.pendingDeployments, 0)} detail="Explicit rollout policies" tone="amber" /></section>
      <section className="alerts-panel"><div className="alerts-panel-head"><div><p className="eyebrow">PROJECTS</p><h2>Workspace overview</h2></div><span>{summaries.length} projects</span></div>{summaries.length === 0 ? <Empty>No project data has been inventoried yet.</Empty> : <div className="alerts-project-list">{summaries.map(row => <button key={row.projectId} className={`alerts-project-row ${selectedProject === row.projectId ? 'active' : ''}`} onClick={() => void changeProject(row.projectId)}><span className="project-avatar">{row.projectName.slice(0, 1).toUpperCase()}</span><span className="project-name"><strong>{row.projectName}</strong><small>{row.activeAlerts} active alerts · {row.openJiraIssues} Jira · {row.openPullRequests} PRs</small></span><span className="project-indicator">{row.criticalAlerts ? `${row.criticalAlerts} critical` : 'View details'} ›</span></button>)}</div>}</section>
      {dashboard && <><div className="alerts-project-title"><div><p className="eyebrow">PROJECT DASHBOARD</p><h2>{dashboard.projectName}</h2></div><select aria-label="Select project" value={selectedProject} onChange={e => void changeProject(e.target.value)}>{summaries.map(row => <option key={row.projectId} value={row.projectId}>{row.projectName}</option>)}</select></div>
        <div className="alerts-section-grid">{dashboard.sections.map(section => <article className="alerts-section-card" key={section.code}><div className="section-icon">{section.code.slice(0, 1).toUpperCase()}</div><div><strong>{section.title}</strong><p>{section.hasData ? `${section.itemCount} items · ${section.alertCount} alerts` : section.emptyState || 'No data available'}</p></div><span className={section.hasData ? 'coverage-state available' : 'coverage-state unknown'}>{section.hasData ? 'Cached' : 'Unknown'}</span></article>)}</div>
        <section className="alerts-panel"><div className="alerts-panel-head"><div><p className="eyebrow">SOURCE COVERAGE</p><h2>Data freshness</h2></div><span>As of {new Date(dashboard.asOfUtc).toLocaleString()}</span></div><div className="coverage-grid">{dashboard.coverage.map(item => <div key={item.sourceCode} className="coverage-card"><span className={`coverage-dot ${item.state.toLowerCase()}`} /><strong>{friendly(item.sourceCode)}</strong><small>{friendly(item.state)}{item.lastSuccessfulSyncAtUtc ? ` · ${new Date(item.lastSuccessfulSyncAtUtc).toLocaleString()}` : ''}</small></div>)}</div></section>
      </>}
    </>}
    {view === 'inbox' && <div className="alerts-workspace"><section className="alerts-panel inbox-list"><div className="alerts-panel-head"><div><p className="eyebrow">HISTORY + ACTIVE</p><h2>Episodes</h2></div><button className="alerts-link" onClick={() => void runEvaluation(true)}>Reconcile all</button></div><input className="alerts-search" aria-label="Search alerts on this page" placeholder="Search this page" value={query} onChange={e => setQuery(e.target.value)} />{filteredAlerts.length === 0 ? <Empty>No alerts match this search.</Empty> : filteredAlerts.map(item => <button key={item.id} className={`alert-row ${selected?.id === item.id ? 'active' : ''}`} onClick={() => setSelected(item)}><span className={`severity-dot ${item.severity.toLowerCase()}`} /><span className="alert-row-content"><strong>{item.title}</strong><small>{item.ruleName} · {item.sourceKey}</small><small>{new Date(item.lastDetectedAtUtc).toLocaleString()}</small></span><span className={`alert-state ${item.state.toLowerCase()}`}>{friendly(item.state)}</span></button>)}<div className="alerts-pagination"><button className="alerts-button secondary" disabled={alertPage.page <= 1} onClick={() => setAlertPage(x => ({ ...x, page: x.page - 1 }))}>Previous</button><span>Page {alertPage.page} · {alertPage.totalCount} episodes</span><button className="alerts-button secondary" disabled={alertPage.page * alertPage.pageSize >= alertPage.totalCount} onClick={() => setAlertPage(x => ({ ...x, page: x.page + 1 }))}>Next</button></div></section>
      <section className="alerts-panel alert-detail">{selected ? <><p className="eyebrow">{selected.ruleCode} · {selected.scopeKey}</p><h2>{selected.title}</h2><p className="alert-description">{selected.description}</p><div className="detail-tags"><span>{friendly(selected.severity)}</span><span>{friendly(selected.state)}</span>{selected.isSuppressed && <span>Suppressed</span>}</div><div className="detail-actions">{selected.state !== 'Resolved' && <><button className="alerts-button secondary" onClick={() => void act('acknowledge', selected)}>Acknowledge</button><button className="alerts-button secondary" onClick={() => void act('suppress', selected)}>Suppress</button><button className="alerts-button danger" onClick={() => void act('resolve', selected)}>Resolve</button></>}</div><h3>History</h3><div className="alert-events">{selected.events.map(event => <div className="event-row" key={event.id}><span className="event-line"/><div><strong>{friendly(event.kind)}</strong><small>{event.actor} · {new Date(event.occurredAtUtc).toLocaleString()}</small>{event.reason && <p>{event.reason}</p>}</div></div>)}</div></> : <Empty>Select an episode to review its history.</Empty>}</section></div>}
    {view === 'rules' && <section className="alerts-panel"><div className="alerts-panel-head"><div><p className="eyebrow">LOCAL CONFIGURATION</p><h2>Evaluation rules</h2></div><span>Revisioned settings</span></div><p className="alerts-note">Rules read the local cache only. Missing or stale source data is shown as unknown and does not clear an active alert.</p><input className="alerts-search" aria-label="Find a rule" placeholder="Find a rule" value={query} onChange={e => setQuery(e.target.value)} />{filteredRules.map(rule => <RuleEditor key={rule.code} rule={rule} onSave={saveRule} />)}</section>}
    {view === 'policies' && <section className="alerts-panel"><div className="alerts-panel-head"><div><p className="eyebrow">DECLARED INTENT</p><h2>Rollout policies</h2></div><span>{selectedProject ? 'Project scoped' : 'Select a project first'}</span></div>{selectedProject ? <>
      <p className="alerts-note">A policy declares the release, required components and target date. It does not run a deployment. Environment comparison alerts are created only when equality is explicitly required.</p>
      <form className="policy-form" onSubmit={e => void savePolicy(e)}>
        <label>Release<select required value={policyDraft.releaseId} onChange={e => { const release = releases.find(x => x.id === e.target.value); setPolicyDraft({ ...policyDraft, releaseId: e.target.value, requiredReleaseComponentIds: release?.components.map(c => c.id) ?? [] }) }}><option value="">Choose release</option>{releases.map(release => <option key={release.id} value={release.id}>{release.name} · {release.status}</option>)}</select></label>
        <label>Target environment<select required value={policyDraft.environmentId} onChange={e => setPolicyDraft({ ...policyDraft, environmentId: e.target.value })}><option value="">Choose environment</option>{environments.filter(x => x.isActive).map(env => <option key={env.id} value={env.id}>{env.name}</option>)}</select></label>
        <label>Target date<input required type="datetime-local" value={policyDraft.targetAtUtc} onChange={e => setPolicyDraft({ ...policyDraft, targetAtUtc: e.target.value })} /></label>
        <label>Grace period (minutes)<input min="0" max="525600" type="number" value={policyDraft.gracePeriodMinutes} onChange={e => { const value = boundedInteger(e.target.value, 0, 525600); if (value !== null) setPolicyDraft({ ...policyDraft, gracePeriodMinutes: value }) }} /></label>
        <label>Compare against (optional)<select value={policyDraft.compareAgainstEnvironmentId} onChange={e => setPolicyDraft({ ...policyDraft, compareAgainstEnvironmentId: e.target.value })}><option value="">No equality policy</option>{environments.filter(x => x.isActive && x.id !== policyDraft.environmentId).map(env => <option key={env.id} value={env.id}>{env.name}</option>)}</select></label>
        <label className="policy-notes">Notes<input maxLength={1000} value={policyDraft.notes} onChange={e => setPolicyDraft({ ...policyDraft, notes: e.target.value })} /></label>
        <fieldset className="policy-components"><legend>Required release components</legend>{(releases.find(x => x.id === policyDraft.releaseId)?.components ?? []).map(component => <label key={component.id}><input type="checkbox" checked={requiredComponentIds.has(component.id)} onChange={e => setPolicyDraft({ ...policyDraft, requiredReleaseComponentIds: e.target.checked ? [...policyDraft.requiredReleaseComponentIds, component.id] : policyDraft.requiredReleaseComponentIds.filter(id => id !== component.id) })} />{component.componentName}</label>)}</fieldset>
        <button className="alerts-button" type="submit">Save rollout policy</button>
      </form>
      <h3 className="policy-list-title">Saved policies</h3>{policies.length === 0 ? <Empty>No rollout policies are configured for this project.</Empty> : policies.map(policy => <div className="saved-policy" key={policy.id}><div><strong>{releases.find(x => x.id === policy.releaseId)?.name ?? 'Release'} → {policy.environmentName}</strong><small>{policy.requiredReleaseComponentIds.length} required components · target {new Date(policy.targetAtUtc).toLocaleString()} · grace {policy.gracePeriodMinutes} min {policy.requireArtifactEquality ? `· equality with ${policy.compareAgainstEnvironmentName}` : ''}</small></div><span className={`coverage-state ${policy.isActive ? 'available' : ''}`}>{policy.isActive ? 'Active' : 'Inactive'}</span>{policy.isActive && <button className="alerts-link" onClick={() => void deactivatePolicy(policy)}>Deactivate</button>}</div>)}</> : <Empty>Create or select a project in the inventory first.</Empty>}</section>}
  </div>
}
function Stat({ label, value, detail, tone = '' }: { label: string; value: number; detail: string; tone?: string }) { return <article className={`alerts-stat ${tone}`}><span>{label}</span><strong>{value}</strong><small>{detail}</small></article> }
function Empty({ children }: { children: ReactNode }) { return <div className="alerts-empty">{children}</div> }
function RuleEditor({ rule, onSave }: { rule: Rule; onSave: (rule: Rule) => void }) { const [draft, setDraft] = useState(rule); return <div className="rule-row"><div className="rule-copy"><strong>{rule.name}</strong><small>{rule.description}</small><code>{rule.code} · revision {rule.revision}</code></div><label className="rule-toggle"><input type="checkbox" checked={draft.isEnabled} onChange={e => setDraft({ ...draft, isEnabled: e.target.checked })} /> Enabled</label><label>Severity<select value={draft.severity} onChange={e => setDraft({ ...draft, severity: e.target.value })}>{['Low', 'Medium', 'High', 'Critical'].map(x => <option key={x}>{x}</option>)}</select></label><label>Threshold (min)<input type="number" min="0" value={draft.thresholdMinutes} onChange={e => { const value = boundedInteger(e.target.value, 0, 525600); if (value !== null) setDraft({ ...draft, thresholdMinutes: value }) }} /></label><button className="alerts-button secondary" onClick={() => onSave(draft)}>Save</button></div> }
function boundedInteger(value: string, min: number, max: number) { if (!/^\d+$/.test(value)) return null; const parsed = Number(value); return Number.isSafeInteger(parsed) && parsed >= min && parsed <= max ? parsed : null }
function friendly(value: string) { return value.replace(/([a-z])([A-Z])/g, '$1 $2').replaceAll('_', ' ') }
