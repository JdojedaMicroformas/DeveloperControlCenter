import { useLanguage } from '../../shared/language'
import { useProjectContext } from '../../shared/projectContext'
import { useCallback, useEffect, useState, type FormEvent, type ReactNode } from 'react'
import { Modal } from '../../shared/ui/Modal'
import { RefreshIcon } from '../../shared/ui/Icons'
import type { PaletteSection } from '../../shared/ui/CommandPalette'
import {
  alertsApi,
  type AlertItem,
  type LocalRepositorySignal,
  type ProjectDashboard,
  type RolloutEnvironment,
  type RolloutPolicy,
  type RolloutRelease,
  type Rule,
  type Summary,
} from './api'
import './alerts.css'
import './alerts-policy.css'

type View = 'overview' | 'inbox' | 'rules' | 'policies'

type PendingAction =
  | { kind: 'acknowledge' | 'suppress' | 'resolve'; alert: AlertItem }
  | { kind: 'deactivatePolicy'; policy: RolloutPolicy }

export function AlertsDashboardPage({
  initialView = 'overview',
  onNavigate,
}: {
  initialView?: View
  onNavigate?: (section: PaletteSection) => void
}) {
  const { t, locale } = useLanguage()
  const { projects: globalProjects, activeProjectId, setActiveProjectId } = useProjectContext()

  const [view, setView] = useState<View>(initialView)
  const [loading, setLoading] = useState(true)
  const [summaries, setSummaries] = useState<Summary[]>([])
  const [repositories, setRepositories] = useState<LocalRepositorySignal[]>([])
  const [localSelectedProject, setLocalSelectedProject] = useState('')
  const selectedProject = activeProjectId || localSelectedProject
  const [dashboard, setDashboard] = useState<ProjectDashboard | null>(null)
  const [items, setItems] = useState<AlertItem[]>([])
  const [alertPage, setAlertPage] = useState({ page: 1, pageSize: 50, totalCount: 0 })
  const [rules, setRules] = useState<Rule[]>([])
  const [environments, setEnvironments] = useState<RolloutEnvironment[]>([])
  const [releases, setReleases] = useState<RolloutRelease[]>([])
  const [policies, setPolicies] = useState<RolloutPolicy[]>([])
  const [policyDraft, setPolicyDraft] = useState({
    releaseId: '',
    environmentId: '',
    targetAtUtc: '',
    gracePeriodMinutes: 0,
    requiredReleaseComponentIds: [] as string[],
    compareAgainstEnvironmentId: '',
    notes: '',
  })
  const [selected, setSelected] = useState<AlertItem | null>(null)
  const [status, setStatus] = useState('Loading local data…')
  const [snapshotAt, setSnapshotAt] = useState<Date | null>(null)
  const [error, setError] = useState('')
  const [query, setQuery] = useState('')

  // Modal state (replaces native window.prompt)
  const [pendingAction, setPendingAction] = useState<PendingAction | null>(null)
  const [actionReason, setActionReason] = useState('')
  const [actionExpiry, setActionExpiry] = useState('')
  const [actionError, setActionError] = useState('')
  const [actionBusy, setActionBusy] = useState(false)

  const load = useCallback(async () => {
    setError('')
    try {
      const [projectRows, alertRows, ruleRows, repoRows] = await Promise.all([
        alertsApi.summaries(),
        alertsApi.list('', alertPage.page),
        alertsApi.rules(),
        alertsApi.repositories().catch(() => [] as LocalRepositorySignal[]),
      ])
      setSummaries(projectRows)
      setRepositories(repoRows)
      setItems(alertRows.items)
      setAlertPage({ page: alertRows.page, pageSize: alertRows.pageSize, totalCount: alertRows.totalCount })
      setRules(ruleRows)
      const projectId = activeProjectId || localSelectedProject || projectRows[0]?.projectId || ''
      if (projectId) {
        if (!localSelectedProject) setLocalSelectedProject(projectId)
        setDashboard(await alertsApi.dashboard(projectId))
      } else {
        setDashboard(null)
      }
      setSnapshotAt(new Date())
      setStatus('Local snapshot · {0}')
    } catch (e) {
      setError(e instanceof Error ? e.message : 'Could not load local dashboard')
      setStatus('Local data unavailable')
    } finally {
      setLoading(false)
    }
  }, [activeProjectId, localSelectedProject, alertPage.page])

  useEffect(() => {
    const timer = window.setTimeout(() => {
      void load()
    }, 0)
    return () => window.clearTimeout(timer)
  }, [load])

  useEffect(() => {
    if (view !== 'policies' || !selectedProject) return
    let alive = true
    void Promise.all([
      alertsApi.environments(selectedProject),
      alertsApi.releases(selectedProject),
      alertsApi.policies(selectedProject),
    ])
      .then(([envRows, releaseRows, policyRows]) => {
        if (!alive) return
        setEnvironments(envRows)
        setReleases(releaseRows)
        setPolicies(policyRows)
        setError('')
      })
      .catch(e => {
        if (alive) setError(e instanceof Error ? e.message : 'Could not load rollout policies')
      })
    return () => {
      alive = false
    }
  }, [view, selectedProject])

  const changeProject = async (id: string) => {
    setLocalSelectedProject(id)
    setActiveProjectId(id)
    try {
      setDashboard(id ? await alertsApi.dashboard(id) : null)
    } catch (e) {
      setError(e instanceof Error ? e.message : t('Could not load project'))
    }
  }

  function openActionModal(next: PendingAction) {
    setPendingAction(next)
    setActionReason('')
    setActionExpiry('')
    setActionError('')
  }

  function closeActionModal() {
    if (actionBusy) return
    setPendingAction(null)
    setActionError('')
  }

  async function submitActionModal(event: FormEvent) {
    event.preventDefault()
    if (!pendingAction) return

    const trimmedReason = actionReason.trim()
    const requiresReason = pendingAction.kind !== 'acknowledge'
    if (requiresReason && !trimmedReason) {
      setActionError(t('A reason is required.'))
      return
    }

    let expiresAtUtc: string | null = null
    if (pendingAction.kind === 'suppress' && actionExpiry.trim()) {
      const date = new Date(actionExpiry)
      if (Number.isNaN(date.getTime())) {
        setActionError(t('Enter a valid expiry date and time.'))
        return
      }
      expiresAtUtc = date.toISOString()
    }

    setActionBusy(true)
    setActionError('')
    try {
      if (pendingAction.kind === 'deactivatePolicy') {
        await alertsApi.deactivatePolicy(pendingAction.policy.id, trimmedReason)
        setPolicies(await alertsApi.policies(selectedProject))
      } else {
        const updated =
          pendingAction.kind === 'acknowledge'
            ? await alertsApi.acknowledge(pendingAction.alert.id, 'Local user', trimmedReason)
            : pendingAction.kind === 'resolve'
              ? await alertsApi.resolve(pendingAction.alert.id, 'Local user', trimmedReason)
              : await alertsApi.suppress(pendingAction.alert.id, 'Local user', trimmedReason, expiresAtUtc)
        setSelected(updated)
        await load()
      }
      setPendingAction(null)
    } catch (e) {
      setActionError(
        e instanceof Error
          ? e.message
          : t(pendingAction.kind === 'deactivatePolicy' ? 'Could not deactivate policy' : 'Action failed'),
      )
    } finally {
      setActionBusy(false)
    }
  }

  const scopedSummaries = activeProjectId
    ? summaries.filter(row => row.projectId === activeProjectId)
    : summaries

  const filteredAlerts = items.filter(item => {
    if (activeProjectId && item.projectId && item.projectId !== activeProjectId) return false
    return `${item.title} ${item.description} ${item.ruleName} ${item.sourceKey}`.toLowerCase().includes(query.toLowerCase())
  })
  const filteredRules = rules.filter(rule =>
    `${rule.name} ${rule.code} ${rule.description}`.toLowerCase().includes(query.toLowerCase()),
  )
  const requiredComponentIds = new Set(policyDraft.requiredReleaseComponentIds)

  const runEvaluation = async (full: boolean) => {
    try {
      await alertsApi.evaluate(full)
      await load()
    } catch (e) {
      setError(e instanceof Error ? e.message : t('Evaluation failed'))
    }
  }

  const saveRule = async (rule: Rule) => {
    try {
      await alertsApi.updateRule(rule)
      await load()
    } catch (e) {
      setError(e instanceof Error ? e.message : t('Could not save rule'))
    }
  }

  const savePolicy = async (event: FormEvent) => {
    event.preventDefault()
    if (
      !policyDraft.releaseId ||
      !policyDraft.environmentId ||
      policyDraft.requiredReleaseComponentIds.length === 0 ||
      !policyDraft.targetAtUtc
    ) {
      setError(t('Choose a release, target environment, date and at least one required component.'))
      return
    }
    try {
      await alertsApi.savePolicy({
        releaseId: policyDraft.releaseId,
        environmentId: policyDraft.environmentId,
        targetAtUtc: new Date(policyDraft.targetAtUtc).toISOString(),
        gracePeriodMinutes: policyDraft.gracePeriodMinutes,
        requiredReleaseComponentIds: policyDraft.requiredReleaseComponentIds,
        compareAgainstEnvironmentId: policyDraft.compareAgainstEnvironmentId || null,
        requireArtifactEquality: Boolean(policyDraft.compareAgainstEnvironmentId),
        isActive: true,
        notes: policyDraft.notes,
      })
      setPolicies(await alertsApi.policies(selectedProject))
      setStatus('Rollout policy saved locally')
      setError('')
    } catch (e) {
      setError(e instanceof Error ? e.message : t('Could not save rollout policy'))
    }
  }

  const modalTitle = !pendingAction
    ? ''
    : pendingAction.kind === 'acknowledge'
      ? t('Acknowledge episode')
      : pendingAction.kind === 'suppress'
        ? t('Suppress condition')
        : pendingAction.kind === 'resolve'
          ? t('Resolve episode')
          : t('Deactivate rollout policy')

  const modalReasonLabel = !pendingAction
    ? ''
    : pendingAction.kind === 'acknowledge'
      ? t('Optional note for the history:')
      : pendingAction.kind === 'suppress'
        ? t('Reason for suppressing this condition:')
        : pendingAction.kind === 'resolve'
          ? t('Reason for resolving this episode:')
          : t('Reason for deactivating this policy:')

  return (
    <div className="alerts-page">
      <div className="alerts-heading">
        <div>
          <p className="eyebrow">{t('LOCAL SIGNALS')}</p>
          <h1>
            {view === 'inbox'
              ? t('Alert inbox')
              : view === 'rules'
                ? t('Alert settings')
                : t('Delivery dashboard')}
          </h1>
          <p className="subtitle">{t('A local view of cached Jira, GitHub, Codex, release and SQL data.')}</p>
        </div>
        <div className="alerts-toolbar">
          <span className="alerts-freshness">{t(status, snapshotAt?.toLocaleTimeString(locale))}</span>
          <button type="button" className="alerts-button secondary" onClick={() => void load()}>
            <RefreshIcon size={14} />
            {t('Refresh view')}
          </button>
          <button type="button" className="alerts-button" onClick={() => void runEvaluation(false)}>
            {t('Evaluate local data')}
          </button>
        </div>
      </div>

      {error && (
        <div role="alert" className="alerts-error">
          {t(error)}
        </div>
      )}

      <div className="alerts-tabs" role="tablist">
        <button
          type="button"
          role="tab"
          aria-selected={view === 'overview'}
          className={view === 'overview' ? 'selected' : ''}
          onClick={() => setView('overview')}
        >
          {t('Overview')}
        </button>
        <button
          type="button"
          role="tab"
          aria-selected={view === 'inbox'}
          className={view === 'inbox' ? 'selected' : ''}
          onClick={() => setView('inbox')}
        >
          {t('Alert inbox')}{' '}
          <b>{items.filter(x => x.state !== 'Resolved').length}</b>
        </button>
        <button
          type="button"
          role="tab"
          aria-selected={view === 'rules'}
          className={view === 'rules' ? 'selected' : ''}
          onClick={() => setView('rules')}
        >
          {t('Rules')}
        </button>
        <button
          type="button"
          role="tab"
          aria-selected={view === 'policies'}
          className={view === 'policies' ? 'selected' : ''}
          onClick={() => setView('policies')}
        >
          {t('Rollout policies')}
        </button>
      </div>

      {view === 'overview' && (
        <>
          {loading ? (
            <section className="alerts-stat-grid" aria-busy="true">
              {[0, 1, 2, 3].map(idx => (
                <div className="alerts-stat" key={idx}>
                  <div className="ui-skeleton" style={{ height: 14, width: '55%' }} />
                  <div className="ui-skeleton" style={{ height: 30, width: '40%', marginTop: 6 }} />
                  <div className="ui-skeleton" style={{ height: 12, width: '70%', marginTop: 6 }} />
                </div>
              ))}
            </section>
          ) : (
            <section className="alerts-stat-grid">
              <Stat
                label={t('Active alerts')}
                value={scopedSummaries.reduce((n, x) => n + x.activeAlerts, 0)}
                detail={t('Current local episodes')}
                onClick={() => setView('inbox')}
              />
              <Stat
                label={t('Critical')}
                value={scopedSummaries.reduce((n, x) => n + x.criticalAlerts, 0)}
                detail={t('Requires attention')}
                tone="red"
                onClick={() => setView('inbox')}
              />
              <Stat
                label={t('Open pull requests')}
                value={scopedSummaries.reduce((n, x) => n + x.openPullRequests, 0)}
                detail={t('From GitHub cache')}
                onClick={onNavigate ? () => onNavigate('github') : undefined}
              />
              <Stat
                label={t('Pending deployments')}
                value={scopedSummaries.reduce((n, x) => n + x.pendingDeployments, 0)}
                detail={t('Explicit rollout policies')}
                tone="amber"
                onClick={onNavigate ? () => onNavigate('deployments') : undefined}
              />
            </section>
          )}

          {!loading && (
            <AttentionQueue
              summaries={scopedSummaries}
              alerts={filteredAlerts}
              repositories={activeProjectId ? repositories.filter(r => r.projectId === activeProjectId) : repositories}
              onInspectAlert={alert => {
                setSelected(alert)
                setView('inbox')
              }}
              onNavigateProject={(section, projectId) => {
                if (projectId) setActiveProjectId(projectId)
                onNavigate?.(section)
              }}
            />
          )}

          <section className="alerts-panel">
            <div className="alerts-panel-head">
              <div>
                <p className="eyebrow">{t('PROJECTS')}</p>
                <h2>{t('Workspace overview')}</h2>
              </div>
              <span>
                {summaries.length} {t('projects')}
              </span>
            </div>
            {summaries.length === 0 ? (
              <Empty>{t('No project data has been inventoried yet.')}</Empty>
            ) : (
              <div className="alerts-project-list">
                {summaries.map(row => {
                  const health = projectHealth(row)
                  return (
                    <button
                      type="button"
                      key={row.projectId}
                      className={`alerts-project-row ${selectedProject === row.projectId ? 'active' : ''}`}
                      onClick={() => void changeProject(row.projectId)}
                    >
                      <span className="project-avatar">{row.projectName.slice(0, 1).toUpperCase()}</span>
                      <span className="project-name">
                        <strong>{row.projectName}</strong>
                        <small>
                          {row.activeAlerts} {t('active alerts ·')} {row.openJiraIssues} Jira · {row.openPullRequests}{' '}
                          {t('PRs')}
                        </small>
                      </span>
                      <span className={`project-health-pill ${health.tone}`}>{t(health.label)}</span>
                      <span className={`project-indicator ${row.criticalAlerts ? 'critical' : ''}`}>
                        {row.criticalAlerts ? t('{0} critical', row.criticalAlerts) : t('View details')} ›
                      </span>
                    </button>
                  )
                })}
              </div>
            )}
          </section>

          {dashboard && (
            <>
              <div className="alerts-project-title">
                <div>
                  <p className="eyebrow">{t('PROJECT DASHBOARD')}</p>
                  <h2>{dashboard.projectName}</h2>
                  {globalProjects.find(p => p.id === dashboard.projectId)?.description && (
                    <p className="subtitle">
                      {globalProjects.find(p => p.id === dashboard.projectId)?.description}
                    </p>
                  )}
                </div>
                <select
                  aria-label={t('Select project')}
                  value={selectedProject}
                  onChange={e => void changeProject(e.target.value)}
                >
                  {summaries.map(row => (
                    <option key={row.projectId} value={row.projectId}>
                      {row.projectName}
                    </option>
                  ))}
                </select>
              </div>

              <ProjectSetupChecklist dashboard={dashboard} onNavigate={onNavigate} />

              <ProjectRepositoriesCard
                repositories={repositories.filter(repo => repo.projectId === dashboard.projectId)}
                onOpen={(id, target) =>
                  void alertsApi.openRepository(id, target).catch(e => setError(e instanceof Error ? e.message : t('Action failed')))
                }
                onManage={() => onNavigate?.('inventory')}
              />

              <div className="alerts-section-grid">
                {dashboard.sections.map(section => {
                  const target = sectionTarget(section.code)
                  const clickable = Boolean(target && onNavigate)
                  return (
                    <button
                      type="button"
                      className={`alerts-section-card ${clickable ? 'clickable' : ''}`}
                      key={section.code}
                      disabled={!clickable}
                      onClick={() => target && onNavigate?.(target)}
                    >
                      <div className="section-icon">{section.code.slice(0, 1).toUpperCase()}</div>
                      <div>
                        <strong>{section.title}</strong>
                        <p>
                          {section.hasData
                            ? t('{0} items · {1} alerts', section.itemCount, section.alertCount)
                            : section.emptyState || t('No data available')}
                        </p>
                      </div>
                      <span className={section.hasData ? 'coverage-state available' : 'coverage-state unknown'}>
                        {section.hasData ? t('Cached') : t('Unknown')}
                      </span>
                    </button>
                  )
                })}
              </div>

              <section className="alerts-panel">
                <div className="alerts-panel-head">
                  <div className="coverage-head-with-ring">
                    <CoverageRing items={dashboard.coverage} label={t('Coverage')} healthyLabel={t('healthy')} />
                    <div>
                      <p className="eyebrow">{t('SOURCE COVERAGE')}</p>
                      <h2>{t('Data freshness')}</h2>
                    </div>
                  </div>
                  <span>
                    {t('As of')} {new Date(dashboard.asOfUtc).toLocaleString(locale)}
                  </span>
                </div>
                <div className="coverage-grid">
                  {dashboard.coverage.map(item => (
                    <div key={item.sourceCode} className="coverage-card">
                      <span className={`coverage-dot ${item.state.toLowerCase()}`} />
                      <strong>{friendly(item.sourceCode)}</strong>
                      <small>
                        {t(item.state)}
                        {item.lastSuccessfulSyncAtUtc
                          ? ` · ${new Date(item.lastSuccessfulSyncAtUtc).toLocaleString(locale)}`
                          : ''}
                      </small>
                    </div>
                  ))}
                </div>
              </section>
            </>
          )}
        </>
      )}

      {view === 'inbox' && (
        <div className="alerts-workspace">
          <section className="alerts-panel inbox-list">
            <div className="alerts-panel-head">
              <div>
                <p className="eyebrow">{t('HISTORY + ACTIVE')}</p>
                <h2>{t('Episodes')}</h2>
              </div>
              <button type="button" className="alerts-link" onClick={() => void runEvaluation(true)}>
                {t('Reconcile all')}
              </button>
            </div>
            <input
              className="alerts-search"
              aria-label={t('Search alerts on this page')}
              placeholder={t('Search this page')}
              value={query}
              onChange={e => setQuery(e.target.value)}
            />
            {filteredAlerts.length === 0 ? (
              <Empty>{t('No alerts match this search.')}</Empty>
            ) : (
              filteredAlerts.map(item => (
                <button
                  type="button"
                  key={item.id}
                  className={`alert-row ${selected?.id === item.id ? 'active' : ''}`}
                  onClick={() => setSelected(item)}
                >
                  <span className={`severity-dot ${item.severity.toLowerCase()}`} />
                  <span className="alert-row-content">
                    <strong>{item.title}</strong>
                    <small>
                      {item.ruleName} · {item.sourceKey}
                    </small>
                    <small>{new Date(item.lastDetectedAtUtc).toLocaleString(locale)}</small>
                  </span>
                  <span className={`alert-state ${item.state.toLowerCase()}`}>{t(item.state)}</span>
                </button>
              ))
            )}
            <div className="alerts-pagination">
              <button
                type="button"
                className="alerts-button secondary"
                disabled={alertPage.page <= 1}
                onClick={() => setAlertPage(x => ({ ...x, page: x.page - 1 }))}
              >
                {t('Previous')}
              </button>
              <span>
                {t('Page')} {alertPage.page} · {alertPage.totalCount} {t('episodes')}
              </span>
              <button
                type="button"
                className="alerts-button secondary"
                disabled={alertPage.page * alertPage.pageSize >= alertPage.totalCount}
                onClick={() => setAlertPage(x => ({ ...x, page: x.page + 1 }))}
              >
                {t('Next')}
              </button>
            </div>
          </section>

          <section className="alerts-panel alert-detail">
            {selected ? (
              <>
                <p className="eyebrow">
                  {selected.ruleCode} · {selected.scopeKey}
                </p>
                <h2>{selected.title}</h2>
                <p className="alert-description">{selected.description}</p>
                <div className="detail-tags">
                  <span className={`severity-tag ${selected.severity.toLowerCase()}`}>{t(selected.severity)}</span>
                  <span className={`alert-state ${selected.state.toLowerCase()}`}>{t(selected.state)}</span>
                  {selected.isSuppressed && <span>{t('Suppressed')}</span>}
                </div>
                <div className="detail-actions">
                  {selected.state !== 'Resolved' && (
                    <>
                      <button
                        type="button"
                        className="alerts-button secondary"
                        onClick={() => openActionModal({ kind: 'acknowledge', alert: selected })}
                      >
                        {t('Acknowledge')}
                      </button>
                      <button
                        type="button"
                        className="alerts-button secondary"
                        onClick={() => openActionModal({ kind: 'suppress', alert: selected })}
                      >
                        {t('Suppress')}
                      </button>
                      <button
                        type="button"
                        className="alerts-button danger"
                        onClick={() => openActionModal({ kind: 'resolve', alert: selected })}
                      >
                        {t('Resolve')}
                      </button>
                    </>
                  )}
                </div>
                <h3>{t('History')}</h3>
                <div className="alert-events">
                  {selected.events.map(event => (
                    <div className="event-row" key={event.id}>
                      <span className="event-line" />
                      <div>
                        <strong>{t(event.kind)}</strong>
                        <small>
                          {event.actor} · {new Date(event.occurredAtUtc).toLocaleString(locale)}
                        </small>
                        {event.reason && <p>{event.reason}</p>}
                      </div>
                    </div>
                  ))}
                </div>
              </>
            ) : (
              <Empty>{t('Select an episode to review its history.')}</Empty>
            )}
          </section>
        </div>
      )}

      {view === 'rules' && (
        <section className="alerts-panel">
          <div className="alerts-panel-head">
            <div>
              <p className="eyebrow">{t('LOCAL CONFIGURATION')}</p>
              <h2>{t('Evaluation rules')}</h2>
            </div>
            <span>{t('Revisioned settings')}</span>
          </div>
          <p className="alerts-note">
            {t(
              'Rules read the local cache only. Missing or stale source data is shown as unknown and does not clear an active alert.',
            )}
          </p>
          <input
            className="alerts-search"
            aria-label={t('Find a rule')}
            placeholder={t('Find a rule')}
            value={query}
            onChange={e => setQuery(e.target.value)}
          />
          {filteredRules.map(rule => (
            <RuleEditor key={rule.code} rule={rule} onSave={saveRule} />
          ))}
        </section>
      )}

      {view === 'policies' && (
        <section className="alerts-panel">
          <div className="alerts-panel-head">
            <div>
              <p className="eyebrow">{t('DECLARED INTENT')}</p>
              <h2>{t('Rollout policies')}</h2>
            </div>
            <span>{selectedProject ? t('Project scoped') : t('Select a project first')}</span>
          </div>
          {selectedProject ? (
            <>
              <p className="alerts-note">
                {t(
                  'A policy declares the release, required components and target date. It does not run a deployment. Environment comparison alerts are created only when equality is explicitly required.',
                )}
              </p>
              <form className="policy-form" onSubmit={e => void savePolicy(e)}>
                <label>
                  {t('Release')}
                  <select
                    required
                    value={policyDraft.releaseId}
                    onChange={e => {
                      const release = releases.find(x => x.id === e.target.value)
                      setPolicyDraft({
                        ...policyDraft,
                        releaseId: e.target.value,
                        requiredReleaseComponentIds: release?.components.map(c => c.id) ?? [],
                      })
                    }}
                  >
                    <option value="">{t('Choose release')}</option>
                    {releases.map(release => (
                      <option key={release.id} value={release.id}>
                        {release.name} · {t(release.status)}
                      </option>
                    ))}
                  </select>
                </label>
                <label>
                  {t('Target environment')}
                  <select
                    required
                    value={policyDraft.environmentId}
                    onChange={e => setPolicyDraft({ ...policyDraft, environmentId: e.target.value })}
                  >
                    <option value="">{t('Choose environment')}</option>
                    {environments
                      .filter(x => x.isActive)
                      .map(env => (
                        <option key={env.id} value={env.id}>
                          {env.name}
                        </option>
                      ))}
                  </select>
                </label>
                <label>
                  {t('Target date')}
                  <input
                    required
                    type="datetime-local"
                    value={policyDraft.targetAtUtc}
                    onChange={e => setPolicyDraft({ ...policyDraft, targetAtUtc: e.target.value })}
                  />
                </label>
                <details className="ui-advanced">
                  <summary>{t('Advanced options')}</summary>
                  <div className="ui-advanced-grid">
                    <label>
                      {t('Grace period (minutes)')}
                      <input
                        min="0"
                        max="525600"
                        type="number"
                        value={policyDraft.gracePeriodMinutes}
                        onChange={e => {
                          const value = boundedInteger(e.target.value, 0, 525600)
                          if (value !== null) setPolicyDraft({ ...policyDraft, gracePeriodMinutes: value })
                        }}
                      />
                    </label>
                    <label>
                      {t('Compare against (optional)')}
                      <select
                        value={policyDraft.compareAgainstEnvironmentId}
                        onChange={e => setPolicyDraft({ ...policyDraft, compareAgainstEnvironmentId: e.target.value })}
                      >
                        <option value="">{t('No equality policy')}</option>
                        {environments
                          .filter(x => x.isActive && x.id !== policyDraft.environmentId)
                          .map(env => (
                            <option key={env.id} value={env.id}>
                              {env.name}
                            </option>
                          ))}
                      </select>
                    </label>
                    <label className="policy-notes">
                      {t('Notes')}
                      <input
                        maxLength={1000}
                        value={policyDraft.notes}
                        onChange={e => setPolicyDraft({ ...policyDraft, notes: e.target.value })}
                      />
                    </label>
                  </div>
                </details>
                <fieldset className="policy-components">
                  <legend>{t('Required release components')}</legend>
                  {(releases.find(x => x.id === policyDraft.releaseId)?.components ?? []).map(component => (
                    <label key={component.id}>
                      <input
                        type="checkbox"
                        checked={requiredComponentIds.has(component.id)}
                        onChange={e =>
                          setPolicyDraft({
                            ...policyDraft,
                            requiredReleaseComponentIds: e.target.checked
                              ? [...policyDraft.requiredReleaseComponentIds, component.id]
                              : policyDraft.requiredReleaseComponentIds.filter(id => id !== component.id),
                          })
                        }
                      />
                      {component.componentName}
                    </label>
                  ))}
                </fieldset>
                <button className="alerts-button" type="submit">
                  {t('Save rollout policy')}
                </button>
              </form>

              <h3 className="policy-list-title">{t('Saved policies')}</h3>
              {policies.length === 0 ? (
                <Empty>{t('No rollout policies are configured for this project.')}</Empty>
              ) : (
                policies.map(policy => (
                  <div className="saved-policy" key={policy.id}>
                    <div>
                      <strong>
                        {releases.find(x => x.id === policy.releaseId)?.name ?? t('Release')} → {policy.environmentName}
                      </strong>
                      <small>
                        {policy.requiredReleaseComponentIds.length} {t('required components · target')}{' '}
                        {new Date(policy.targetAtUtc).toLocaleString(locale)} {t('· grace')} {policy.gracePeriodMinutes}{' '}
                        min{' '}
                        {policy.requireArtifactEquality
                          ? t('· equality with {0}', policy.compareAgainstEnvironmentName)
                          : ''}
                      </small>
                    </div>
                    <span className={`coverage-state ${policy.isActive ? 'available' : ''}`}>
                      {policy.isActive ? t('Active') : t('Inactive')}
                    </span>
                    {policy.isActive && (
                      <button
                        type="button"
                        className="alerts-link danger"
                        onClick={() => openActionModal({ kind: 'deactivatePolicy', policy })}
                      >
                        {t('Deactivate')}
                      </button>
                    )}
                  </div>
                ))
              )}
            </>
          ) : (
            <Empty>{t('Create or select a project in the inventory first.')}</Empty>
          )}
        </section>
      )}

      <Modal
        open={pendingAction !== null}
        title={modalTitle}
        eyebrow={pendingAction && pendingAction.kind !== 'deactivatePolicy' ? pendingAction.alert.ruleCode : undefined}
        description={
          pendingAction && pendingAction.kind !== 'deactivatePolicy'
            ? pendingAction.alert.title
            : pendingAction?.kind === 'deactivatePolicy'
              ? `${pendingAction.policy.environmentName}`
              : undefined
        }
        closeLabel={t('Close dialog')}
        onClose={closeActionModal}
      >
        <form className="ui-modal-form" onSubmit={e => void submitActionModal(e)}>
          <label>
            {modalReasonLabel}
            <textarea
              autoFocus
              rows={3}
              required={pendingAction?.kind !== 'acknowledge'}
              value={actionReason}
              onChange={e => setActionReason(e.target.value)}
            />
          </label>

          {pendingAction?.kind === 'suppress' && (
            <label>
              {t('Suppression expiry (optional)')}
              <input
                type="datetime-local"
                value={actionExpiry}
                onChange={e => setActionExpiry(e.target.value)}
              />
              <small className="alerts-modal-hint">{t('Leave empty for no expiry.')}</small>
            </label>
          )}

          {actionError && (
            <p role="alert" className="ui-modal-error">
              {actionError}
            </p>
          )}

          <div className="ui-modal-actions">
            <button type="button" className="alerts-button secondary" disabled={actionBusy} onClick={closeActionModal}>
              {t('Cancel')}
            </button>
            <button
              type="submit"
              className={`alerts-button ${pendingAction?.kind === 'resolve' || pendingAction?.kind === 'deactivatePolicy' ? 'danger-solid' : ''}`}
              disabled={actionBusy}
            >
              {t('Confirm')}
            </button>
          </div>
        </form>
      </Modal>
    </div>
  )
}

