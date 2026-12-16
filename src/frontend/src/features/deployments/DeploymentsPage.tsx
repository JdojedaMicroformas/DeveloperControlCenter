import { useLanguage } from '../../shared/language'
import { useProjectContext } from '../../shared/projectContext'
import { useCallback, useEffect, useMemo, useState, type FormEvent } from 'react'
import { CloseIcon } from '../../shared/ui/Icons'
import { Modal } from '../../shared/ui/Modal'
import {
  deploymentsApi,
  type Attempt,
  type Component,
  type Environment,
  type LinkOptions,
  type MatrixRow,
  type Project,
  type Release,
  type Repository,
} from './api'
import './deployments.css'

type DeployTab = 'releases' | 'compare' | 'config'
type ReleaseSection = 'components' | 'attempts' | 'matrix'

const componentKinds = ['Backend', 'Frontend', 'Worker', 'Api', 'Sql', 'Other']
const confidenceLabel: Record<string, string> = {
  None: 'No data',
  Declared: 'Declared',
  EvidenceReported: 'Automation evidence reported',
  ManuallyVerified: 'Manually verified',
  AuthenticatedAutomationVerified: 'Authenticated automation',
  Uncertain: 'Uncertain',
}

export function DeploymentsPage() {
  const { t, locale } = useLanguage()
  const { activeProjectId, setActiveProjectId } = useProjectContext()

  const [activeTab, setActiveTab] = useState<DeployTab>('releases')
  const [releaseSection, setReleaseSection] = useState<ReleaseSection>('components')
  const [projects, setProjects] = useState<Project[]>([])
  const [localProjectId, setLocalProjectId] = useState('')
  const projectId = activeProjectId || localProjectId
  const [environments, setEnvironments] = useState<Environment[]>([])
  const [components, setComponents] = useState<Component[]>([])
  const [repositories, setRepositories] = useState<Repository[]>([])
  const [linkOptions, setLinkOptions] = useState<LinkOptions>({ jiraIssues: [], gitHubItems: [] })
  const [releases, setReleases] = useState<Release[]>([])
  const [releaseId, setReleaseId] = useState('')
  const [matrix, setMatrix] = useState<MatrixRow[]>([])
  const [history, setHistory] = useState<Attempt[]>([])
  const [selectedAttemptId, setSelectedAttemptId] = useState('')
  const [environmentName, setEnvironmentName] = useState('')
  const [environmentCode, setEnvironmentCode] = useState('')
  const [componentName, setComponentName] = useState('')
  const [componentKind, setComponentKind] = useState('Backend')
  const [repoChoice, setRepoChoice] = useState('')
  const [componentNames, setComponentNames] = useState<Record<string, string>>({})
  const [releaseName, setReleaseName] = useState('')
  const [componentChoice, setComponentChoice] = useState('')
  const [sourceCommitSha, setSourceCommitSha] = useState('')
  const [artifactVersion, setArtifactVersion] = useState('')
  const [artifactHash, setArtifactHash] = useState('')
  const [artifactIdentifier, setArtifactIdentifier] = useState('')
  const [attemptComponent, setAttemptComponent] = useState('')
  const [attemptEnvironment, setAttemptEnvironment] = useState('')
  const [responsible, setResponsible] = useState('')
  const [evidenceText, setEvidenceText] = useState('')
  const [evidenceId, setEvidenceId] = useState('')
  const [verifier, setVerifier] = useState('')
  const [observedVersion, setObservedVersion] = useState('')
  const [verificationKind, setVerificationKind] = useState('Manual')
  const [verificationOutcome, setVerificationOutcome] = useState('Approved')
  const [jiraChoices, setJiraChoices] = useState<Record<string, string>>({})
  const [gitHubChoices, setGitHubChoices] = useState<Record<string, string>>({})
  const [rollbackSourceId, setRollbackSourceId] = useState('')
  const [compareLeft, setCompareLeft] = useState('')
  const [compareRight, setCompareRight] = useState('')
  const [comparison, setComparison] = useState<Awaited<ReturnType<typeof deploymentsApi.compare>> | null>(null)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')
  const [showQuickDelivery, setShowQuickDelivery] = useState(false)
  const [qdComponentId, setQdComponentId] = useState('')
  const [qdEnvironmentId, setQdEnvironmentId] = useState('')
  const [qdVersion, setQdVersion] = useState('')
  const [qdResponsible, setQdResponsible] = useState('Local user')
  const [qdEvidence, setQdEvidence] = useState('')
  const [qdVerify, setQdVerify] = useState(true)

  const selectedRelease = useMemo(() => releases.find(x => x.id === releaseId), [releases, releaseId])
  const selectedAttempt = useMemo(() => history.find(x => x.id === selectedAttemptId), [history, selectedAttemptId])
  const currentAttemptComponent = selectedRelease?.components.some(x => x.id === attemptComponent)
    ? attemptComponent
    : selectedRelease?.components[0]?.id || ''
  const currentAttemptEnvironment = environments.some(x => x.id === attemptEnvironment && x.isActive)
    ? attemptEnvironment
    : environments.find(x => x.isActive)?.id || ''

  useEffect(() => {
    if (!notice) return
    const timer = window.setTimeout(() => setNotice(''), 4500)
    return () => window.clearTimeout(timer)
  }, [notice])

  const reload = useCallback(async () => {
    if (!projectId) return
    const [nextEnvironments, nextComponents, nextReleases, repos, nextLinkOptions] = await Promise.all([
      deploymentsApi.environments(projectId),
      deploymentsApi.components(projectId),
      deploymentsApi.releases(projectId),
      deploymentsApi.repositories(),
      deploymentsApi.linkOptions(projectId),
    ])
    setEnvironments(nextEnvironments)
    setComponents(nextComponents)
    setReleases(nextReleases)
    setRepositories(repos.filter(x => x.projectId === projectId))
    setLinkOptions(nextLinkOptions)
    if (releaseId && nextReleases.some(x => x.id === releaseId)) {
      const [nextMatrix, nextHistory] = await Promise.all([
        deploymentsApi.matrix(releaseId),
        deploymentsApi.history(releaseId),
      ])
      setMatrix(nextMatrix)
      setHistory(nextHistory)
    } else {
      setMatrix([])
      setHistory([])
      setReleaseId('')
    }
  }, [projectId, releaseId])

  useEffect(() => {
    let active = true
    void deploymentsApi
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
    let active = true
    if (!projectId) return
    void Promise.all([
      deploymentsApi.environments(projectId),
      deploymentsApi.components(projectId),
      deploymentsApi.releases(projectId),
      deploymentsApi.repositories(),
      deploymentsApi.linkOptions(projectId),
    ])
      .then(([nextEnvironments, nextComponents, nextReleases, repos, nextLinkOptions]) => {
        if (!active) return
        setEnvironments(nextEnvironments)
        setComponents(nextComponents)
        setReleases(nextReleases)
        setRepositories(repos.filter(x => x.projectId === projectId))
        setLinkOptions(nextLinkOptions)
      })
      .catch(reason => {
        if (active) setError(message(reason))
      })
    return () => {
      active = false
    }
  }, [projectId])

  useEffect(() => {
    let active = true
    if (!releaseId) return
    void Promise.all([deploymentsApi.matrix(releaseId), deploymentsApi.history(releaseId)])
      .then(([rows, rowsHistory]) => {
        if (!active) return
        setMatrix(rows)
        setHistory(rowsHistory)
      })
      .catch(reason => {
        if (active) setError(message(reason))
      })
    return () => {
      active = false
    }
  }, [releaseId])

  async function run(work: () => Promise<unknown>, success: string) {
    setBusy(true)
    setError('')
    setNotice('')
    try {
      await work()
      setNotice(success)
      await reload()
    } catch (reason) {
      setError(message(reason))
    } finally {
      setBusy(false)
    }
  }

  async function submit(event: FormEvent, work: () => Promise<unknown>, success: string) {
    event.preventDefault()
    await run(work, success)
  }

  function artifactFields() {
    return {
      sourceCommitSha: sourceCommitSha || null,
      artifactVersion: artifactVersion || null,
      artifactHashSha256: artifactHash || null,
      artifactIdentifier: artifactIdentifier || null,
    }
  }

  const activeEnvironments = useMemo(() => environments.filter(x => x.isActive), [environments])
  const activeComponents = useMemo(() => components.filter(x => x.isActive), [components])
  const canQuickDeploy = activeEnvironments.length > 0 && activeComponents.length > 0

  function openQuickDelivery() {
    if (!canQuickDeploy) return
    const preferredComp = selectedRelease?.components[0]?.projectComponentId || activeComponents[0]?.id || ''
    const firstEnv = activeEnvironments[0]?.id ?? ''
    const recordedVersion =
      selectedRelease?.components.find(c => c.projectComponentId === preferredComp)?.artifactVersion ?? ''
    setQdComponentId(preferredComp)
    setQdEnvironmentId(firstEnv)
    setQdVersion(recordedVersion)
    setQdResponsible(responsible || 'Local user')
    setQdEvidence('')
    setQdVerify(true)
    setShowQuickDelivery(true)
  }

  async function createStandardEnvironments() {
    if (!projectId) return
    const presets = [
      { name: 'Test', code: 'TEST' },
      { name: 'QA', code: 'QA' },
      { name: 'UAT', code: 'UAT' },
      { name: 'Production', code: 'PROD' },
    ]
    await run(async () => {
      for (const preset of presets) {
        if (!environments.some(e => e.code.toUpperCase() === preset.code)) {
          await deploymentsApi.saveEnvironment({ projectId, name: preset.name, code: preset.code })
        }
      }
    }, t('Standard environments created.'))
  }

  async function importRepositoriesAsComponents() {
    if (!projectId || repositories.length === 0) return
    await run(async () => {
      for (const repo of repositories) {
        const repoName = repo.path.split(/[\\/]/).filter(Boolean).at(-1) ?? repo.path
        if (components.some(c => c.name.toLowerCase() === repoName.toLowerCase())) continue
        const kind = /front|web|ui|portal|client|app/i.test(repoName) ? 'Frontend' : 'Backend'
        const created = await deploymentsApi.saveComponent({ projectId, name: repoName, kind })
        await deploymentsApi.linkRepository(created.id, repo.id)
      }
    }, t('Repositories imported as components.'))
  }

  async function submitQuickDelivery(event: FormEvent) {
    event.preventDefault()
    if (!projectId || !qdComponentId || !qdEnvironmentId) return
    const actor = qdResponsible.trim() || 'Local user'
    const version = qdVersion.trim()
    const evidenceNote = qdEvidence.trim()
    if (!version) return

    await run(async () => {
      const normalizedNames = new Set([version.toLowerCase(), `v${version}`.toLowerCase()])
      let targetRelease =
        (selectedRelease && selectedRelease.status === 'Active' && normalizedNames.has(selectedRelease.name.toLowerCase())
          ? selectedRelease
          : undefined) ??
        releases.find(r => r.status === 'Active' && normalizedNames.has(r.name.toLowerCase()))

      let targetReleaseId: string
      let releaseComponentId: string

      if (!targetRelease) {
        const createdRelease = await deploymentsApi.createRelease({
          projectId,
          name: version.startsWith('v') ? version : `v${version}`,
          idempotencyKey: crypto.randomUUID(),
        })
        targetReleaseId = createdRelease.id
        const addedComp = await deploymentsApi.addReleaseComponent(targetReleaseId, {
          projectComponentId: qdComponentId,
          sourceCommitSha: null,
          artifactVersion: version,
          artifactHashSha256: null,
          artifactIdentifier: null,
        })
        releaseComponentId = addedComp.id
        await deploymentsApi.setReleaseStatus(targetReleaseId, 'Active')
      } else {
        targetReleaseId = targetRelease.id
        const existingComp = targetRelease.components.find(c => c.projectComponentId === qdComponentId)
        if (existingComp) {
          releaseComponentId = existingComp.id
        } else {
          const addedComp = await deploymentsApi.addReleaseComponent(targetReleaseId, {
            projectComponentId: qdComponentId,
            sourceCommitSha: null,
            artifactVersion: version,
            artifactHashSha256: null,
            artifactIdentifier: null,
          })
          releaseComponentId = addedComp.id
        }
      }

      const attempt = await deploymentsApi.createAttempt({
        releaseComponentId,
        environmentId: qdEnvironmentId,
        kind: 'Standard',
        sourceCommitSha: null,
        artifactVersion: version,
        artifactHashSha256: null,
        artifactIdentifier: null,
        responsiblePerson: actor,
        notes: 'Quick delivery recorded locally.',
        idempotencyKey: crypto.randomUUID(),
      })

      await deploymentsApi.addEvent(attempt.id, {
        kind: 'StatusChanged',
        declaredStatus: 'Started',
        actor,
        message: null,
        idempotencyKey: crypto.randomUUID(),
      })

      await deploymentsApi.addEvent(attempt.id, {
        kind: 'StatusChanged',
        declaredStatus: 'Succeeded',
        actor,
        message: null,
        idempotencyKey: crypto.randomUUID(),
      })

      if (evidenceNote) {
        const evidence = await deploymentsApi.addEvidence(attempt.id, {
          kind: 'Text',
          label: 'Operator evidence',
          value: evidenceNote,
          addedBy: actor,
          idempotencyKey: crypto.randomUUID(),
        })

        if (qdVerify) {
          await deploymentsApi.addVerification(attempt.id, {
            kind: 'Manual',
            outcome: 'Approved',
            verifiedBy: actor,
            observedArtifactVersion: version,
            observedArtifactHashSha256: null,
            observedArtifactIdentifier: null,
            notes: null,
            evidenceIds: [evidence.id],
            idempotencyKey: crypto.randomUUID(),
          })
        }
      }

      setResponsible(actor)
      setReleaseId(targetReleaseId)
      setSelectedAttemptId(attempt.id)
      setShowQuickDelivery(false)
      setActiveTab('releases')
      setReleaseSection('matrix')
    }, t('Quick delivery recorded in immutable history.'))
  }

  return (
    <div className="deploy-page">
      <header className="deploy-heading">
        <div>
          <p className="eyebrow">{t('LOCAL RELEASE CONTROL')}</p>
          <h1>{t('Deployments')}</h1>
          <p>{t('Registra intentos, evidencia y observaciones sin ejecutar despliegues ni verificaciones.')}</p>
        </div>
        {projectId && canQuickDeploy && (
          <button type="button" className="primary-button" disabled={busy} onClick={openQuickDelivery}>
            ＋ {t('Register deployment')}
          </button>
        )}
      </header>

      <section className="panel deploy-project">
        <label>
          {t('Project')}
          <select
            value={projectId}
            onChange={event => {
              setLocalProjectId(event.target.value)
              setActiveProjectId(event.target.value)
              setReleaseId('')
              setComparison(null)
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
        <section className="panel deploy-empty">
          {t('Registra un proyecto en Projects & repositories para configurar sus ambientes.')}
        </section>
      ) : (
        <>
          {!canQuickDeploy && (
            <section className="panel deploy-onboarding">
              <div>
                <p className="eyebrow">{t('GET STARTED')}</p>
                <h2>{t('Quick project setup')}</h2>
                <p>{t('Set up environments and components in one click before registering deployments.')}</p>
              </div>
              <div className="deploy-onboarding-actions">
                {activeEnvironments.length === 0 && (
                  <button
                    type="button"
                    className="primary-button"
                    disabled={busy}
                    onClick={() => void createStandardEnvironments()}
                  >
                    ＋ {t('Create standard environments (TEST · QA · UAT · PROD)')}
                  </button>
                )}
                {activeComponents.length === 0 && repositories.length > 0 && (
                  <button
                    type="button"
                    className="primary-button"
                    disabled={busy}
                    onClick={() => void importRepositoriesAsComponents()}
                  >
                    ＋ {t('Import repositories as components ({0})', repositories.length)}
                  </button>
                )}
                <button type="button" className="secondary-button" onClick={() => setActiveTab('config')}>
                  {t('Open configuration')}
                </button>
              </div>
            </section>
          )}

          <div className="ui-tabs" role="tablist">
            <button
              type="button"
              role="tab"
              aria-selected={activeTab === 'releases'}
              className={activeTab === 'releases' ? 'selected' : ''}
              onClick={() => setActiveTab('releases')}
            >
              {t('Releases & Matrix')} <b>{releases.length}</b>
            </button>
            <button
              type="button"
              role="tab"
              aria-selected={activeTab === 'compare'}
              className={activeTab === 'compare' ? 'selected' : ''}
              onClick={() => setActiveTab('compare')}
            >
              {t('Compare')}
            </button>
            <button
              type="button"
              role="tab"
              aria-selected={activeTab === 'config'}
              className={activeTab === 'config' ? 'selected' : ''}
              onClick={() => setActiveTab('config')}
            >
              {t('Configuration')} <b>{environments.length + components.length}</b>
            </button>
          </div>

          {activeTab === 'config' && (
            <div className="deploy-admin-grid">
              <section className="panel deploy-card">
                <div className="panel-heading">
                  <div>
                    <p className="eyebrow">{t('TARGETS')}</p>
                    <h2>{t('Environments')}</h2>
                  </div>
                </div>
                <form
                  className="deploy-form inline"
                  onSubmit={event =>
                    void submit(
                      event,
                      async () => {
                        await deploymentsApi.saveEnvironment({ projectId, name: environmentName, code: environmentCode })
                        setEnvironmentName('')
                        setEnvironmentCode('')
                      },
                      t('Environment saved.'),
                    )
                  }
                >
                  <input
                    aria-label={t('Environment name')}
                    required
                    maxLength={120}
                    placeholder={t('Name, e.g. Test')}
                    value={environmentName}
                    onChange={e => setEnvironmentName(e.target.value)}
                  />
                  <input
                    aria-label={t('Environment code')}
                    required
                    maxLength={40}
                    placeholder={t('Code, e.g. TEST')}
                    value={environmentCode}
                    onChange={e => setEnvironmentCode(e.target.value)}
                  />
                  <button type="submit" disabled={busy}>
                    {t('Add')}
                  </button>
                </form>
                {environments.map(env => (
                  <div className="deploy-admin-row" key={env.id}>
                    <span>
                      <b>{env.code}</b> · {env.name}
                    </span>
                    <button
                      disabled={busy}
                      type="button"
                      onClick={() =>
                        void run(
                          () => deploymentsApi.setEnvironmentActive(env.id, !env.isActive),
                          env.isActive
                            ? t('Environment deactivated; its history remains.')
                            : t('Environment activated.'),
                        )
                      }
                    >
                      {env.isActive ? t('Deactivate') : t('Activate')}
                    </button>
                  </div>
                ))}
              </section>

              <section className="panel deploy-card">
                <div className="panel-heading">
                  <div>
                    <p className="eyebrow">{t('PROJECT SHAPE')}</p>
                    <h2>{t('Components')}</h2>
                  </div>
                </div>
                <form
                  className="deploy-form inline"
                  onSubmit={event =>
                    void submit(
                      event,
                      async () => {
                        await deploymentsApi.saveComponent({ projectId, name: componentName, kind: componentKind })
                        setComponentName('')
                      },
                      t('Component saved.'),
                    )
                  }
                >
                  <input
                    aria-label={t('Component name')}
                    required
                    maxLength={160}
                    placeholder={t('Component name')}
                    value={componentName}
                    onChange={e => setComponentName(e.target.value)}
                  />
                  <select
                    aria-label={t('Component type')}
                    value={componentKind}
                    onChange={e => setComponentKind(e.target.value)}
                  >
                    {componentKinds.map(kind => (
                      <option key={kind}>{kind}</option>
                    ))}
                  </select>
                  <button type="submit" disabled={busy}>
                    {t('Add')}
                  </button>
                </form>
                {components.map(component => (
                  <div className="deploy-admin-row stacked" key={component.id}>
                    <span>
                      <b>{component.name}</b>
                      <small>
                        {t(component.kind)} · {component.isActive ? t('Active') : t('Inactive')} ·{' '}
                        {component.repositoryIds.length} {t('repositories')}
                      </small>
                    </span>
                    <div className="deploy-component-actions">
                      <input
                        aria-label={t('New name for {0}', component.name)}
                        value={componentNames[component.id] ?? component.name}
                        onChange={e => setComponentNames(current => ({ ...current, [component.id]: e.target.value }))}
                      />
                      <button
                        disabled={busy || !componentNames[component.id] || componentNames[component.id] === component.name}
                        type="button"
                        onClick={() =>
                          void run(
                            () =>
                              deploymentsApi.updateComponent(component.id, {
                                projectId,
                                name: componentNames[component.id],
                                kind: component.kind,
                                description: component.description,
                              }),
                            t('Component renamed; release snapshots retain their recorded name.'),
                          )
                        }
                      >
                        {t('Rename')}
                      </button>
                      {component.isActive && repositories.length > 0 && (
                        <>
                          <select
                            aria-label={t('Repository for {0}', component.name)}
                            value={repoChoice}
                            onChange={e => setRepoChoice(e.target.value)}
                          >
                            <option value="">{t('Associate repository…')}</option>
                            {repositories.map(repo => (
                              <option key={repo.id} value={repo.id}>
                                {repo.path}
                              </option>
                            ))}
                          </select>
                          <button
                            disabled={busy || !repoChoice}
                            type="button"
                            onClick={() =>
                              void run(() => deploymentsApi.linkRepository(component.id, repoChoice), t('Repository associated.'))
                            }
                          >
                            {t('Link')}
                          </button>
                        </>
                      )}
                      <button
                        disabled={busy}
                        type="button"
                        onClick={() =>
                          void run(
                            () => deploymentsApi.setComponentActive(component.id, !component.isActive),
                            component.isActive
                              ? t('Component deactivated; snapshots and history remain.')
                              : t('Component activated.'),
                          )
                        }
                      >
                        {component.isActive ? t('Deactivate') : t('Activate')}
                      </button>
                    </div>
                  </div>
                ))}
              </section>
            </div>
          )}

          {activeTab === 'compare' && (
            <section className="panel deploy-card">
              <div className="panel-heading">
                <div>
                  <p className="eyebrow">{t('ENVIRONMENT COMPARISON')}</p>
                  <h2>{t('Compare environments')}</h2>
                </div>
              </div>
              <div className="deploy-form inline">
                <label>
                  {t('Left environment')}
                  <select
                    aria-label={t('Left environment')}
                    value={compareLeft}
                    onChange={e => setCompareLeft(e.target.value)}
                  >
                    <option value="">{t('Choose left environment…')}</option>
                    {environments.map(x => (
                      <option key={x.id} value={x.id}>
                        {x.name}
                      </option>
                    ))}
                  </select>
                </label>
                <label>
                  {t('Right environment')}
                  <select
                    aria-label={t('Right environment')}
                    value={compareRight}
                    onChange={e => setCompareRight(e.target.value)}
                  >
                    <option value="">{t('Choose right environment…')}</option>
                    {environments.map(x => (
                      <option key={x.id} value={x.id}>
                        {x.name}
                      </option>
                    ))}
                  </select>
                </label>
                <button
                  disabled={!compareLeft || !compareRight || compareLeft === compareRight}
                  type="button"
                  onClick={() =>
                    void deploymentsApi
                      .compare(compareLeft, compareRight)
                      .then(setComparison)
                      .catch(reason => setError(message(reason)))
                  }
                >
                  {t('Compare')}
                </button>
              </div>
              {comparison && (
                <div className="deploy-compare-result">
                  <b>
                    {comparison.leftEnvironment} ↔ {comparison.rightEnvironment}
                  </b>
                  {comparison.components.map(row => (
                    <div key={row.componentName}>
                      <span>{row.componentName}</span>
                      <span>
                        {row.leftVersion ?? row.leftHash ?? t('No data')}{' '}
                        <small>{confidenceLabel[row.leftConfidence]}</small>
                      </span>
                      <span>{row.comparison}</span>
                      <span>
                        {row.rightVersion ?? row.rightHash ?? t('No data')}{' '}
                        <small>{confidenceLabel[row.rightConfidence]}</small>
                      </span>
                    </div>
                  ))}
                </div>
              )}
            </section>
          )}

          {activeTab === 'releases' && (
            <div className="deploy-main-grid">
              <section className="panel deploy-card">
                <div className="panel-heading">
                  <div>
                    <p className="eyebrow">{t('RELEASES')}</p>
                    <h2>{t('Release catalog')}</h2>
                  </div>
                </div>
                <form
                  className="deploy-form inline"
                  onSubmit={event =>
                    void submit(
                      event,
                      async () => {
                        const item = await deploymentsApi.createRelease({
                          projectId,
                          name: releaseName,
                          idempotencyKey: crypto.randomUUID(),
                        })
                        setReleaseId(item.id)
                        setReleaseName('')
                        setReleaseSection('components')
                      },
                      t('Release created as Draft.'),
                    )
                  }
                >
                  <input
                    aria-label={t('Release name')}
                    required
                    maxLength={160}
                    placeholder={t('Release name')}
                    value={releaseName}
                    onChange={e => setReleaseName(e.target.value)}
                  />
                  <button type="submit" disabled={busy}>
                    {t('Create')}
                  </button>
                </form>
                {releases.map(item => (
                  <button
                    type="button"
                    key={item.id}
                    className={`deploy-release-choice ${releaseId === item.id ? 'selected' : ''}`}
                    onClick={() => setReleaseId(item.id)}
                  >
                    <b>{item.name}</b>
                    <span>
                      {t(item.status)} · {item.components.length} {t('components')}
                    </span>
                  </button>
                ))}
              </section>

              {!selectedRelease ? (
                <section className="panel deploy-empty">
                  {t('Select a release to inspect its components, attempts, and matrix.')}
                </section>
              ) : (
                <section className="panel deploy-card deploy-release-detail">
                  <div className="panel-heading">
                    <div>
                      <p className="eyebrow">{t('RELEASE DETAIL')}</p>
                      <h2>{selectedRelease.name}</h2>
                    </div>
                    <span className={`deploy-status ${selectedRelease.status.toLowerCase()}`}>
                      {t(selectedRelease.status)}
                    </span>
                  </div>

                  {selectedRelease.status !== 'Closed' && (
                    <div className="deploy-admin-row deploy-status-bar">
                      <span>
                        {selectedRelease.status === 'Draft'
                          ? t('Draft releases must be activated before registering attempts.')
                          : t('Release is active and ready to record deployments.')}
                      </span>
                      {selectedRelease.status === 'Draft' ? (
                        <button
                          disabled={busy}
                          type="button"
                          onClick={() =>
                            void run(() => deploymentsApi.setReleaseStatus(releaseId, 'Active'), t('Release activated.'))
                          }
                        >
                          {t('Activate')}
                        </button>
                      ) : (
                        <div className="deploy-component-actions">
                          {selectedRelease.components.length > 0 && environments.some(e => e.isActive) && (
                            <button
                              disabled={busy}
                              type="button"
                              className="primary-button"
                              onClick={openQuickDelivery}
                            >
                              ＋ {t('Quick delivery')}
                            </button>
                          )}
                          <button
                            disabled={busy}
                            type="button"
                            onClick={() =>
                              void run(
                                () => deploymentsApi.setReleaseStatus(releaseId, 'Closed'),
                                t('Release closed and locked.'),
                              )
                            }
                          >
                            {t('Close release')}
                          </button>
                        </div>
                      )}
                    </div>
                  )}

                  <div className="ui-tabs deploy-subtabs" role="tablist">
                    <button
                      type="button"
                      role="tab"
                      aria-selected={releaseSection === 'components'}
                      className={releaseSection === 'components' ? 'selected' : ''}
                      onClick={() => setReleaseSection('components')}
                    >
                      {t('Components & artifacts')} <b>{selectedRelease.components.length}</b>
                    </button>
                    {selectedRelease.status === 'Active' && (
                      <button
                        type="button"
                        role="tab"
                        aria-selected={releaseSection === 'attempts'}
                        className={releaseSection === 'attempts' ? 'selected' : ''}
                        onClick={() => setReleaseSection('attempts')}
                      >
                        {t('Attempts & verification')}
                      </button>
                    )}
                    <button
                      type="button"
                      role="tab"
                      aria-selected={releaseSection === 'matrix'}
                      className={releaseSection === 'matrix' ? 'selected' : ''}
                      onClick={() => setReleaseSection('matrix')}
                    >
                      {t('Matrix & history')} <b>{history.length}</b>
                    </button>
                  </div>

                  {releaseSection === 'components' && (
                    <>
                      {selectedRelease.status !== 'Closed' && (
                        <form
                          className="deploy-form artifact-form"
                          onSubmit={event =>
                            void submit(
                              event,
                              async () => {
                                await deploymentsApi.addReleaseComponent(releaseId, {
                                  projectComponentId: componentChoice,
                                  ...artifactFields(),
                                })
                                setComponentChoice('')
                              },
                              t('Release component added.'),
                            )
                          }
                        >
                          <label>
                            {t('Component')}
                            <select required value={componentChoice} onChange={e => setComponentChoice(e.target.value)}>
                              <option value="">{t('Choose component…')}</option>
                              {components
                                .filter(x => !selectedRelease.components.some(c => c.projectComponentId === x.id))
                                .map(x => (
                                  <option key={x.id} value={x.id}>
                                    {x.name} · {t(x.kind)}
                                  </option>
                                ))}
                            </select>
                          </label>
                          <label>
                            {t('Source commit SHA')}
                            <input
                              value={sourceCommitSha}
                              onChange={e => setSourceCommitSha(e.target.value)}
                              placeholder="Git commit"
                            />
                          </label>
                          <label>
                            {t('Artifact version')}
                            <input
                              value={artifactVersion}
                              onChange={e => setArtifactVersion(e.target.value)}
                              placeholder="1.2.3"
                            />
                          </label>
                          <details className="ui-advanced">
                            <summary>{t('Advanced artifact identity (SHA-256, identifier)')}</summary>
                            <div className="ui-advanced-grid">
                              <label>
                                {t('Artifact SHA-256')}
                                <input
                                  value={artifactHash}
                                  onChange={e => setArtifactHash(e.target.value)}
                                  placeholder={t('64 hexadecimal characters')}
                                />
                              </label>
                              <label>
                                {t('Artifact identifier')}
                                <input
                                  value={artifactIdentifier}
                                  onChange={e => setArtifactIdentifier(e.target.value)}
                                  placeholder={t('Package or image identifier')}
                                />
                              </label>
                            </div>
                          </details>
                          <button type="submit" disabled={busy || !componentChoice}>
                            {t('Include component')}
                          </button>
                        </form>
                      )}

                      {selectedRelease.components.map(component => (
                        <div className="deploy-component-row" key={component.id}>
                          <div className="deploy-component">
                            <b>{component.componentName}</b>
                            <span>
                              Commit <code>{short(component.sourceCommitSha)}</code>
                            </span>
                            <span>
                              Version <code>{component.artifactVersion ?? '—'}</code>
                            </span>
                            <span>
                              SHA-256 <code>{short(component.artifactHashSha256)}</code>
                            </span>
                            <span>
                              {t('Identifier')} <code>{component.artifactIdentifier ?? '—'}</code>
                            </span>
                          </div>
                          <div className="deploy-associations">
                            <small>
                              Jira {component.jiraKeys.join(', ') || '—'} · GitHub {component.gitHubKeys.join(', ') || '—'}
                            </small>
                            <select
                              aria-label={t('Jira issue for {0}', component.componentName)}
                              value={jiraChoices[component.id] ?? ''}
                              onChange={e =>
                                setJiraChoices(current => ({ ...current, [component.id]: e.target.value }))
                              }
                            >
                              <option value="">{t('Link Jira issue…')}</option>
                              {linkOptions.jiraIssues.map(issue => (
                                <option key={issue.id} value={issue.id}>
                                  {issue.key} · {issue.summary}
                                </option>
                              ))}
                            </select>
                            <button
                              disabled={busy || !jiraChoices[component.id]}
                              type="button"
                              onClick={() =>
                                void run(
                                  () =>
                                    deploymentsApi.linkReleaseComponent(component.id, {
                                      jiraIssueId: jiraChoices[component.id],
                                    }),
                                  t('Jira issue associated.'),
                                )
                              }
                            >
                              {t('Link Jira')}
                            </button>
                            <select
                              aria-label={t('GitHub item for {0}', component.componentName)}
                              value={gitHubChoices[component.id] ?? ''}
                              onChange={e =>
                                setGitHubChoices(current => ({ ...current, [component.id]: e.target.value }))
                              }
                            >
                              <option value="">{t('Link GitHub item…')}</option>
                              {linkOptions.gitHubItems.map(item => (
                                <option key={item.id} value={item.id}>
                                  {t(item.kind)} {item.key} · {item.title ?? ''}
                                </option>
                              ))}
                            </select>
                            <button
                              disabled={busy || !gitHubChoices[component.id]}
                              type="button"
                              onClick={() =>
                                void run(
                                  () =>
                                    deploymentsApi.linkReleaseComponent(component.id, {
                                      gitHubItemId: Number(gitHubChoices[component.id]),
                                    }),
                                  t('GitHub item associated.'),
                                )
                              }
                            >
                              {t('Link GitHub')}
                            </button>
                          </div>
                        </div>
                      ))}
                    </>
                  )}

                  {releaseSection === 'attempts' && selectedRelease.status === 'Active' && (
                    <>
                      <div className="deploy-workflow-grid">
                        <form
                          className="deploy-form"
                          onSubmit={event =>
                            void submit(
                              event,
                              async () => {
                                const item = await deploymentsApi.createAttempt({
                                  releaseComponentId: currentAttemptComponent,
                                  environmentId: currentAttemptEnvironment,
                                  kind: 'Standard',
                                  ...artifactFields(),
                                  responsiblePerson: responsible,
                                  notes: null,
                                  idempotencyKey: crypto.randomUUID(),
                                })
                                setSelectedAttemptId(item.id)
                              },
                              t('Attempt recorded as Planned.'),
                            )
                          }
                        >
                          <h3>{t('Record deployment attempt')}</h3>
                          <label>
                            {t('Component')}
                            <select
                              required
                              value={currentAttemptComponent}
                              onChange={e => setAttemptComponent(e.target.value)}
                            >
                              {selectedRelease.components.map(x => (
                                <option key={x.id} value={x.id}>
                                  {x.componentName}
                                </option>
                              ))}
                            </select>
                          </label>
                          <label>
                            {t('Environment')}
                            <select
                              required
                              value={currentAttemptEnvironment}
                              onChange={e => setAttemptEnvironment(e.target.value)}
                            >
                              {environments
                                .filter(x => x.isActive)
                                .map(x => (
                                  <option key={x.id} value={x.id}>
                                    {x.name}
                                  </option>
                                ))}
                            </select>
                          </label>
                          <label>
                            {t('Responsible person')}
                            <input
                              required
                              maxLength={160}
                              value={responsible}
                              onChange={e => setResponsible(e.target.value)}
                            />
                          </label>
                          <label>
                            {t('Source commit SHA')}
                            <input value={sourceCommitSha} onChange={e => setSourceCommitSha(e.target.value)} />
                          </label>
                          <label>
                            {t('Artifact version')}
                            <input value={artifactVersion} onChange={e => setArtifactVersion(e.target.value)} />
                          </label>
                          <details className="ui-advanced">
                            <summary>{t('Advanced artifact identity (SHA-256, identifier)')}</summary>
                            <div className="ui-advanced-grid">
                              <label>
                                {t('Artifact SHA-256')}
                                <input value={artifactHash} onChange={e => setArtifactHash(e.target.value)} />
                              </label>
                              <label>
                                {t('Artifact identifier')}
                                <input value={artifactIdentifier} onChange={e => setArtifactIdentifier(e.target.value)} />
                              </label>
                            </div>
                          </details>
                          <button type="submit" disabled={busy}>
                            {t('Record attempt')}
                          </button>
                        </form>

                        <section className="deploy-form">
                          <h3>{t('Record evidence and verification')}</h3>
                          <label>
                            {t('Attempt')}
                            <select value={selectedAttemptId} onChange={e => setSelectedAttemptId(e.target.value)}>
                              <option value="">{t('Choose attempt…')}</option>
                              {history.map(item => (
                                <option key={item.id} value={item.id}>
                                  {item.componentName} · {item.environmentName} · {t(item.declaredStatus)} ·{' '}
                                  {new Date(item.createdAtUtc).toLocaleString(locale)}
                                </option>
                              ))}
                            </select>
                          </label>
                          {selectedAttempt && (
                            <>
                              <div className="deploy-attempt-status">
                                {t(selectedAttempt.kind)} {t('· Declared')} {t(selectedAttempt.declaredStatus)}
                                <div>
                                  {selectedAttempt.declaredStatus === 'Planned' && (
                                    <button
                                      disabled={busy}
                                      type="button"
                                      onClick={() =>
                                        void run(
                                          () =>
                                            deploymentsApi.addEvent(selectedAttempt.id, {
                                              kind: 'StatusChanged',
                                              declaredStatus: 'Started',
                                              actor: responsible || 'User',
                                              message: null,
                                              idempotencyKey: crypto.randomUUID(),
                                            }),
                                          t('Attempt marked Started.'),
                                        )
                                      }
                                    >
                                      {t('Start')}
                                    </button>
                                  )}
                                  {selectedAttempt.declaredStatus === 'Started' && (
                                    <>
                                      <button
                                        disabled={busy}
                                        type="button"
                                        onClick={() =>
                                          void run(
                                            () =>
                                              deploymentsApi.addEvent(selectedAttempt.id, {
                                                kind: 'StatusChanged',
                                                declaredStatus: 'Succeeded',
                                                actor: responsible || 'User',
                                                message: null,
                                                idempotencyKey: crypto.randomUUID(),
                                              }),
                                            t('Success declared; this is not a verification.'),
                                          )
                                        }
                                      >
                                        {t('Declare success')}
                                      </button>
                                      <button
                                        disabled={busy}
                                        type="button"
                                        onClick={() =>
                                          void run(
                                            () =>
                                              deploymentsApi.addEvent(selectedAttempt.id, {
                                                kind: 'StatusChanged',
                                                declaredStatus: 'Failed',
                                                actor: responsible || 'User',
                                                message: null,
                                                idempotencyKey: crypto.randomUUID(),
                                              }),
                                            t('Failure recorded.'),
                                          )
                                        }
                                      >
                                        {t('Declare failure')}
                                      </button>
                                    </>
                                  )}
                                </div>
                              </div>

                              <form
                                className="deploy-form nested"
                                onSubmit={event =>
                                  void submit(
                                    event,
                                    async () => {
                                      const item = await deploymentsApi.addEvidence(selectedAttempt.id, {
                                        kind: 'Text',
                                        label: 'Operator evidence',
                                        value: evidenceText,
                                        addedBy: responsible || 'User',
                                        idempotencyKey: crypto.randomUUID(),
                                      })
                                      setEvidenceId(item.id)
                                      setEvidenceText('')
                                    },
                                    t('Evidence added to immutable history.'),
                                  )
                                }
                              >
                                <label>
                                  {t('Evidence note')}
                                  <textarea
                                    required
                                    maxLength={2048}
                                    value={evidenceText}
                                    onChange={e => setEvidenceText(e.target.value)}
                                  />
                                </label>
                                <button type="submit" disabled={busy}>
                                  {t('Add evidence')}
                                </button>
                              </form>

                              <form
                                className="deploy-form nested"
                                onSubmit={event =>
                                  void submit(
                                    event,
                                    () =>
                                      deploymentsApi.addVerification(selectedAttempt.id, {
                                        kind: verificationKind,
                                        outcome: verificationOutcome,
                                        verifiedBy: verifier,
                                        observedArtifactVersion: observedVersion || null,
                                        observedArtifactHashSha256: null,
                                        observedArtifactIdentifier: null,
                                        notes: null,
                                        evidenceIds: [evidenceId],
                                        idempotencyKey: crypto.randomUUID(),
                                      }),
                                    t('Verification result recorded with evidence.'),
                                  )
                                }
                              >
                                <label>
                                  {t('Verification source')}
                                  <select value={verificationKind} onChange={e => setVerificationKind(e.target.value)}>
                                    <option value="Manual">Manual</option>
                                    <option value="DeclaredAutomationEvidence">
                                      {t('Automation evidence reviewed by operator')}
                                    </option>
                                  </select>
                                </label>
                                <label>
                                  {t('Outcome')}
                                  <select
                                    value={verificationOutcome}
                                    onChange={e => setVerificationOutcome(e.target.value)}
                                  >
                                    <option value="Approved">{t('Approved')}</option>
                                    <option value="Failed">{t('Failed')}</option>
                                    <option value="Inconclusive">{t('Inconclusive')}</option>
                                    <option value="NotVerified">{t('Not verified')}</option>
                                  </select>
                                </label>
                                <label>
                                  {t('Verifier')}
                                  <input required value={verifier} onChange={e => setVerifier(e.target.value)} />
                                </label>
                                {verificationOutcome === 'Approved' && (
                                  <label>
                                    {t('Observed version')}
                                    <input
                                      required
                                      value={observedVersion}
                                      onChange={e => setObservedVersion(e.target.value)}
                                    />
                                  </label>
                                )}
                                <label>
                                  {t('Evidence ID')}
                                  <select required value={evidenceId} onChange={e => setEvidenceId(e.target.value)}>
                                    <option value="">{t('Choose evidence…')}</option>
                                    {selectedAttempt.evidence.map(item => (
                                      <option key={item.id} value={item.id}>
                                        {item.label} · {item.id}
                                      </option>
                                    ))}
                                  </select>
                                </label>
                                <button
                                  type="submit"
                                  disabled={
                                    busy ||
                                    !evidenceId ||
                                    (verificationOutcome === 'Approved' && selectedAttempt.declaredStatus !== 'Succeeded')
                                  }
                                >
                                  {t('Record verification result')}
                                </button>
                              </form>
                            </>
                          )}
                        </section>
                      </div>

                      <section className="deploy-rollback">
                        <h3>{t('Record rollback attempt')}</h3>
                        <p>{t('Creates a new attempt; the source deployment and its history remain unchanged.')}</p>
                        <div className="deploy-form inline">
                          <label>
                            {t('Source deployment')}
                            <select value={rollbackSourceId} onChange={e => setRollbackSourceId(e.target.value)}>
                              <option value="">{t('Choose source attempt…')}</option>
                              {history
                                .filter(
                                  x =>
                                    x.releaseComponentId === currentAttemptComponent &&
                                    x.environmentId === currentAttemptEnvironment &&
                                    x.declaredStatus === 'Succeeded',
                                )
                                .map(x => (
                                  <option key={x.id} value={x.id}>
                                    {x.artifactVersion ?? x.artifactHashSha256 ?? x.id} ·{' '}
                                    {new Date(x.createdAtUtc).toLocaleString(locale)}
                                  </option>
                                ))}
                            </select>
                          </label>
                          <button
                            disabled={
                              busy ||
                              !rollbackSourceId ||
                              (!artifactVersion && !artifactHash && !artifactIdentifier)
                            }
                            type="button"
                            onClick={() =>
                              void run(
                                () =>
                                  deploymentsApi.createAttempt({
                                    releaseComponentId: currentAttemptComponent,
                                    environmentId: currentAttemptEnvironment,
                                    kind: 'Rollback',
                                    rollbackSourceDeploymentId: rollbackSourceId,
                                    ...artifactFields(),
                                    responsiblePerson: responsible || 'User',
                                    notes: 'Rollback target artifact entered by operator.',
                                    idempotencyKey: crypto.randomUUID(),
                                  }),
                                t('Rollback attempt recorded as Planned.'),
                              )
                            }
                          >
                            {t('Create rollback attempt')}
                          </button>
                        </div>
                      </section>
                    </>
                  )}

                  {releaseSection === 'matrix' && (
                    <>
                      <div className="deploy-matrix-wrap">
                        <h3>{t('Component / environment matrix')}</h3>
                        <table className="deploy-matrix">
                          <thead>
                            <tr>
                              <th>{t('Component')}</th>
                              <th>{t('Environment')}</th>
                              <th>{t('Latest attempt')}</th>
                              <th>{t('Last success declared')}</th>
                              <th>{t('Last verified')}</th>
                              <th>{t('Pending / confidence')}</th>
                            </tr>
                          </thead>
                          <tbody>
                            {matrix.map(row => (
                              <tr key={`${row.releaseComponentId}-${row.environmentId}`}>
                                <td>{row.componentName}</td>
                                <td>{row.environmentName}</td>
                                <td>
                                  {row.latestAttemptStatus
                                    ? `${row.latestAttemptStatus} · ${short(row.latestAttemptId)} · ${row.latestAttemptVersion ?? short(row.latestAttemptHash)}`
                                    : t('No attempt')}
                                </td>
                                <td>{row.lastSuccessfulDeclaredVersion ?? short(row.lastSuccessfulDeclaredHash)}</td>
                                <td>
                                  {row.lastVerifiedVersion ?? short(row.lastVerifiedHash)}
                                  {row.lastVerifiedAtUtc && (
                                    <small>{new Date(row.lastVerifiedAtUtc).toLocaleString(locale)}</small>
                                  )}
                                </td>
                                <td>
                                  {row.isDeploymentPending && (
                                    <small className="uncertain">{t('Deployment pending')}</small>
                                  )}
                                  {row.isVerificationPending && (
                                    <small className="uncertain">{t('Verification pending')}</small>
                                  )}
                                  <span className={row.isUncertain ? t('uncertain') : ''}>
                                    {confidenceLabel[row.confidence] ?? row.confidence}
                                  </span>
                                  {row.uncertaintyReason && <small>{row.uncertaintyReason}</small>}
                                </td>
                              </tr>
                            ))}
                          </tbody>
                        </table>
                      </div>

                      <div className="deploy-history">
                        <h3>{t('Immutable deployment history')}</h3>
                        {history.map(item => (
                          <article key={item.id}>
                            <div>
                              <b>{item.componentName}</b> · {item.environmentName} · {t(item.kind)} ·{' '}
                              {t(item.declaredStatus)}
                              <small>
                                {new Date(item.createdAtUtc).toLocaleString(locale)} · {item.responsiblePerson} ·{' '}
                                {item.artifactVersion ?? item.artifactHashSha256 ?? t('No artifact identity')}
                              </small>
                            </div>
                            <div>
                              {item.events.map(event => (
                                <small key={event.id}>
                                  {t(event.kind)}: {event.declaredStatus ?? event.message}
                                </small>
                              ))}
                              {item.evidence.map(evidence => (
                                <small key={evidence.id}>
                                  {t('Evidence:')} {evidence.label} — {evidence.value}
                                </small>
                              ))}
                              {item.verifications.map(verification => (
                                <small key={verification.id}>
                                  {t('Verification:')} {t(verification.kind)} / {t(verification.outcome)}{' '}
                                  {t('· evidence')}{' '}
                                  {verification.hasSufficientEvidence ? t('present') : t('missing')}
                                </small>
                              ))}
                            </div>
                          </article>
                        ))}
                      </div>
                    </>
                  )}
                </section>
              )}
            </div>
          )}
        </>
      )}

      <Modal
        open={showQuickDelivery}
        eyebrow={projects.find(p => p.id === projectId)?.name}
        title={t('Register deployment')}
        description={t(
          'One-step deployment: creates or reuses the release, includes the component, and records the verified delivery automatically.',
        )}
        closeLabel={t('Close dialog')}
        onClose={() => !busy && setShowQuickDelivery(false)}
      >
        <form className="ui-modal-form" onSubmit={event => void submitQuickDelivery(event)}>
          <label>
            {t('Component')}
            <select required value={qdComponentId} onChange={e => setQdComponentId(e.target.value)}>
              {activeComponents.map(c => (
                <option key={c.id} value={c.id}>
                  {c.name} · {t(c.kind)}
                </option>
              ))}
            </select>
          </label>
          <label>
            {t('Environment')}
            <select required value={qdEnvironmentId} onChange={e => setQdEnvironmentId(e.target.value)}>
              {activeEnvironments.map(env => (
                <option key={env.id} value={env.id}>
                  {env.name} ({env.code})
                </option>
              ))}
            </select>
          </label>
          <label>
            {t('Artifact version')}
            <input
              required
              value={qdVersion}
              onChange={e => setQdVersion(e.target.value)}
              placeholder="0.1.15"
            />
          </label>
          <label>
            {t('Responsible person')}
            <input required maxLength={160} value={qdResponsible} onChange={e => setQdResponsible(e.target.value)} />
          </label>
          <label>
            {t('Evidence note')}
            <textarea
              required={qdVerify}
              rows={2}
              maxLength={2048}
              value={qdEvidence}
              onChange={e => setQdEvidence(e.target.value)}
              placeholder="Smoke test OK / URL verified"
            />
          </label>
          <label className="check-label">
            <input type="checkbox" checked={qdVerify} onChange={e => setQdVerify(e.target.checked)} />
            {t('Mark as manually verified')}
          </label>
          <div className="ui-modal-actions">
            <button
              type="button"
              className="secondary-button"
              disabled={busy}
              onClick={() => setShowQuickDelivery(false)}
            >
              {t('Cancel')}
            </button>
            <button type="submit" className="primary-button" disabled={busy || !qdComponentId || !qdEnvironmentId || !qdVersion.trim()}>
              {t('Register deployment')}
            </button>
          </div>
        </form>
      </Modal>

      {error && (
        <div className="deploy-toast error" role="alert">
          <span>{error}</span>
          <button
            type="button"
            className="deploy-toast-close"
            aria-label={t('Dismiss notification')}
            onClick={() => setError('')}
          >
            <CloseIcon size={14} />
          </button>
        </div>
      )}
      {notice && (
        <div className="deploy-toast" role="status">
          <span>{notice}</span>
          <button
            type="button"
            className="deploy-toast-close"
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

function short(value?: string | null) {
  return value ? `${value.slice(0, 12)}${value.length > 12 ? '…' : ''}` : '—'
}

function message(error: unknown) {
  return error instanceof Error ? error.message : 'Deployment request failed.'
}
