import { useCallback, useEffect, useMemo, useState, type FormEvent } from 'react'
import { inventoryApi, type Project, type Repository, type ScanJob, type ScanRoot } from './api'
import './inventory.css'

export function InventoryPage() {
  const [projects, setProjects] = useState<Project[]>([])
  const [roots, setRoots] = useState<ScanRoot[]>([])
  const [repositories, setRepositories] = useState<Repository[]>([])
  const [scan, setScan] = useState<ScanJob | null>(null)
  const [search, setSearch] = useState('')
  const [projectId, setProjectId] = useState('')
  const [technology, setTechnology] = useState('')
  const [status, setStatus] = useState('')
  const [rootPath, setRootPath] = useState('')
  const [maxDepth, setMaxDepth] = useState(6)
  const [maxDirectories, setMaxDirectories] = useState(5000)
  const [followLinks, setFollowLinks] = useState(false)
  const [projectName, setProjectName] = useState('')
  const [showRootForm, setShowRootForm] = useState(false)
  const [showProjectForm, setShowProjectForm] = useState(false)
  const [error, setError] = useState('')
  const [busy, setBusy] = useState(false)

  const reload = useCallback(async () => {
    const [nextProjects, nextRoots, nextRepositories] = await Promise.all([
      inventoryApi.projects(), inventoryApi.roots(), inventoryApi.repositories({ search, projectId, technology, status }),
    ])
    setProjects(nextProjects)
    setRoots(nextRoots)
    setRepositories(nextRepositories)
  }, [search, projectId, technology, status])

  const reportError = useCallback((reason: unknown) => setError(errorMessage(reason)), [])
  useEffect(() => {
    let active = true
    const timer = window.setTimeout(() => { void reload().catch(reason => { if (active) reportError(reason) }) }, 0)
    return () => { active = false; window.clearTimeout(timer) }
  }, [reload, reportError])

  useEffect(() => {
    if (!scan || !['queued', 'running'].includes(scan.status)) return
    const timer = window.setInterval(() => {
      void inventoryApi.scan(scan.id).then(setScan).then(() => reload()).catch((reason: unknown) => setError(errorMessage(reason)))
    }, 800)
    return () => window.clearInterval(timer)
  }, [scan, reload])

  const technologies = useMemo(() => [...new Set(repositories.flatMap(repository => repository.technologies))].sort(), [repositories])

  async function action(work: () => Promise<unknown>) {
    setBusy(true); setError('')
    try { await work(); await reload() } catch (reason) { setError(errorMessage(reason)) } finally { setBusy(false) }
  }

  async function addRoot(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    await action(async () => {
      const created = await inventoryApi.createRoot({ path: rootPath, maxDepth, maxDirectories, followLinks })
      setRootPath(''); setFollowLinks(false); setShowRootForm(false)
      const started = await inventoryApi.startScan(created.id); setScan(started)
    })
  }

  async function addProject(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    await action(async () => { await inventoryApi.createProject(projectName.trim()); setProjectName(''); setShowProjectForm(false) })
  }

  async function startScan(root: ScanRoot) {
    await action(async () => { setScan(await inventoryApi.startScan(root.id)) })
  }

  return (
    <section className="inventory-page">
      <div className="inventory-heading">
        <div><p className="eyebrow">LOCAL CATALOG</p><h1>Projects &amp; repositories</h1><p className="subtitle">Discover and organize repositories on this computer.</p></div>
        <div className="inventory-actions"><button className="secondary-button" onClick={() => setShowProjectForm(value => !value)}>＋ Project</button><button className="primary-button" onClick={() => setShowRootForm(value => !value)}>＋ Add scan folder</button></div>
      </div>

      {error && <div className="inventory-alert" role="alert">{error}<button aria-label="Dismiss" onClick={() => setError('')}>×</button></div>}

      {showProjectForm && <form className="inline-form project-form" onSubmit={addProject}><label>Project name<input autoFocus required maxLength={160} value={projectName} onChange={event => setProjectName(event.target.value)} placeholder="Payments portal" /></label><button type="submit" className="primary-button" disabled={busy}>Create project</button><button type="button" className="text-button" onClick={() => setShowProjectForm(false)}>Cancel</button></form>}

      {showRootForm && <form className="root-form" onSubmit={addRoot}>
        <div className="form-title"><div><p className="eyebrow">SCAN CONFIGURATION</p><h2>Add an authorized folder</h2></div><button type="button" className="icon-button" aria-label="Close form" onClick={() => setShowRootForm(false)}>×</button></div>
        <label>Absolute folder path<input autoFocus required value={rootPath} onChange={event => setRootPath(event.target.value)} placeholder="C:\Development\Projects" /></label>
        <div className="root-form-options"><label>Maximum depth<input type="number" min={1} max={20} value={maxDepth} onChange={event => setMaxDepth(parseBoundedInteger(event.target.value, 6, 1, 20))} /></label><label>Maximum folders<input type="number" min={1} max={50000} value={maxDirectories} onChange={event => setMaxDirectories(parseBoundedInteger(event.target.value, 5000, 1, 50000))} /></label><label className="check-label"><input type="checkbox" checked={followLinks} onChange={event => setFollowLinks(event.target.checked)} /> Follow links inside this root</label><button type="submit" className="primary-button" disabled={busy}>Save and scan</button></div>
        <p className="form-note">Links and junctions are skipped by default. Enabling this follows only targets inside the authorized root.</p>
      </form>}

      <div className="inventory-layout">
        <aside className="roots-panel">
          <div className="panel-title-row"><h2>Scan folders</h2><span className="count-pill">{roots.length}</span></div>
          {roots.length === 0 ? <p className="empty-copy">Add a folder to discover local Git repositories.</p> : <div className="root-list">{roots.map(root => <article className="root-card" key={root.id}>
            <div className="root-card-title"><span className={`root-dot ${root.isAccessible ? 'online' : 'offline'}`} /><strong>{root.name}</strong><button className="icon-button subtle" title="Remove scan folder" disabled={scan?.rootId === root.id && ['queued', 'running'].includes(scan.status)} onClick={() => void action(() => inventoryApi.deleteRoot(root.id))}>×</button></div>
            <p title={root.path}>{root.path}</p>
            <div className="root-card-meta"><span>Depth {root.maxDepth} · {root.maxDirectories} folders</span><span>{root.followLinks ? 'Links enabled' : 'Links skipped'}</span></div>
            <button className="scan-button" disabled={busy || (scan?.status === 'running' && scan.rootId === root.id)} onClick={() => void startScan(root)}>{scan?.rootId === root.id && ['queued', 'running'].includes(scan.status) ? 'Scanning…' : '↻ Scan now'}</button>
            {root.lastError && <p className="root-error">{root.lastError}</p>}
          </article>)}</div>}
          {scan && <div className={`scan-status ${scan.status}`}><div><strong>{scan.status === 'running' || scan.status === 'queued' ? 'Scan in progress' : `Scan ${scan.status}`}</strong><span>{scan.repositoriesFound} repositories found</span></div>{['queued', 'running'].includes(scan.status) && <button className="text-button" onClick={() => void action(async () => { await inventoryApi.cancelScan(scan.id); setScan(await inventoryApi.scan(scan.id)) })}>Cancel</button>}{scan.issues.length > 0 && <p>{scan.issues.length} folder(s) could not be fully inspected.</p>}</div>}
        </aside>

        <div className="repository-panel">
          <div className="repository-panel-heading"><div><h2>Repositories</h2><p>{repositories.length} repositories in this view</p></div><button className="icon-button refresh-button" title="Refresh inventory" onClick={() => void reload().catch(reason => setError(errorMessage(reason)))}>↻</button></div>
          <div className="repository-filters"><label className="search-box"><span>⌕</span><input aria-label="Search repositories" placeholder="Search name, path, remote…" value={search} onChange={event => setSearch(event.target.value)} /></label><select aria-label="Filter by project" value={projectId} onChange={event => setProjectId(event.target.value)}><option value="">All projects</option>{projects.map(project => <option key={project.id} value={project.id}>{project.name}</option>)}</select><select aria-label="Filter by technology" value={technology} onChange={event => setTechnology(event.target.value)}><option value="">All technologies</option>{technologies.map(item => <option key={item}>{item}</option>)}</select><select aria-label="Filter by status" value={status} onChange={event => setStatus(event.target.value)}><option value="">All states</option><option value="Clean">Clean</option><option value="Dirty">Changes</option><option value="Missing">Moved / missing</option></select></div>
          {repositories.length === 0 ? <div className="repository-empty"><span>⌕</span><strong>No repositories found</strong><p>Add a scan folder or change the current filters.</p></div> : <div className="repository-table-wrap"><table className="repository-table"><thead><tr><th>REPOSITORY</th><th>PROJECT</th><th>BRANCH</th><th>STATE</th><th>TECHNOLOGIES</th><th /></tr></thead><tbody>{repositories.map(repository => <tr key={repository.id}>
            <td><strong className="repo-name">{repository.path.split(/[\\/]/).filter(Boolean).at(-1)}</strong><span className="repo-path" title={repository.path}>{repository.path}</span>{repository.remotes?.length ? repository.remotes.map((remote, index) => <span className="repo-remote" title={`${remote.name}: ${remote.url}`} key={`${remote.name}-${index}`}>↗ {remote.name}: {remote.url}</span>) : repository.remoteUrl && <span className="repo-remote" title={repository.remoteUrl}>↗ {repository.remoteUrl}</span>}<span className="repo-commit">{repository.kind === 'Worktree' ? 'WORKTREE' : 'REPOSITORY'} · {repository.lastCommitSha?.slice(0, 8) ?? 'No commits'}{repository.lastCommitMessage ? ` · ${repository.lastCommitMessage}` : ''}</span></td>
            <td><select aria-label={`Project for ${repository.path}`} value={repository.projectId ?? ''} onChange={event => void action(() => inventoryApi.assign(repository.id, event.target.value || null))}><option value="">Unassigned</option>{projects.map(project => <option key={project.id} value={project.id}>{project.name}</option>)}</select></td>
            <td><code>{repository.currentBranch ?? 'Detached'}</code></td>
            <td><span className={`repo-status ${repository.status.toLowerCase()}`}>{repository.status === 'Dirty' ? 'Changes' : repository.status === 'Missing' ? 'Moved / missing' : repository.status}</span></td>
            <td><div className="technology-list">{repository.technologies.length ? repository.technologies.map(item => <span key={item}>{item}</span>) : <small>—</small>}</div></td>
            <td><button className="open-button" disabled={!repository.isAccessible} title="Open repository folder" onClick={() => void action(() => inventoryApi.open(repository.id))}>Open</button></td>
          </tr>)}</tbody></table></div>}
        </div>
      </div>
    </section>
  )
}

function errorMessage(error: unknown) { return error instanceof Error ? error.message : 'An unexpected error occurred.' }
function parseBoundedInteger(value: string, fallback: number, minimum: number, maximum: number) {
  const parsed = Number.parseInt(value, 10)
  return Number.isFinite(parsed) ? Math.min(maximum, Math.max(minimum, parsed)) : fallback
}