function Stat({
  label,
  value,
  detail,
  tone = '',
  onClick,
}: {
  label: string
  value: number
  detail: string
  tone?: string
  onClick?: () => void
}) {
  if (onClick) {
    return (
      <button type="button" className={`alerts-stat clickable ${tone}`} onClick={onClick}>
        <span>{label}</span>
        <strong>{value}</strong>
        <small>{detail}</small>
      </button>
    )
  }
  return (
    <article className={`alerts-stat ${tone}`}>
      <span>{label}</span>
      <strong>{value}</strong>
      <small>{detail}</small>
    </article>
  )
}

function CoverageRing({
  items,
  label,
  healthyLabel,
}: {
  items: { state: string }[]
  label: string
  healthyLabel: string
}) {
  const total = items.length
  const healthy = items.filter(item =>
    ['connected', 'fresh', 'available', 'online'].includes(item.state.toLowerCase()),
  ).length
  const ratio = total > 0 ? healthy / total : 0
  const radius = 17
  const circumference = 2 * Math.PI * radius
  const dashOffset = circumference * (1 - ratio)

  return (
    <div className="coverage-ring" title={`${label}: ${healthy}/${total} ${healthyLabel}`}>
      <svg width="42" height="42" viewBox="0 0 42 42" aria-hidden="true">
        <circle className="coverage-ring-track" cx="21" cy="21" r={radius} strokeWidth="4" fill="none" />
        <circle
          className="coverage-ring-fill"
          cx="21"
          cy="21"
          r={radius}
          strokeWidth="4"
          fill="none"
          strokeDasharray={circumference}
          strokeDashoffset={dashOffset}
          transform="rotate(-90 21 21)"
        />
      </svg>
      <span>
        {healthy}/{total}
      </span>
    </div>
  )
}

