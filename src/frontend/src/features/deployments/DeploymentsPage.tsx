import { useCallback, useEffect, useMemo, useState, type FormEvent } from 'react'
import { deploymentsApi, type Attempt, type Component, type Environment, type LinkOptions, type MatrixRow, type Project, type Release, type Repository } from './api'
import './deployments.css'

const componentKinds = ['Backend', 'Frontend', 'Worker', 'Api', 'Sql', 'Other']
const confidenceLabel: Record<string, string> = { None: 'No data', Declared: 'Declared', EvidenceReported: 'Automation evidence reported', ManuallyVerified: 'Manually verified', AuthenticatedAutomationVerified: 'Authenticated automation', Uncertain: 'Uncertain' }

export function DeploymentsPage() {
  const [projects, setProjects] = useState<Project[]>([])
  const [projectId, setProjectId] = useState('')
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
  const selectedRelease = useMemo(() => releases.find(x => x.id === releaseId), [releases, releaseId])
  const selectedAttempt = useMemo(() => history.find(x => x.id === selectedAttemptId), [history, selectedAttemptId])
  const currentAttemptComponent = selectedRelease?.components.some(x => x.id === attemptComponent) ? attemptComponent : selectedRelease?.components[0]?.id || ''
  const currentAttemptEnvironment = environments.some(x => x.id === attemptEnvironment && x.isActive) ? attemptEnvironment : environments.find(x => x.isActive)?.id || ''

  const reload = useCallback(async () => {
    if (!projectId) return
    const [nextEnvironments, nextComponents, nextReleases, repos, nextLinkOptions] = await Promise.all([
      deploymentsApi.environments(projectId), deploymentsApi.components(projectId), deploymentsApi.releases(projectId), deploymentsApi.repositories(), deploymentsApi.linkOptions(projectId),
    ])
    setEnvironments(nextEnvironments); setComponents(nextComponents); setReleases(nextReleases); setRepositories(repos.filter(x => x.projectId === projectId)); setLinkOptions(nextLinkOptions)
    if (releaseId && nextReleases.some(x => x.id === releaseId)) {
      const [nextMatrix, nextHistory] = await Promise.all([deploymentsApi.matrix(releaseId), deploymentsApi.history(releaseId)])
      setMatrix(nextMatrix); setHistory(nextHistory)
    } else { setMatrix([]); setHistory([]); setReleaseId('') }
  }, [projectId, releaseId])

  useEffect(() => {
    let active = true
    void deploymentsApi.projects().then(items => {
      if (!active) return
      setProjects(items)
      if (items[0]) setProjectId(items[0].id)
    }).catch(reason => { if (active) setError(message(reason)) })
    return () => { active = false }
  }, [])
  useEffect(() => {
    let active = true
    if (!projectId) return
    void Promise.all([deploymentsApi.environments(projectId), deploymentsApi.components(projectId), deploymentsApi.releases(projectId), deploymentsApi.repositories(), deploymentsApi.linkOptions(projectId)])
      .then(([nextEnvironments, nextComponents, nextReleases, repos, nextLinkOptions]) => {
        if (!active) return
        setEnvironments(nextEnvironments); setComponents(nextComponents); setReleases(nextReleases); setRepositories(repos.filter(x => x.projectId === projectId)); setLinkOptions(nextLinkOptions)
      }).catch(reason => { if (active) setError(message(reason)) })
    return () => { active = false }
  }, [projectId])
  useEffect(() => {
    let active = true
    if (!releaseId) return
    void Promise.all([deploymentsApi.matrix(releaseId), deploymentsApi.history(releaseId)]).then(([rows, rowsHistory]) => {
      if (!active) return
      setMatrix(rows); setHistory(rowsHistory)
    }).catch(reason => { if (active) setError(message(reason)) })
    return () => { active = false }
  }, [releaseId])

  async function run(work: () => Promise<unknown>, success: string) {
    setBusy(true); setError(''); setNotice('')
    try { await work(); setNotice(success); await reload() } catch (reason) { setError(message(reason)) } finally { setBusy(false) }
  }
  async function submit(event: FormEvent, work: () => Promise<unknown>, success: string) { event.preventDefault(); await run(work, success) }
  function artifactFields() { return { sourceCommitSha: sourceCommitSha || null, artifactVersion: artifactVersion || null, artifactHashSha256: artifactHash || null, artifactIdentifier: artifactIdentifier || null } }

  return <div className="deploy-page">
    <header className="deploy-heading"><div><p className="eyebrow">LOCAL RELEASE CONTROL</p><h1>Deployments</h1><p>Registra intentos, evidencia y observaciones sin ejecutar despliegues ni verificaciones.</p></div><span className="local-badge">LOCAL ONLY</span></header>
    <section className="panel deploy-project"><label>Project<select value={projectId} onChange={event => { setProjectId(event.target.value); setReleaseId('') }}><option value="">Select a project</option>{projects.map(item => <option key={item.id} value={item.id}>{item.name}</option>)}</select></label></section>
    {!projectId ? <section className="panel deploy-empty">Registra un proyecto en Projects &amp; repositories para configurar sus ambientes.</section> : <>
      <div className="deploy-admin-grid">
        <section className="panel deploy-card"><div className="panel-heading"><div><p className="eyebrow">TARGETS</p><h2>Environments</h2></div></div>
          <form className="deploy-form inline" onSubmit={event => void submit(event, () => deploymentsApi.saveEnvironment({ projectId, name: environmentName, code: environmentCode }), 'Environment saved.')}><input aria-label="Environment name" required maxLength={120} placeholder="Name, e.g. Test" value={environmentName} onChange={e => setEnvironmentName(e.target.value)} /><input aria-label="Environment code" required maxLength={40} placeholder="Code, e.g. TEST" value={environmentCode} onChange={e => setEnvironmentCode(e.target.value)} /><button type="submit" disabled={busy}>Add</button></form>
          {environments.map(env => <div className="deploy-admin-row" key={env.id}><span><b>{env.code}</b> · {env.name}</span><button disabled={busy} type="button" onClick={() => void run(() => deploymentsApi.setEnvironmentActive(env.id, !env.isActive), env.isActive ? 'Environment deactivated; its history remains.' : 'Environment activated.')}>{env.isActive ? 'Deactivate' : 'Activate'}</button></div>)}
        </section>
        <section className="panel deploy-card"><div className="panel-heading"><div><p className="eyebrow">PROJECT SHAPE</p><h2>Components</h2></div></div>
          <form className="deploy-form inline" onSubmit={event => void submit(event, () => deploymentsApi.saveComponent({ projectId, name: componentName, kind: componentKind }), 'Component saved.')}><input aria-label="Component name" required maxLength={160} placeholder="Component name" value={componentName} onChange={e => setComponentName(e.target.value)} /><select aria-label="Component type" value={componentKind} onChange={e => setComponentKind(e.target.value)}>{componentKinds.map(kind => <option key={kind}>{kind}</option>)}</select><button type="submit" disabled={busy}>Add</button></form>
          {components.map(component => <div className="deploy-admin-row stacked" key={component.id}><span><b>{component.name}</b><small>{component.kind} · {component.isActive ? 'Active' : 'Inactive'} · {component.repositoryIds.length} repositories</small></span><div className="deploy-component-actions"><input aria-label={`New name for ${component.name}`} value={componentNames[component.id] ?? component.name} onChange={e => setComponentNames(current => ({ ...current, [component.id]: e.target.value }))} /><button disabled={busy || !componentNames[component.id] || componentNames[component.id] === component.name} type="button" onClick={() => void run(() => deploymentsApi.updateComponent(component.id, { projectId, name: componentNames[component.id], kind: component.kind, description: component.description }), 'Component renamed; release snapshots retain their recorded name.')}>Rename</button>{component.isActive && repositories.length > 0 && <><select aria-label={`Repository for ${component.name}`} value={repoChoice} onChange={e => setRepoChoice(e.target.value)}><option value="">Associate repository…</option>{repositories.map(repo => <option key={repo.id} value={repo.id}>{repo.path}</option>)}</select><button disabled={busy || !repoChoice} type="button" onClick={() => void run(() => deploymentsApi.linkRepository(component.id, repoChoice), 'Repository associated.')}>Link</button></>}<button disabled={busy} type="button" onClick={() => void run(() => deploymentsApi.setComponentActive(component.id, !component.isActive), component.isActive ? 'Component deactivated; snapshots and history remain.' : 'Component activated.')}>{component.isActive ? 'Deactivate' : 'Activate'}</button></div></div>)}
        </section>
      </div>
      <div className="deploy-main-grid">
        <section className="panel deploy-card"><div className="panel-heading"><div><p className="eyebrow">RELEASES</p><h2>Release catalog</h2></div></div>
          <form className="deploy-form inline" onSubmit={event => void submit(event, async () => { const item = await deploymentsApi.createRelease({ projectId, name: releaseName, idempotencyKey: crypto.randomUUID() }); setReleaseId(item.id); setReleaseName('') }, 'Release created as Draft.')}><input aria-label="Release name" required maxLength={160} placeholder="Release name" value={releaseName} onChange={e => setReleaseName(e.target.value)} /><button type="submit" disabled={busy}>Create</button></form>
          {releases.map(item => <button type="button" key={item.id} className={`deploy-release-choice ${releaseId === item.id ? 'selected' : ''}`} onClick={() => setReleaseId(item.id)}><b>{item.name}</b><span>{item.status} · {item.components.length} components</span></button>)}
        </section>
        {selectedRelease && <section className="panel deploy-card deploy-release-detail"><div className="panel-heading"><div><p className="eyebrow">RELEASE DETAIL</p><h2>{selectedRelease.name}</h2></div><span className={`deploy-status ${selectedRelease.status.toLowerCase()}`}>{selectedRelease.status}</span></div>
          {selectedRelease.status !== 'Closed' && <><form className="deploy-form artifact-form" onSubmit={event => void submit(event, async () => { await deploymentsApi.addReleaseComponent(releaseId, { projectComponentId: componentChoice, ...artifactFields() }); setComponentChoice('') }, 'Release component added.') }>
            <label>Component<select required value={componentChoice} onChange={e => setComponentChoice(e.target.value)}><option value="">Choose component…</option>{components.filter(x => !selectedRelease.components.some(c => c.projectComponentId === x.id)).map(x => <option key={x.id} value={x.id}>{x.name} · {x.kind}</option>)}</select></label>
            <label>Source commit SHA<input value={sourceCommitSha} onChange={e => setSourceCommitSha(e.target.value)} placeholder="Git commit" /></label><label>Artifact version<input value={artifactVersion} onChange={e => setArtifactVersion(e.target.value)} placeholder="1.2.3" /></label>
            <label>Artifact SHA-256<input value={artifactHash} onChange={e => setArtifactHash(e.target.value)} placeholder="64 hexadecimal characters" /></label><label>Artifact identifier<input value={artifactIdentifier} onChange={e => setArtifactIdentifier(e.target.value)} placeholder="Package or image identifier" /></label><button type="submit" disabled={busy || !componentChoice}>Include component</button>
          </form>
          <div className="deploy-admin-row"><span>Draft releases must be activated before registering attempts.</span>{selectedRelease.status === 'Draft' ? <button disabled={busy} type="button" onClick={() => void run(() => deploymentsApi.setReleaseStatus(releaseId, 'Active'), 'Release activated.')}>Activate</button> : <button disabled={busy} type="button" onClick={() => void run(() => deploymentsApi.setReleaseStatus(releaseId, 'Closed'), 'Release closed and locked.')}>Close release</button>}</div></>}
          {selectedRelease.components.map(component => <div className="deploy-component-row" key={component.id}><div className="deploy-component"><b>{component.componentName}</b><span>Commit <code>{short(component.sourceCommitSha)}</code></span><span>Version <code>{component.artifactVersion ?? '—'}</code></span><span>SHA-256 <code>{short(component.artifactHashSha256)}</code></span><span>Identifier <code>{component.artifactIdentifier ?? '—'}</code></span></div><div className="deploy-associations"><small>Jira {component.jiraKeys.join(', ') || '—'} · GitHub {component.gitHubKeys.join(', ') || '—'}</small><select aria-label={`Jira issue for ${component.componentName}`} value={jiraChoices[component.id] ?? ''} onChange={e => setJiraChoices(current => ({ ...current, [component.id]: e.target.value }))}><option value="">Link Jira issue…</option>{linkOptions.jiraIssues.map(issue => <option key={issue.id} value={issue.id}>{issue.key} · {issue.summary}</option>)}</select><button disabled={busy || !jiraChoices[component.id]} type="button" onClick={() => void run(() => deploymentsApi.linkReleaseComponent(component.id, { jiraIssueId: jiraChoices[component.id] }), 'Jira issue associated.')}>Link Jira</button><select aria-label={`GitHub item for ${component.componentName}`} value={gitHubChoices[component.id] ?? ''} onChange={e => setGitHubChoices(current => ({ ...current, [component.id]: e.target.value }))}><option value="">Link GitHub item…</option>{linkOptions.gitHubItems.map(item => <option key={item.id} value={item.id}>{item.kind} {item.key} · {item.title ?? ''}</option>)}</select><button disabled={busy || !gitHubChoices[component.id]} type="button" onClick={() => void run(() => deploymentsApi.linkReleaseComponent(component.id, { gitHubItemId: Number(gitHubChoices[component.id]) }), 'GitHub item associated.')}>Link GitHub</button></div></div>)}
          {selectedRelease.status === 'Active' && <div className="deploy-workflow-grid">
            <form className="deploy-form" onSubmit={event => void submit(event, async () => { const item = await deploymentsApi.createAttempt({ releaseComponentId: currentAttemptComponent, environmentId: currentAttemptEnvironment, kind: 'Standard', ...artifactFields(), responsiblePerson: responsible, notes: null, idempotencyKey: crypto.randomUUID() }); setSelectedAttemptId(item.id) }, 'Attempt recorded as Planned.') }><h3>Record deployment attempt</h3><label>Component<select required value={currentAttemptComponent} onChange={e => setAttemptComponent(e.target.value)}>{selectedRelease.components.map(x => <option key={x.id} value={x.id}>{x.componentName}</option>)}</select></label><label>Environment<select required value={currentAttemptEnvironment} onChange={e => setAttemptEnvironment(e.target.value)}>{environments.filter(x => x.isActive).map(x => <option key={x.id} value={x.id}>{x.name}</option>)}</select></label>
              <label>Responsible person<input required maxLength={160} value={responsible} onChange={e => setResponsible(e.target.value)} /></label><label>Source commit SHA<input value={sourceCommitSha} onChange={e => setSourceCommitSha(e.target.value)} /></label><label>Artifact version<input value={artifactVersion} onChange={e => setArtifactVersion(e.target.value)} /></label><label>Artifact SHA-256<input value={artifactHash} onChange={e => setArtifactHash(e.target.value)} /></label><label>Artifact identifier<input value={artifactIdentifier} onChange={e => setArtifactIdentifier(e.target.value)} /></label><button type="submit" disabled={busy}>Record attempt</button>
            </form>
            <section className="deploy-form"><h3>Record evidence and verification</h3><label>Attempt<select value={selectedAttemptId} onChange={e => setSelectedAttemptId(e.target.value)}><option value="">Choose attempt…</option>{history.map(item => <option key={item.id} value={item.id}>{item.componentName} · {item.environmentName} · {item.declaredStatus} · {new Date(item.createdAtUtc).toLocaleString()}</option>)}</select></label>
              {selectedAttempt && <><div className="deploy-attempt-status">{selectedAttempt.kind} · Declared {selectedAttempt.declaredStatus}<div>{selectedAttempt.declaredStatus === 'Planned' && <button disabled={busy} type="button" onClick={() => void run(() => deploymentsApi.addEvent(selectedAttempt.id, { kind: 'StatusChanged', declaredStatus: 'Started', actor: responsible || 'User', message: null, idempotencyKey: crypto.randomUUID() }), 'Attempt marked Started.')}>Start</button>}{selectedAttempt.declaredStatus === 'Started' && <><button disabled={busy} type="button" onClick={() => void run(() => deploymentsApi.addEvent(selectedAttempt.id, { kind: 'StatusChanged', declaredStatus: 'Succeeded', actor: responsible || 'User', message: null, idempotencyKey: crypto.randomUUID() }), 'Success declared; this is not a verification.')}>Declare success</button><button disabled={busy} type="button" onClick={() => void run(() => deploymentsApi.addEvent(selectedAttempt.id, { kind: 'StatusChanged', declaredStatus: 'Failed', actor: responsible || 'User', message: null, idempotencyKey: crypto.randomUUID() }), 'Failure recorded.')}>Declare failure</button></>}</div></div>
                <form className="deploy-form nested" onSubmit={event => void submit(event, async () => { const item = await deploymentsApi.addEvidence(selectedAttempt.id, { kind: 'Text', label: 'Operator evidence', value: evidenceText, addedBy: responsible || 'User', idempotencyKey: crypto.randomUUID() }); setEvidenceId(item.id); setEvidenceText('') }, 'Evidence added to immutable history.')}><label>Evidence note<textarea required maxLength={2048} value={evidenceText} onChange={e => setEvidenceText(e.target.value)} /></label><button type="submit" disabled={busy}>Add evidence</button></form>
                <form className="deploy-form nested" onSubmit={event => void submit(event, () => deploymentsApi.addVerification(selectedAttempt.id, { kind: verificationKind, outcome: verificationOutcome, verifiedBy: verifier, observedArtifactVersion: observedVersion || null, observedArtifactHashSha256: null, observedArtifactIdentifier: null, notes: null, evidenceIds: [evidenceId], idempotencyKey: crypto.randomUUID() }), 'Verification result recorded with evidence.') }><label>Verification source<select value={verificationKind} onChange={e => setVerificationKind(e.target.value)}><option value="Manual">Manual</option><option value="DeclaredAutomationEvidence">Automation evidence reviewed by operator</option></select></label><label>Outcome<select value={verificationOutcome} onChange={e => setVerificationOutcome(e.target.value)}><option value="Approved">Approved</option><option value="Failed">Failed</option><option value="Inconclusive">Inconclusive</option><option value="NotVerified">Not verified</option></select></label><label>Verifier<input required value={verifier} onChange={e => setVerifier(e.target.value)} /></label>{verificationOutcome === 'Approved' && <label>Observed version<input required value={observedVersion} onChange={e => setObservedVersion(e.target.value)} /></label>}<label>Evidence ID<select required value={evidenceId} onChange={e => setEvidenceId(e.target.value)}><option value="">Choose evidence…</option>{selectedAttempt.evidence.map(item => <option key={item.id} value={item.id}>{item.label} · {item.id}</option>)}</select></label><button type="submit" disabled={busy || !evidenceId || (verificationOutcome === 'Approved' && selectedAttempt.declaredStatus !== 'Succeeded')}>Record verification result</button></form>
              </>}
            </section>
          </div>}
          {selectedRelease.status === 'Active' && <section className="deploy-rollback"><h3>Record rollback attempt</h3><p>Creates a new attempt; the source deployment and its history remain unchanged.</p><div className="deploy-form inline"><label>Source deployment<select value={rollbackSourceId} onChange={e => setRollbackSourceId(e.target.value)}><option value="">Choose source attempt…</option>{history.filter(x => x.releaseComponentId === currentAttemptComponent && x.environmentId === currentAttemptEnvironment && x.declaredStatus === 'Succeeded').map(x => <option key={x.id} value={x.id}>{x.artifactVersion ?? x.artifactHashSha256 ?? x.id} · {new Date(x.createdAtUtc).toLocaleString()}</option>)}</select></label><button disabled={busy || !rollbackSourceId || (!artifactVersion && !artifactHash && !artifactIdentifier)} type="button" onClick={() => void run(() => deploymentsApi.createAttempt({ releaseComponentId: currentAttemptComponent, environmentId: currentAttemptEnvironment, kind: 'Rollback', rollbackSourceDeploymentId: rollbackSourceId, ...artifactFields(), responsiblePerson: responsible || 'User', notes: 'Rollback target artifact entered by operator.', idempotencyKey: crypto.randomUUID() }), 'Rollback attempt recorded as Planned.')}>Create rollback attempt</button></div></section>}
          <div className="deploy-matrix-wrap"><h3>Component / environment matrix</h3><table className="deploy-matrix"><thead><tr><th>Component</th><th>Environment</th><th>Latest attempt</th><th>Last success declared</th><th>Last verified</th><th>Pending / confidence</th></tr></thead><tbody>{matrix.map(row => <tr key={`${row.releaseComponentId}-${row.environmentId}`}><td>{row.componentName}</td><td>{row.environmentName}</td><td>{row.latestAttemptStatus ? `${row.latestAttemptStatus} · ${short(row.latestAttemptId)} · ${row.latestAttemptVersion ?? short(row.latestAttemptHash)}` : 'No attempt'}</td><td>{row.lastSuccessfulDeclaredVersion ?? short(row.lastSuccessfulDeclaredHash)}</td><td>{row.lastVerifiedVersion ?? short(row.lastVerifiedHash)}{row.lastVerifiedAtUtc && <small>{new Date(row.lastVerifiedAtUtc).toLocaleString()}</small>}</td><td>{row.isDeploymentPending && <small className="uncertain">Deployment pending</small>}{row.isVerificationPending && <small className="uncertain">Verification pending</small>}<span className={row.isUncertain ? 'uncertain' : ''}>{confidenceLabel[row.confidence] ?? row.confidence}</span>{row.uncertaintyReason && <small>{row.uncertaintyReason}</small>}</td></tr>)}</tbody></table></div>
          <section className="deploy-compare"><h3>Compare environments</h3><div className="deploy-form inline"><label>Left environment<select aria-label="Left environment" value={compareLeft} onChange={e => setCompareLeft(e.target.value)}><option value="">Choose left environment…</option>{environments.map(x => <option key={x.id} value={x.id}>{x.name}</option>)}</select></label><label>Right environment<select aria-label="Right environment" value={compareRight} onChange={e => setCompareRight(e.target.value)}><option value="">Choose right environment…</option>{environments.map(x => <option key={x.id} value={x.id}>{x.name}</option>)}</select></label><button disabled={!compareLeft || !compareRight || compareLeft === compareRight} type="button" onClick={() => void deploymentsApi.compare(compareLeft, compareRight).then(setComparison).catch(reason => setError(message(reason)))}>Compare</button></div>{comparison && <div className="deploy-compare-result"><b>{comparison.leftEnvironment} ↔ {comparison.rightEnvironment}</b>{comparison.components.map(row => <div key={row.componentName}><span>{row.componentName}</span><span>{row.leftVersion ?? row.leftHash ?? 'No data'} <small>{confidenceLabel[row.leftConfidence]}</small></span><span>{row.comparison}</span><span>{row.rightVersion ?? row.rightHash ?? 'No data'} <small>{confidenceLabel[row.rightConfidence]}</small></span></div>)}</div>}</section>
          <div className="deploy-history"><h3>Immutable deployment history</h3>{history.map(item => <article key={item.id}><div><b>{item.componentName}</b> · {item.environmentName} · {item.kind} · {item.declaredStatus}<small>{new Date(item.createdAtUtc).toLocaleString()} · {item.responsiblePerson} · {item.artifactVersion ?? item.artifactHashSha256 ?? 'No artifact identity'}</small></div><div>{item.events.map(event => <small key={event.id}>{event.kind}: {event.declaredStatus ?? event.message}</small>)}{item.evidence.map(evidence => <small key={evidence.id}>Evidence: {evidence.label} — {evidence.value}</small>)}{item.verifications.map(verification => <small key={verification.id}>Verification: {verification.kind} / {verification.outcome} · evidence {verification.hasSufficientEvidence ? 'present' : 'missing'}</small>)}</div></article>)}</div>
        </section>}
      </div>
    </>}
    {error && <div className="deploy-toast error" role="alert">{error}</div>}{notice && <div className="deploy-toast" role="status">{notice}</div>}
  </div>
}

function short(value?: string | null) { return value ? `${value.slice(0, 12)}${value.length > 12 ? '…' : ''}` : '—' }
function message(error: unknown) { return error instanceof Error ? error.message : 'Deployment request failed.' }
