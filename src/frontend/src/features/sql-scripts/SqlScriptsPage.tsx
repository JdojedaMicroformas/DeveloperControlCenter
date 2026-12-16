import { useLanguage } from '../../shared/language'
import { useProjectContext } from '../../shared/projectContext'
import { useCallback, useEffect, useMemo, useState, type FormEvent } from 'react'
import { Modal } from '../../shared/ui/Modal'
import { CloseIcon } from '../../shared/ui/Icons'
import {
  sqlScriptsApi,
  type ReleaseSqlScript,
  type SqlExecution,
  type SqlExecutionState,
  type SqlScript,
  type SqlScriptRevision,
  type SqlEnvironmentRow,
} from './api'
import type { Component, Environment, Project, Release, Repository } from '../deployments/api'
import './sql-scripts.css'

type SqlTab = 'catalog' | 'release'

export function SqlScriptsPage() {
  const { t, locale } = useLanguage()
  const { activeProjectId, setActiveProjectId } = useProjectContext()

  const [activeTab, setActiveTab] = useState<SqlTab>('catalog')
  const [showRegisterModal, setShowRegisterModal] = useState(false)
  const [projects, setProjects] = useState<Project[]>([])
  const [localProjectId, setLocalProjectId] = useState('')
  const projectId = activeProjectId || localProjectId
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

  useEffect(() => {
    if (!notice) return
    const timer = window.setTimeout(() => setNotice(''), 4500)
    return () => window.clearTimeout(timer)
  }, [notice])

  async function refresh() {
    if (!projectId) return
    const data = await fetchCatalog(projectId, search)
    applyCatalog(data)
  }

  const applyCatalog = useCallback(
    (data: Awaited<ReturnType<typeof fetchCatalog>>) => {
      setScripts(data.scripts)
      setComponents(data.components)
      setRepositories(data.repositories.filter(repository => repository.projectId === projectId))
      setEnvironments(data.environments)
      setReleases(data.releases)
      setReleaseId(current => (data.releases.some(item => item.id === current) ? current : ''))
    },
    [projectId],
  )

  useEffect(() => {
    let active = true
    void sqlScriptsApi
      .projects()
      .then(items => {
        if (!active) return
        setProjects(items)
        if (items[0]) setLocalProjectId(items[0].id)
      })
      .catch(reason => {
        if (active) setError(message(reason))
      })
    return () => {
      active = false
    }
  }, [])

  useEffect(() => {
    if (!projectId) return
    let active = true
    void fetchCatalog(projectId, search)
      .then(data => {
        if (active) applyCatalog(data)
      })
      .catch(reason => {
        if (active) setError(message(reason))
      })
    return () => {
      active = false
    }
  }, [projectId, search, applyCatalog])

  useEffect(() => {
    if (!selectedScriptId) return
    let active = true
    void sqlScriptsApi
      .revisions(selectedScriptId)
      .then(items => {
        if (active) setRevisions(items)
      })
      .catch(reason => {
        if (active) setError(message(reason))
      })
    return () => {
      active = false
    }
  }, [selectedScriptId])

  const applyReleaseData = useCallback((data: Awaited<ReturnType<typeof fetchReleaseData>>) => {
    setReleaseScripts(data.releaseScripts)
    setDependentId(current => (data.releaseScripts.some(item => item.id === current) ? current : ''))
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
    void fetchReleaseData(releaseId, environmentId, projectId)
      .then(data => {
        if (active) applyReleaseData(data)
      })
      .catch(reason => {
        if (active) setError(message(reason))
      })
    return () => {
      active = false
    }
  }, [releaseId, environmentId, projectId, applyReleaseData])

  async function run(work: () => Promise<unknown>, success: string) {
    setBusy(true)
    setError('')
    setNotice('')
    try {
      await work()
      setNotice(success)
      await Promise.all([refresh(), refreshRelease()])
    } catch (reason) {
      setError(message(reason))
    } finally {
      setBusy(false)
    }
  }

  async function register(event: FormEvent) {
    event.preventDefault()
    await run(async () => {
      const script = await sqlScriptsApi.register({
        projectId,
        projectComponentId: componentId || null,
        repositoryId,
        relativePath,
        scriptKey,
        name: scriptName,
      })
      setSelectedScriptId(script.id)
      setRevisionId('')
      setScriptKey('')
      setScriptName('')
      setRelativePath('')
      setShowRegisterModal(false)
      setActiveTab('catalog')
    }, t('SQL script registered by hash; content was not stored.'))
  }

  async function include(event: FormEvent) {
    event.preventDefault()
    if (!selectedScript || !revisionId) return
    await run(async () => {
      await sqlScriptsApi.include(releaseId, {
        sqlScriptId: selectedScript.id,
        revisionId,
        projectComponentId: includeComponentId || null,
        order: Number(order),
      })
    }, t('Exact script revision added to the release.'))
  }

  async function addDependency(event: FormEvent) {
    event.preventDefault()
    await run(
      () => sqlScriptsApi.addDependency(releaseId, dependentId, prerequisiteId),
      t('Dependency added; release order is checked against the DAG.'),
    )
  }

  async function createExecution() {
    if (!dependentId || !environmentId) return
    await run(async () => {
      const created = await sqlScriptsApi.createExecution(dependentId, environmentId)
      setExecutionId(created.id)
    }, t('Execution declaration recorded as Planned; no SQL was run.'))
  }

  async function declareState(state: SqlExecutionState) {
    if (!selectedExecution) return
    await run(
      () => sqlScriptsApi.addEvent(selectedExecution.id, state, justification),
      t('{0} recorded as a local declaration.', state),
    )
  }

  async function addEvidence(event: FormEvent) {
    event.preventDefault()
    if (!selectedExecution) return
    await run(async () => {
      await sqlScriptsApi.addEvidence(selectedExecution.id, evidenceLabel, evidenceText)
      setEvidenceText('')
    }, t('Evidence declaration added to append-only history.'))
  }

  const attemptsForSelection = history.filter(
    item => item.releaseSqlScriptId === dependentId && item.environmentId === environmentId,
  )

  return (
    <div className="sql-page">
      <header className="sql-heading">
        <div>
          <p className="eyebrow">{t('LOCAL SQL CHANGE CATALOG')}</p>
          <h1>{t('SQL scripts')}</h1>
          <p>
            {t(
              'Track exact file revisions and operator declarations. The application never executes SQL or connects to SQL Server.',
            )}
          </p>
        </div>
        <div className="sql-heading-actions">
          <span className="local-badge">{t('NO SQL CONNECTION')}</span>
          {projectId && (
            <button type="button" className="primary-button" onClick={() => setShowRegisterModal(true)}>
              ＋ {t('Register a script')}
            </button>
          )}
        </div>
      </header>

      <section className="panel sql-project">
        <label>
          {t('Project')}
          <select
            value={projectId}
            onChange={event => {
              setLocalProjectId(event.target.value)
              setActiveProjectId(event.target.value)
              setSelectedScriptId('')
              setReleaseId('')
              setEnvironmentId('')
            }}
          >
            <option value="">{t('Select a project')}</option>
            {projects.map(item => (
              <option key={item.id} value={item.id}>
                {item.name}
              </option>
            ))}
          </select>
        </label>
      </section>

      {!projectId ? (
        <section className="panel sql-empty">
          {t('Add a project and inventory its repositories to register SQL script paths.')}
        </section>
      ) : (
        <>
          <div className="ui-tabs" role="tablist">
            <button
              type="button"
              role="tab"
              aria-selected={activeTab === 'catalog'}
              className={activeTab === 'catalog' ? 'selected' : ''}
              onClick={() => setActiveTab('catalog')}
            >
              {t('Script catalog')} <b>{scripts.length}</b>
            </button>
            <button
              type="button"
              role="tab"
              aria-selected={activeTab === 'release'}
              className={activeTab === 'release' ? 'selected' : ''}
              onClick={() => setActiveTab('release')}
            >
              {t('Release & execution')}
            </button>
          </div>

          {activeTab === 'catalog' && (
            <div className="sql-columns">
              <section className="panel sql-panel">
                <div className="panel-heading">
                  <div>
                    <p className="eyebrow">{t('CATALOG')}</p>
                    <h2>{t('Registered scripts')}</h2>
                  </div>
                </div>
                <div className="sql-list-heading">
                  <input
                    aria-label={t('Search scripts')}
                    value={search}
                    onChange={event => setSearch(event.target.value)}
                    placeholder={t('Search by name, key, or path')}
                  />
                </div>
                <div className="sql-script-list">
                  {scripts.map(script => (
                    <button
                      type="button"
                      key={script.id}
                      className={`sql-script-choice ${script.id === selectedScriptId ? 'selected' : ''}`}
                      onClick={() => {
                        setSelectedScriptId(script.id)
                        setRevisionId('')
                      }}
                    >
                      <b>{script.name}</b>
                      <span>{script.scriptKey}</span>
                      <small>
                        {script.relativePath} · {script.sourceState}
                      </small>
                    </button>
                  ))}
                  {scripts.length === 0 && <p className="sql-note">{t('No scripts registered for this project.')}</p>}
                </div>
              </section>

              <section className="panel sql-panel">
                <div className="panel-heading">
                  <div>
                    <p className="eyebrow">{t('CONTENT IDENTITY')}</p>
                    <h2>{selectedScript?.name ?? t('Select a script')}</h2>
                  </div>
                  {selectedScript && (
                    <button
                      type="button"
                      disabled={busy}
                      onClick={() =>
                        void run(async () => {
                          const result = await sqlScriptsApi.scan(selectedScript.id)
                          if (result.revisionAdded) {
                            setNotice(t('Content change detected; a new immutable revision was recorded.'))
                          }
                        }, t('Scan complete; content was not executed.'))
                      }
                    >
                      {t('Scan source')}
                    </button>
                  )}
                </div>
                {selectedScript ? (
                  <>
                    <div className="sql-source-summary">
                      <span>
                        {selectedScript.repositoryPath}\{selectedScript.relativePath}
                      </span>
                      <b className={`sql-source-state ${selectedScript.sourceState.toLowerCase()}`}>
                        {selectedScript.sourceState}
                      </b>
                      <code>{selectedScript.currentSha256 ?? t('No revision')}</code>
                      {selectedScript.lastScanMessage && <small>{selectedScript.lastScanMessage}</small>}
                    </div>
                    <h3>{t('Immutable revisions')}</h3>
                    <div className="sql-revisions">
                      {revisions.map(item => (
                        <article key={item.id}>
                          <div>
                            <b>{item.sha256}</b>
                            <small>
                              {item.byteLength} {t('bytes')} · {item.encodingName} ·{' '}
                              {new Date(item.recordedAtUtc).toLocaleString(locale)}
                            </small>
                            <small>
                              {t('Source snapshot:')} {item.sourcePathSnapshot}
                            </small>
                          </div>
                        </article>
                      ))}
                      {revisions.length === 0 && <p className="sql-note">{t('No revision fingerprints yet.')}</p>}
                    </div>
                  </>
                ) : (
                  <p className="sql-note">
                    {t('Choose an item to inspect its source state and revision fingerprints.')}
                  </p>
                )}
              </section>
            </div>
          )}

          {activeTab === 'release' && (
            <>
              <section className="panel sql-panel sql-release">
                <div className="panel-heading">
                  <div>
                    <p className="eyebrow">{t('RELEASE PLAN')}</p>
                    <h2>{t('Revisions, order and dependencies')}</h2>
                  </div>
                </div>
                <div className="sql-form-grid">
                  <label>
                    {t('Release')}
                    <select value={releaseId} onChange={event => setReleaseId(event.target.value)}>
                      <option value="">{t('Select a release')}</option>
                      {releases.map(item => (
                        <option key={item.id} value={item.id}>
                          {item.name} · {t(item.status)}
                        </option>
                      ))}
                    </select>
                  </label>
                  <label>
                    {t('Environment')}
                    <select value={environmentId} onChange={event => setEnvironmentId(event.target.value)}>
                      <option value="">{t('Select an environment')}</option>
                      {environments.map(item => (
                        <option key={item.id} value={item.id}>
                          {item.name}
                        </option>
                      ))}
                    </select>
                  </label>
                </div>

                {selectedRelease && selectedRelease.status !== 'Closed' && (
                  <form className="sql-form-grid sql-include-form" onSubmit={event => void include(event)}>
                    <label>
                      {t('Catalog script')}
                      <select
                        required
                        value={selectedScriptId}
                        onChange={event => {
                          setSelectedScriptId(event.target.value)
                          setRevisionId('')
                        }}
                      >
                        <option value="">{t('Select script')}</option>
                        {scripts.map(item => (
                          <option key={item.id} value={item.id}>
                            {item.name}
                          </option>
                        ))}
                      </select>
                    </label>
                    <label>
                      {t('Exact revision')}
                      <select required value={revisionId} onChange={event => setRevisionId(event.target.value)}>
                        <option value="">{t('Select revision')}</option>
                        {revisions.map(item => (
                          <option key={item.id} value={item.id}>
                            {item.sha256.slice(0, 12)} · {new Date(item.recordedAtUtc).toLocaleDateString(locale)}
                          </option>
                        ))}
                      </select>
                    </label>
                    <label>
                      {t('Component')}
                      <select value={includeComponentId} onChange={event => setIncludeComponentId(event.target.value)}>
                        <option value="">{t('No component')}</option>
                        {components.map(item => (
                          <option key={item.id} value={item.id}>
                            {item.name}
                          </option>
                        ))}
                      </select>
                    </label>
                    <label>
                      {t('Order')}
                      <input type="number" min="1" required value={order} onChange={event => setOrder(event.target.value)} />
                    </label>
                    <button type="submit" disabled={busy || !revisionId || !releaseId}>
                      {t('Include immutable revision')}
                    </button>
                  </form>
                )}

                {releaseId && (
                  <>
                    <div className="sql-release-list">
                      {releaseScripts.map(item => (
                        <article key={item.id}>
                          <div>
                            <b>
                              {item.order}. {item.scriptName}
                            </b>
                            <small>
                              {item.relativePath} {t('· revision')} {item.sha256}
                            </small>
                            <small>
                              {t('Prerequisites:')} {item.prerequisiteIds.length || t('None')}
                            </small>
                          </div>
                        </article>
                      ))}
                      {releaseScripts.length === 0 && <p className="sql-note">{t('No SQL scripts in this release.')}</p>}
                    </div>

                    {selectedRelease?.status !== 'Closed' && releaseScripts.length > 1 && (
                      <form className="sql-form-grid sql-dependency-form" onSubmit={event => void addDependency(event)}>
                        <label>
                          {t('Dependent script')}
                          <select required value={dependentId} onChange={event => setDependentId(event.target.value)}>
                            <option value="">{t('Select dependent')}</option>
                            {releaseScripts.map(item => (
                              <option key={item.id} value={item.id}>
                                {item.order}. {item.scriptName}
                              </option>
                            ))}
                          </select>
                        </label>
                        <label>
                          {t('Prerequisite revision')}
                          <select
                            required
                            value={prerequisiteId}
                            onChange={event => setPrerequisiteId(event.target.value)}
                          >
                            <option value="">{t('Select prerequisite')}</option>
                            {releaseScripts
                              .filter(item => item.id !== dependentId)
                              .map(item => (
                                <option key={item.id} value={item.id}>
                                  {item.order}. {item.scriptName} · {item.sha256.slice(0, 12)}
                                </option>
                              ))}
                          </select>
                        </label>
                        <button type="submit" disabled={busy || !dependentId || !prerequisiteId}>
                          {t('Add dependency')}
                        </button>
                      </form>
                    )}
                  </>
                )}
              </section>

              {releaseId && environmentId && (
                <section className="panel sql-panel sql-status">
                  <div className="panel-heading">
                    <div>
                      <p className="eyebrow">{t('DECLARED ENVIRONMENT STATE')}</p>
                      <h2>{t('Execution tracking')}</h2>
                    </div>
                  </div>
                  <p className="sql-note">
                    {t(
                      'These are local operator declarations, not remote execution checks. The app does not connect to SQL Server.',
                    )}
                  </p>
                  <div className="sql-table-wrap">
                    <table>
                      <thead>
                        <tr>
                          <th>{t('Order / script')}</th>
                          <th>{t('Exact revision')}</th>
                          <th>{t('Latest declaration')}</th>
                          <th>{t('Dependency')}</th>
                          <th>{t('Pending / uncertainty')}</th>
                        </tr>
                      </thead>
                      <tbody>
                        {statusRows.map(row => (
                          <tr key={row.releaseSqlScriptId}>
                            <td>
                              {row.order}. {row.scriptName}
                            </td>
                            <td>
                              <code>{row.sha256}</code>
                            </td>
                            <td>
                              {row.latestState ? t(row.latestState) : t('No declaration')}
                              <small>
                                {row.lastDeclaredAtUtc
                                  ? t('Declared {0}', new Date(row.lastDeclaredAtUtc).toLocaleString(locale))
                                  : ''}
                              </small>
                            </td>
                            <td>{row.dependenciesSatisfied ? t('Ready') : row.blockingReason}</td>
                            <td>
                              {row.isPending ? t('Pending') : t('No pending declaration')}
                              {row.isUncertain && <small className="sql-uncertain">{t('Uncertain')}</small>}
                            </td>
                          </tr>
                        ))}
                      </tbody>
                    </table>
                  </div>

                  <div className="sql-form-grid sql-execution-tools">
                    <label>
                      {t('Release script')}
                      <select
                        value={dependentId}
                        onChange={event => {
                          setDependentId(event.target.value)
                          setExecutionId('')
                        }}
                      >
                        <option value="">{t('Select release script')}</option>
                        {releaseScripts.map(item => (
                          <option key={item.id} value={item.id}>
                            {item.order}. {item.scriptName} · {item.sha256.slice(0, 12)}
                          </option>
                        ))}
                      </select>
                    </label>
                    <button
                      type="button"
                      disabled={busy || !dependentId || selectedRelease?.status === 'Closed'}
                      onClick={() => void createExecution()}
                    >
                      {t('Record Planned declaration')}
                    </button>
                    <label>
                      {t('Execution history')}
                      <select value={executionId} onChange={event => setExecutionId(event.target.value)}>
                        <option value="">{t('Select recorded attempt')}</option>
                        {attemptsForSelection.map(item => (
                          <option key={item.id} value={item.id}>
                            {t(item.state)} · {new Date(item.capturedAtUtc).toLocaleString(locale)}
                          </option>
                        ))}
                      </select>
                    </label>
                    {selectedExecution && (
                      <div className="sql-state-actions">
                        <span>
                          {t('Current declaration:')}{' '}
                          <b>{selectedAttemptState ? t(selectedAttemptState) : '—'}</b>
                        </span>
                        {nextStates(selectedAttemptState).map(state => (
                          <button
                            type="button"
                            key={state}
                            disabled={busy || (['Skipped', 'NotApplicable'].includes(state) && !justification.trim())}
                            onClick={() => void declareState(state)}
                          >
                            {t(state)}
                          </button>
                        ))}
                      </div>
                    )}
                  </div>

                  {selectedExecution && (
                    <>
                      {nextStates(selectedAttemptState).some(state => state === 'Skipped' || state === 'NotApplicable') && (
                        <label className="sql-justification">
                          {t('Reason for Skipped / NotApplicable')}
                          <textarea
                            maxLength={2000}
                            value={justification}
                            onChange={event => setJustification(event.target.value)}
                          />
                        </label>
                      )}
                      <form className="sql-form-grid sql-evidence-form" onSubmit={event => void addEvidence(event)}>
                        <label>
                          {t('Evidence label')}
                          <input
                            required
                            maxLength={200}
                            value={evidenceLabel}
                            onChange={event => setEvidenceLabel(event.target.value)}
                          />
                        </label>
                        <label>
                          {t('Evidence note')}
                          <textarea
                            required
                            maxLength={2048}
                            value={evidenceText}
                            onChange={event => setEvidenceText(event.target.value)}
                          />
                        </label>
                        <button type="submit" disabled={busy}>
                          {t('Add text evidence')}
                        </button>
                      </form>
                      <div className="sql-evidence-list">
                        {selectedExecution.evidence.map(item => (
                          <article key={item.id}>
                            <b>{item.label}</b>
                            <span>{item.value}</span>
                            <small>
                              {t('Declared')} {new Date(item.declaredAtUtc).toLocaleString(locale)} {t('· captured')}{' '}
                              {new Date(item.capturedAtUtc).toLocaleString(locale)}
                            </small>
                          </article>
                        ))}
                      </div>
                    </>
                  )}

                  <div className="sql-history">
                    <h3>{t('Append-only history')}</h3>
                    {attemptsForSelection.map(item => (
                      <article key={item.id}>
                        <div>
                          <b>
                            {item.scriptName} · {t(item.state)}
                          </b>
                          <small>
                            {item.sha256} · {item.environmentName}
                          </small>
                        </div>
                        <div>
                          {item.events.map(event => (
                            <small key={event.id}>
                              {t(event.state)} {t('— declared')} {new Date(event.declaredAtUtc).toLocaleString(locale)}{' '}
                              {t('· captured')} {new Date(event.capturedAtUtc).toLocaleString(locale)}
                              {event.justification ? ` · ${event.justification}` : ''}
                            </small>
                          ))}
                        </div>
                      </article>
                    ))}
                  </div>
                </section>
              )}
            </>
          )}
        </>
      )}

      <Modal
        open={showRegisterModal}
        eyebrow={t('CATALOG')}
        title={t('Register a script')}
        description={t('Only inventoried repositories are accepted. Registration stores SHA-256 and metadata, never the SQL body.')}
        closeLabel={t('Close dialog')}
        onClose={() => setShowRegisterModal(false)}
      >
        <form className="ui-modal-form" onSubmit={event => void register(event)}>
          <label>
            {t('Repository')}
            <select required value={repositoryId} onChange={event => setRepositoryId(event.target.value)}>
              <option value="">{t('Select a repository')}</option>
              {repositories.map(item => (
                <option key={item.id} value={item.id}>
                  {item.path}
                </option>
              ))}
            </select>
          </label>
          <label>
            {t('Relative .sql path')}
            <input
              required
              maxLength={1024}
              value={relativePath}
              onChange={event => setRelativePath(event.target.value)}
              placeholder="database/changes/001-create-table.sql"
            />
          </label>
          <label>
            {t('Script key')}
            <input
              required
              maxLength={200}
              value={scriptKey}
              onChange={event => setScriptKey(event.target.value)}
              placeholder="database.001.create-table"
            />
          </label>
          <label>
            {t('Display name')}
            <input
              required
              maxLength={200}
              value={scriptName}
              onChange={event => setScriptName(event.target.value)}
              placeholder={t('Create Example table')}
            />
          </label>
          <label>
            {t('Component (optional)')}
            <select value={componentId} onChange={event => setComponentId(event.target.value)}>
              <option value="">{t('No component')}</option>
              {components
                .filter(item => item.repositoryIds.includes(repositoryId))
                .map(item => (
                  <option key={item.id} value={item.id}>
                    {item.name} · {t(item.kind)}
                  </option>
                ))}
            </select>
          </label>
          <div className="ui-modal-actions">
            <button type="button" className="secondary-button" onClick={() => setShowRegisterModal(false)}>
              {t('Cancel')}
            </button>
            <button type="submit" className="primary-button" disabled={busy || !repositoryId}>
              {t('Register file fingerprint')}
            </button>
          </div>
        </form>
      </Modal>

      {error && (
        <div role="alert" className="sql-toast error">
          <span>{error}</span>
          <button
            type="button"
            className="sql-toast-close"
            aria-label={t('Dismiss notification')}
            onClick={() => setError('')}
          >
            <CloseIcon size={14} />
          </button>
        </div>
      )}
      {notice && (
        <div role="status" className="sql-toast">
          <span>{notice}</span>
          <button
            type="button"
            className="sql-toast-close"
            aria-label={t('Dismiss notification')}
            onClick={() => setNotice('')}
          >
            <CloseIcon size={14} />
          </button>
        </div>
      )}
    </div>
  )
}