type QueueEntry = {
  id: string
  priority: number
  tone: 'critical' | 'warning' | 'info'
  projectLabel?: string
  title: string
  detail: string
  actionLabel: string
  onAction: () => void
}

function AttentionQueue({
  summaries,
  alerts,
  repositories,
  onInspectAlert,
  onNavigateProject,
}: {
  summaries: Summary[]
  alerts: AlertItem[]
  repositories: LocalRepositorySignal[]
  onInspectAlert: (alert: AlertItem) => void
  onNavigateProject: (section: PaletteSection, projectId?: string | null) => void
}) {
  const { t } = useLanguage()
  const entries: QueueEntry[] = []

  const severityRank: Record<string, number> = { Critical: 0, High: 1, Medium: 2, Low: 3 }
  const activeAlerts = [...alerts]
    .filter(item => item.state !== 'Resolved')
    .sort((a, b) => (severityRank[a.severity] ?? 9) - (severityRank[b.severity] ?? 9))
    .slice(0, 5)

  for (const alert of activeAlerts) {
    const projectName = summaries.find(s => s.projectId === alert.projectId)?.projectName
    entries.push({
      id: `alert-${alert.id}`,
      priority: alert.severity === 'Critical' ? 0 : alert.severity === 'High' ? 1 : 3,
      tone: alert.severity === 'Critical' || alert.severity === 'High' ? 'critical' : 'warning',
      projectLabel: projectName,
      title: alert.title,
      detail: `${t(alert.severity)} · ${t(alert.ruleName)}`,
      actionLabel: t('Review alert'),
      onAction: () => onInspectAlert(alert),
    })
  }

  for (const summary of summaries) {
    if (summary.failedDeployments > 0) {
      entries.push({
        id: `failed-deploy-${summary.projectId}`,
        priority: 1,
        tone: 'critical',
        projectLabel: summary.projectName,
        title: t('{0} failed deployment(s) in {1}', summary.failedDeployments, summary.projectName),
        detail: t('Deployments'),
        actionLabel: t('Open deployments'),
        onAction: () => onNavigateProject('deployments', summary.projectId),
      })
    }
    if (summary.failedSqlScripts > 0) {
      entries.push({
        id: `failed-sql-${summary.projectId}`,
        priority: 1,
        tone: 'critical',
        projectLabel: summary.projectName,
        title: t('{0} failed SQL script(s) in {1}', summary.failedSqlScripts, summary.projectName),
        detail: t('SQL scripts'),
        actionLabel: t('Open SQL scripts'),
        onAction: () => onNavigateProject('sql-scripts', summary.projectId),
      })
    }
    if (summary.pendingDeployments > 0) {
      entries.push({
        id: `pending-deploy-${summary.projectId}`,
        priority: 4,
        tone: 'warning',
        projectLabel: summary.projectName,
        title: t('{0} pending deployment(s) in {1}', summary.pendingDeployments, summary.projectName),
        detail: t('Explicit rollout policies'),
        actionLabel: t('Open deployments'),
        onAction: () => onNavigateProject('deployments', summary.projectId),
      })
    }

    const seenConnector = new Set<string>()
    for (const cov of summary.coverage) {
      const state = cov.state.toLowerCase()
      if (!['offline', 'stale', 'error'].includes(state)) continue
      const target = sectionTarget(cov.sourceCode)
      if (!target || seenConnector.has(`${summary.projectId}-${cov.sourceCode}`)) continue
      seenConnector.add(`${summary.projectId}-${cov.sourceCode}`)
      entries.push({
        id: `cov-${summary.projectId}-${cov.sourceCode}`,
        priority: 3,
        tone: 'warning',
        projectLabel: summary.projectName,
        title: t('{0} connector is {1}', friendly(cov.sourceCode), t(cov.state)),
        detail: cov.safeMessage || t('Data freshness'),
        actionLabel: t('Open connector'),
        onAction: () => onNavigateProject(target, summary.projectId),
      })
    }
  }

  for (const repo of repositories) {
    const repoName = repo.path.split(/[\\/]/).filter(Boolean).at(-1) ?? repo.path
    const hasRemote = Boolean(repo.remoteUrl || (repo.remotes && repo.remotes.length > 0))
    if (!hasRemote) {
      entries.push({
        id: `repo-no-remote-${repo.id}`,
        priority: 2,
        tone: 'warning',
        projectLabel: repo.projectName ?? undefined,
        title: t('No GitHub/remote repository configured for {0}', repoName),
        detail: t('This repository exists only on this computer. Create a GitHub repo and add origin.'),
        actionLabel: t('Open repositories'),
        onAction: () => onNavigateProject('inventory', repo.projectId),
      })
    }
    if (repo.status !== 'Dirty' && repo.status !== 'Missing') continue
    const missing = repo.status === 'Missing'
    entries.push({
      id: `repo-${repo.id}`,
      priority: missing ? 2 : 5,
      tone: missing ? 'critical' : 'info',
      projectLabel: repo.projectName ?? undefined,
      title: missing
        ? t('Repository missing or moved: {0}', repoName)
        : t('Uncommitted local changes in {0}', repoName),
      detail: t('Branch {0} · {1}', repo.currentBranch ?? t('Detached'), repo.path),
      actionLabel: t('Open repositories'),
      onAction: () => onNavigateProject('inventory', repo.projectId),
    })
  }

  entries.sort((a, b) => a.priority - b.priority)
  const visible = entries.slice(0, 8)

  return (
    <section className="alerts-panel attention-queue">
      <div className="alerts-panel-head">
        <div>
          <p className="eyebrow">{t('NEEDS ATTENTION TODAY')}</p>
          <h2>{t('Action queue')}</h2>
        </div>
        <span>{visible.length > 0 ? t('{0} items', entries.length) : t('All clear')}</span>
      </div>

      {visible.length === 0 ? (
        <div className="attention-clear">
          <span className="attention-clear-icon" aria-hidden="true">✓</span>
          <div>
            <strong>{t('All clear')}</strong>
            <p>{t('No urgent issues or pending local changes in this scope.')}</p>
          </div>
        </div>
      ) : (
        <div className="attention-list">
          {visible.map(entry => (
            <div className={`attention-row ${entry.tone}`} key={entry.id}>
              <span className={`attention-dot ${entry.tone}`} />
              <div className="attention-copy">
                <div className="attention-title-line">
                  <strong>{entry.title}</strong>
                  {entry.projectLabel && <span className="attention-project-tag">{entry.projectLabel}</span>}
                </div>
                <small>{entry.detail}</small>
              </div>
              <button type="button" className="alerts-button secondary" onClick={entry.onAction}>
                {entry.actionLabel}
              </button>
            </div>
          ))}
        </div>
      )}
    </section>
  )
}

function projectHealth(row: Summary): { tone: 'healthy' | 'attention' | 'critical'; label: string } {
  if (row.criticalAlerts > 0 || row.failedDeployments > 0 || row.failedSqlScripts > 0) {
    return { tone: 'critical', label: 'Critical' }
  }
  if (row.activeAlerts > 0 || row.failedCiChecks > 0 || row.pendingDeployments > 0) {
    return { tone: 'attention', label: 'Attention' }
  }
  return { tone: 'healthy', label: 'Healthy' }
}

function ProjectRepositoriesCard({
  repositories,
  onOpen,
  onManage,
}: {
  repositories: LocalRepositorySignal[]
  onOpen: (id: string, target: 'explorer' | 'vscode' | 'terminal') => void
  onManage: () => void
}) {
  const { t } = useLanguage()
  if (repositories.length === 0) return null

  return (
    <section className="alerts-panel project-repos-panel">
      <div className="alerts-panel-head">
        <div>
          <p className="eyebrow">{t('PROJECT CODE')}</p>
          <h2>{t('Project repositories')}</h2>
        </div>
        <button type="button" className="alerts-link" onClick={onManage}>
          {t('Open repositories')} ›
        </button>
      </div>
      <div className="project-repos-list">
        {repositories.map(repo => {
          const name = repo.path.split(/[\\/]/).filter(Boolean).at(-1) ?? repo.path
          const hasRemote = Boolean(repo.remoteUrl || (repo.remotes && repo.remotes.length > 0))
          return (
            <div className="project-repo-row" key={repo.id}>
              <div className="project-repo-info">
                <div className="project-repo-title">
                  <strong>{name}</strong>
                  <code>{repo.currentBranch ?? t('Detached')}</code>
                  <span className={`project-repo-state ${repo.status.toLowerCase()}`}>
                    {repo.status === 'Dirty'
                      ? t('Changes')
                      : repo.status === 'Missing'
                        ? t('Moved / missing')
                        : t(repo.status)}
                  </span>
                  {!hasRemote && <span className="project-repo-state dirty">{t('No remote backup')}</span>}
                  {repo.technologies?.slice(0, 3).map(tech => (
                    <span className="project-repo-tech" key={tech}>
                      {tech}
                    </span>
                  ))}
                </div>
                <small title={repo.path}>
                  {repo.lastCommitSha ? `${repo.lastCommitSha.slice(0, 8)} · ` : ''}
                  {repo.lastCommitMessage || repo.path}
                </small>
              </div>
              <div className="project-repo-actions">
                <button
                  type="button"
                  className="alerts-button secondary"
                  disabled={!repo.isAccessible}
                  title={t('Open in VS Code')}
                  onClick={() => onOpen(repo.id, 'vscode')}
                >
                  VS Code
                </button>
                <button
                  type="button"
                  className="alerts-button secondary"
                  disabled={!repo.isAccessible}
                  title={t('Open in Terminal')}
                  onClick={() => onOpen(repo.id, 'terminal')}
                >
                  Terminal
                </button>
                <button
                  type="button"
                  className="alerts-button secondary"
                  disabled={!repo.isAccessible}
                  title={t('Open repository folder')}
                  onClick={() => onOpen(repo.id, 'explorer')}
                >
                  {t('Open folder')}
                </button>
              </div>
            </div>
          )
        })}
      </div>
    </section>
  )
}