function nextStates(state?: SqlExecutionState | null): SqlExecutionState[] {
  if (state === 'Planned') return ['Started', 'Skipped', 'NotApplicable']
  if (state === 'Started') return ['Succeeded', 'Failed', 'Cancelled', 'Skipped']
  return []
}

async function fetchCatalog(projectId: string, search: string) {
  const [scripts, components, repositories, environments, releases] = await Promise.all([
    sqlScriptsApi.search(projectId, search),
    sqlScriptsApi.components(projectId),
    sqlScriptsApi.repositories(),
    sqlScriptsApi.environments(projectId),
    sqlScriptsApi.releases(projectId),
  ])
  return { scripts, components, repositories, environments, releases }
}

async function fetchReleaseData(releaseId: string, environmentId: string, projectId: string) {
  const releaseScripts = await sqlScriptsApi.releaseScripts(releaseId)
  if (!environmentId) return { releaseScripts, statusRows: undefined, history: undefined }
  const [statusRows, history] = await Promise.all([
    sqlScriptsApi.status(releaseId, environmentId),
    sqlScriptsApi.history(projectId, environmentId),
  ])
  return {
    releaseScripts,
    statusRows,
    history: history.filter(item => releaseScripts.some(script => script.id === item.releaseSqlScriptId)),
  }
}

function message(error: unknown) {
  return error instanceof Error ? error.message : 'SQL script request failed.'
}