function ProjectSetupChecklist({
  dashboard,
  onNavigate,
}: {
  dashboard: ProjectDashboard
  onNavigate?: (section: PaletteSection) => void
}) {
  const { t } = useLanguage()
  const hasSection = (match: (code: string) => boolean) =>
    dashboard.sections.some(section => match(section.code.toLowerCase()) && section.hasData && section.itemCount > 0)

  const steps: { id: string; label: string; done: boolean; target: PaletteSection }[] = [
    {
      id: 'repo',
      label: t('Assign a local repository'),
      done: hasSection(c => c.includes('repo') || c.includes('inventory')),
      target: 'inventory',
    },
    {
      id: 'integrations',
      label: t('Connect GitHub or Jira'),
      done: hasSection(c => c.includes('github') || c.includes('jira') || c.includes('pull')),
      target: 'github',
    },
    {
      id: 'deployments',
      label: t('Configure releases or environments'),
      done: hasSection(c => c.includes('deploy') || c.includes('release')),
      target: 'deployments',
    },
    {
      id: 'codex',
      label: t('Start a Codex session'),
      done: hasSection(c => c.includes('codex') || c.includes('session') || c.includes('work')),
      target: 'sessions',
    },
  ]

  const doneCount = steps.filter(step => step.done).length
  if (doneCount === steps.length) return null

  return (
    <section className="alerts-panel setup-checklist">
      <div className="alerts-panel-head">
        <div>
          <p className="eyebrow">{t('GET STARTED')}</p>
          <h2>{t('Project setup checklist')}</h2>
        </div>
        <span>
          {doneCount}/{steps.length} {t('completed')}
        </span>
      </div>
      <div className="setup-checklist-bar" aria-hidden="true">
        <span style={{ width: `${(doneCount / steps.length) * 100}%` }} />
      </div>
      <div className="setup-checklist-grid">
        {steps.map(step => (
          <button
            type="button"
            key={step.id}
            className={`setup-step ${step.done ? 'done' : ''}`}
            onClick={() => onNavigate?.(step.target)}
          >
            <span className="setup-step-mark">{step.done ? '✓' : '→'}</span>
            <span>{step.label}</span>
          </button>
        ))}
      </div>
    </section>
  )
}

function sectionTarget(code: string): PaletteSection | null {
  const value = code.toLowerCase()
  if (value.includes('repo') || value.includes('inventory')) return 'inventory'
  if (value.includes('codex') || value.includes('session') || value.includes('work')) return 'sessions'
  if (value.includes('jira')) return 'jira'
  if (value.includes('github') || value.includes('pull')) return 'github'
  if (value.includes('sql') || value.includes('script')) return 'sql-scripts'
  if (value.includes('deploy') || value.includes('release')) return 'deployments'
  return null
}

function Empty({ children }: { children: ReactNode }) {
  return <div className="alerts-empty">{children}</div>
}

function RuleEditor({ rule, onSave }: { rule: Rule; onSave: (rule: Rule) => void }) {
  const { t } = useLanguage()
  const [draft, setDraft] = useState(rule)

  return (
    <div className="rule-row">
      <div className="rule-copy">
        <strong>{t(rule.name)}</strong>
        <small>{t(rule.description)}</small>
        <code>
          {rule.code} {t('· revision')} {rule.revision}
        </code>
      </div>
      <label className="rule-toggle">
        <input
          type="checkbox"
          checked={draft.isEnabled}
          onChange={e => setDraft({ ...draft, isEnabled: e.target.checked })}
        />{' '}
        {t('Enabled')}
      </label>
      <label>
        {t('Severity')}
        <select value={draft.severity} onChange={e => setDraft({ ...draft, severity: e.target.value })}>
          {['Low', 'Medium', 'High', 'Critical'].map(x => (
            <option key={x}>{x}</option>
          ))}
        </select>
      </label>
      <label>
        {t('Threshold (min)')}
        <input
          type="number"
          min="0"
          value={draft.thresholdMinutes}
          onChange={e => {
            const value = boundedInteger(e.target.value, 0, 525600)
            if (value !== null) setDraft({ ...draft, thresholdMinutes: value })
          }}
        />
      </label>
      <button type="button" className="alerts-button secondary" onClick={() => onSave(draft)}>
        {t('Save')}
      </button>
    </div>
  )
}

function boundedInteger(value: string, min: number, max: number) {
  if (!/^\d+$/.test(value)) return null
  const parsed = Number(value)
  return Number.isSafeInteger(parsed) && parsed >= min && parsed <= max ? parsed : null
}

function friendly(value: string) {
  return value.replace(/([a-z])([A-Z])/g, '$1 $2').replaceAll('_', ' ')
}
