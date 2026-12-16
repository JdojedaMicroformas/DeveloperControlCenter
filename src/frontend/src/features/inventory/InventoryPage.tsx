import { useLanguage } from '../../shared/language'
import { useProjectContext } from '../../shared/projectContext'
import { useCallback, useEffect, useMemo, useState, type FormEvent } from 'react'
import { Modal } from '../../shared/ui/Modal'
import { CloseIcon, RefreshIcon, SearchIcon } from '../../shared/ui/Icons'
import { inventoryApi, type Project, type Repository, type ScanJob, type ScanRoot } from './api'
import './inventory.css'

export function InventoryPage() {
  const { t } = useLanguage()
  const { activeProjectId, setActiveProjectId, refreshProjects } = useProjectContext()

  const [projects, setProjects] = useState<Project[]>([])
  const [roots, setRoots] = useState<ScanRoot[]>([])
  const [repositories, setRepositories] = useState<Repository[]>([])
  const [scan, setScan] = useState<ScanJob | null>(null)
  const [search, setSearch] = useState('')
  const projectId = activeProjectId
  const [technology, setTechnology] = useState('')
  const [status, setStatus] = useState('')
  const [rootPath, setRootPath] = useState('')
  const [maxDepth, setMaxDepth] = useState(6)
  const [maxDirectories, setMaxDirectories] = useState(5000)
  const [followLinks, setFollowLinks] = useState(false)
  const [editingProjectId, setEditingProjectId] = useState<string | null>(null)
  const [projectName, setProjectName] = useState('')
  const [projectDescription, setProjectDescription] = useState('')
  const [showRootForm, setShowRootForm] = useState(false)
  const [showProjectForm, setShowProjectForm] = useState(false)
  const [error, setError] = useState('')
  const [busy, setBusy] = useState(false)
  const [copiedKey, setCopiedKey] = useState('')

  async function copyText(key: string, value: string) {
    try {
      await navigator.clipboard.writeText(value)
      setCopiedKey(key)
      window.setTimeout(() => setCopiedKey(current => (current === key ? '' : current)), 1600)
    } catch {
      // Ignore clipboard failures.
    }
  }

  const reload = useCallback(async () => {
    const [nextProjects, nextRoots, nextRepositories] = await Promise.all([
      inventoryApi.projects(),
      inventoryApi.roots(),
      inventoryApi.repositories({ search, projectId, technology, status }),
    ])
    setProjects(nextProjects)
    setRoots(nextRoots)
    setRepositories(nextRepositories)
  }, [search, projectId, technology, status])

  const reportError = useCallback((reason: unknown) => setError(errorMessage(reason)), [])
  useEffect(() => {
    let active = true
    const timer = window.setTimeout(() => {
      void reload().catch(reason => {
        if (active) reportError(reason)
      })
    }, 0)
    return () => {
      active = false
      window.clearTimeout(timer)
    }
  }, [reload, reportError])

  useEffect(() => {
    if (!scan || !['queued', 'running'].includes(scan.status)) return
    const timer = window.setInterval(() => {
      void inventoryApi
        .scan(scan.id)
        .then(setScan)
        .then(() => reload())
        .catch((reason: unknown) => setError(errorMessage(reason)))
    }, 800)
    return () => window.clearInterval(timer)
  }, [scan, reload])

  const technologies = useMemo(
    () => [...new Set(repositories.flatMap(repository => repository.technologies))].sort(),
    [repositories],
  )

  async function action(work: () => Promise<unknown>) {
    setBusy(true)
    setError('')
    try {
      await work()
      await reload()
    } catch (reason) {
      setError(errorMessage(reason))
    } finally {
      setBusy(false)
    }
  }

  async function addRoot(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    await action(async () => {
      const created = await inventoryApi.createRoot({ path: rootPath, maxDepth, maxDirectories, followLinks })
      setRootPath('')
      setFollowLinks(false)
      setShowRootForm(false)
      const started = await inventoryApi.startScan(created.id)
      setScan(started)
    })
  }

  function openCreateProject() {
    setEditingProjectId(null)
    setProjectName('')
    setProjectDescription('')
    setShowProjectForm(true)
  }

  function openEditProject(project: Project) {
    setEditingProjectId(project.id)
    setProjectName(project.name)
    setProjectDescription(project.description ?? '')
    setShowProjectForm(true)
  }

  async function saveProject(event: FormEvent<HTMLFormElement>) {
    event.preventDefault()
    await action(async () => {
      const trimmedName = projectName.trim()
      const trimmedDescription = projectDescription.trim() || null
      if (editingProjectId) {
        await inventoryApi.updateProject(editingProjectId, trimmedName, trimmedDescription)
      } else {
        await inventoryApi.createProject(trimmedName, trimmedDescription)
      }
      setEditingProjectId(null)
      setProjectName('')
      setProjectDescription('')
      setShowProjectForm(false)
      await refreshProjects()
    })
  }

  async function startScan(root: ScanRoot) {
    await action(async () => {
      setScan(await inventoryApi.startScan(root.id))
    })
  }

  return (
    <section className="inventory-page">
      <div className="inventory-heading">
        <div>
          <p className="eyebrow">{t('LOCAL CATALOG')}</p>
          <h1>{t('Projects & repositories')}</h1>
          <p className="subtitle">{t('Discover and organize repositories on this computer.')}</p>
        </div>
        <div className="inventory-actions">
          <button type="button" className="secondary-button" onClick={openCreateProject}>
            {t('＋ Project')}
          </button>
          <button type="button" className="primary-button" onClick={() => setShowRootForm(true)}>
            {t('＋ Add scan folder')}
          </button>
        </div>
      </div>

      {error && (
        <div className="inventory-alert" role="alert">
          <span>{error}</span>
          <button type="button" aria-label={t('Dismiss')} onClick={() => setError('')}>
            <CloseIcon size={15} />
          </button>
        </div>
      )}

      <div className="inventory-layout">
        <div className="inventory-sidebar-stack">
          <aside className="roots-panel">
            <div className="panel-title-row">
              <h2>{t('PROJECTS')}</h2>
              <span className="count-pill">{projects.length}</span>
            </div>
            {projects.length === 0 ? (
              <p className="empty-copy">{t('No projects yet.')}</p>
            ) : (
              <div className="root-list">
                {projects.map(project => (
                  <article
                    className={`root-card project-item-card ${projectId === project.id ? 'active' : ''}`}
                    key={project.id}
                  >
                    <div className="root-card-title">
                      <button
                        type="button"
                        className="project-select-btn"
                        onClick={() => setActiveProjectId(projectId === project.id ? '' : project.id)}
                      >
                        <strong>{project.name}</strong>
                      </button>
                      <button
                        type="button"
                        className="repo-copy-btn"
                        onClick={() => openEditProject(project)}
                      >
                        {t('Edit')}
                      </button>
                    </div>
                    {project.description && <p className="project-desc">{project.description}</p>}
                    <div className="root-card-meta">
                      <span>
                        {project.repositoryCount} {t('repositories')}
                      </span>
                    </div>
                  </article>
                ))}
              </div>
            )}
          </aside>

          <aside className="roots-panel">
          <div className="panel-title-row">
            <h2>{t('Scan folders')}</h2>
            <span className="count-pill">{roots.length}</span>
          </div>
          {roots.length === 0 ? (
            <p className="empty-copy">{t('Add a folder to discover local Git repositories.')}</p>
          ) : (
            <div className="root-list">
              {roots.map(root => (
                <article className="root-card" key={root.id}>
                  <div className="root-card-title">
                    <span className={`root-dot ${root.isAccessible ? 'online' : 'offline'}`} />
                    <strong>{root.name}</strong>
                    <button
                      type="button"
                      className="icon-button subtle"
                      title={t('Remove scan folder')}
                      aria-label={t('Remove scan folder')}
                      disabled={scan?.rootId === root.id && ['queued', 'running'].includes(scan.status)}
                      onClick={() => void action(() => inventoryApi.deleteRoot(root.id))}
                    >
                      <CloseIcon size={14} />
                    </button>
                  </div>
                  <p title={root.path}>{root.path}</p>
                  <div className="root-card-meta">
                    <span>
                      {t('Depth')} {root.maxDepth} · {root.maxDirectories} {t('folders')}
                    </span>
                    <span>{root.followLinks ? t('Links enabled') : t('Links skipped')}</span>
                  </div>
                  <button
                    type="button"
                    className="scan-button"
                    disabled={busy || (scan?.status === 'running' && scan.rootId === root.id)}
                    onClick={() => void startScan(root)}
                  >
                    {scan?.rootId === root.id && ['queued', 'running'].includes(scan.status)
                      ? t('Scanning…')
                      : t('↻ Scan now')}
                  </button>
                  {root.lastError && <p className="root-error">{root.lastError}</p>}
                </article>
              ))}
            </div>
          )}
          {scan && (
            <div className={`scan-status ${scan.status}`}>
              <div>
                <strong>
                  {scan.status === 'running' || scan.status === 'queued'
                    ? t('Scan in progress')
                    : t('Scan {0}', t(scan.status))}
                </strong>
                <span>
                  {scan.repositoriesFound} {t('repositories found')}
                </span>
              </div>
              {['queued', 'running'].includes(scan.status) && (
                <button
                  type="button"
                  className="text-button"
                  onClick={() =>
                    void action(async () => {
                      await inventoryApi.cancelScan(scan.id)
                      setScan(await inventoryApi.scan(scan.id))
                    })
                  }
                >
                  {t('Cancel')}
                </button>
              )}
              {scan.issues.length > 0 && (
                <p>
                  {scan.issues.length} {t('folder(s) could not be fully inspected.')}
                </p>
              )}
            </div>
          )}
          </aside>
        </div>

        <div className="repository-panel">
          <div className="repository-panel-heading">
            <div>
              <h2>{t('Repositories')}</h2>
              <p>
                {repositories.length} {t('repositories in this view')}
              </p>
            </div>
            <button
              type="button"
              className="ui-icon-btn"
              title={t('Refresh inventory')}
              aria-label={t('Refresh inventory')}
              onClick={() => void reload().catch(reason => setError(errorMessage(reason)))}
            >
              <RefreshIcon size={15} />
            </button>
          </div>

          <div className="repository-filters">
            <label className="search-box">
              <SearchIcon size={15} />
              <input
                aria-label={t('Search repositories')}
                placeholder={t('Search name, path, remote…')}
                value={search}
                onChange={event => setSearch(event.target.value)}
              />
            </label>
            <select
              aria-label={t('Filter by project')}
              value={projectId}
              onChange={event => setActiveProjectId(event.target.value)}
            >
              <option value="">{t('All projects')}</option>
              {projects.map(project => (
                <option key={project.id} value={project.id}>
                  {project.name}
                </option>
              ))}
            </select>
            <select
              aria-label={t('Filter by technology')}
              value={technology}
              onChange={event => setTechnology(event.target.value)}
            >
              <option value="">{t('All technologies')}</option>
              {technologies.map(item => (
                <option key={item}>{item}</option>
              ))}
            </select>
            <select
              aria-label={t('Filter by status')}
              value={status}
              onChange={event => setStatus(event.target.value)}
            >
              <option value="">{t('All states')}</option>
              <option value="Clean">{t('Clean')}</option>
              <option value="Dirty">{t('Changes')}</option>
              <option value="Missing">{t('Moved / missing')}</option>
            </select>
          </div>

          {repositories.length === 0 ? (
            <div className="repository-empty">
              <SearchIcon size={28} />
              <strong>{t('No repositories found')}</strong>
              <p>{t('Add a scan folder or change the current filters.')}</p>
            </div>
          ) : (
            <div className="repository-table-wrap">
              <table className="repository-table">
                <thead>
                  <tr>
                    <th>{t('REPOSITORY')}</th>
                    <th>{t('PROJECT')}</th>
                    <th>{t('BRANCH')}</th>
                    <th>{t('STATE')}</th>
                    <th>{t('TECHNOLOGIES')}</th>
                    <th />
                  </tr>
                </thead>
                <tbody>
                  {repositories.map(repository => (
                    <tr key={repository.id}>
                      <td>
                        <strong className="repo-name">{repository.path.split(/[\\/]/).filter(Boolean).at(-1)}</strong>
                        <span className="repo-path" title={repository.path}>
                          {repository.path}
                        </span>
                        {repository.remotes?.length ? (
                          repository.remotes.map((remote, index) => (
                            <span
                              className="repo-remote"
                              title={`${remote.name}: ${remote.url}`}
                              key={`${remote.name}-${index}`}
                            >
                              ↗ {remote.name}: {remote.url}
                            </span>
                          ))
                        ) : repository.remoteUrl ? (
                          <span className="repo-remote" title={repository.remoteUrl}>
                            ↗ {repository.remoteUrl}
                          </span>
                        ) : (
                          <span className="repo-status dirty">{t('No remote backup')}</span>
                        )}
                        <span className="repo-commit">
                          {repository.kind === 'Worktree' ? 'WORKTREE' : t('REPOSITORY')} ·{' '}
                          {repository.lastCommitSha?.slice(0, 8) ?? t('No commits')}
                          {repository.lastCommitMessage ? ` · ${repository.lastCommitMessage}` : ''}
                        </span>
                      </td>
                      <td>
                        <select
                          aria-label={t('Project for {0}', repository.path)}
                          value={repository.projectId ?? ''}
                          onChange={event =>
                            void action(() => inventoryApi.assign(repository.id, event.target.value || null))
                          }
                        >
                          <option value="">{t('Unassigned')}</option>
                          {projects.map(project => (
                            <option key={project.id} value={project.id}>
                              {project.name}
                            </option>
                          ))}
                        </select>
                      </td>
                      <td>
                        <div className="repo-branch-cell">
                          <code>{repository.currentBranch ?? t('Detached')}</code>
                          {repository.currentBranch && (
                            <button
                              type="button"
                              className="repo-copy-btn"
                              title={t('Copy branch')}
                              onClick={() => void copyText(`branch-${repository.id}`, repository.currentBranch!)}
                            >
                              {copiedKey === `branch-${repository.id}` ? t('Copied') : t('Copy')}
                            </button>
                          )}
                        </div>
                      </td>
                      <td>
                        <span className={`repo-status ${repository.status.toLowerCase()}`}>
                          {repository.status === 'Dirty'
                            ? t('Changes')
                            : repository.status === 'Missing'
                              ? t('Moved / missing')
                              : t(repository.status)}
                        </span>
                      </td>
                      <td>
                        <div className="technology-list">
                          {repository.technologies.length ? (
                            repository.technologies.map(item => <span key={item}>{item}</span>)
                          ) : (
                            <small>—</small>
                          )}
                        </div>
                      </td>
                      <td>
                        <div className="repo-row-actions">
                          <button
                            type="button"
                            className="open-button"
                            title={t('Copy path')}
                            onClick={() => void copyText(`path-${repository.id}`, repository.path)}
                          >
                            {copiedKey === `path-${repository.id}` ? t('Copied') : t('Copy path')}
                          </button>
                          <button
                            type="button"
                            className="open-button"
                            disabled={!repository.isAccessible}
                            title={t('Open in VS Code')}
                            onClick={() => void action(() => inventoryApi.open(repository.id, 'vscode'))}
                          >
                            VS Code
                          </button>
                          <button
                            type="button"
                            className="open-button"
                            disabled={!repository.isAccessible}
                            title={t('Open in Terminal')}
                            onClick={() => void action(() => inventoryApi.open(repository.id, 'terminal'))}
                          >
                            Terminal
                          </button>
                          <button
                            type="button"
                            className="open-button"
                            disabled={!repository.isAccessible}
                            title={t('Open repository folder')}
                            onClick={() => void action(() => inventoryApi.open(repository.id, 'explorer'))}
                          >
                            {t('Open folder')}
                          </button>
                        </div>
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}
        </div>
      </div>

      <Modal
        open={showProjectForm}
        eyebrow={t('LOCAL CATALOG')}
        title={editingProjectId ? t('Edit project') : t('Create project')}
        closeLabel={t('Close dialog')}
        onClose={() => setShowProjectForm(false)}
      >
        <form className="ui-modal-form" onSubmit={saveProject}>
          <label>
            {t('Project name')}
            <input
              autoFocus
              required
              maxLength={160}
              value={projectName}
              onChange={event => setProjectName(event.target.value)}
              placeholder={t('Payments portal')}
            />
          </label>
          <label>
            {t('Description (optional)')}
            <textarea
              rows={3}
              maxLength={2000}
              value={projectDescription}
              onChange={event => setProjectDescription(event.target.value)}
              placeholder={t('Short summary, scope, or key environment notes…')}
            />
          </label>
          <div className="ui-modal-actions">
            <button type="button" className="secondary-button" onClick={() => setShowProjectForm(false)}>
              {t('Cancel')}
            </button>
            <button type="submit" className="primary-button" disabled={busy}>
              {editingProjectId ? t('Save changes') : t('Create project')}
            </button>
          </div>
        </form>
      </Modal>

      <Modal
        open={showRootForm}
        eyebrow={t('SCAN CONFIGURATION')}
        title={t('Add an authorized folder')}
        description={t('Links and junctions are skipped by default. Enabling this follows only targets inside the authorized root.')}
        closeLabel={t('Close dialog')}
        onClose={() => setShowRootForm(false)}
      >
        <form className="ui-modal-form" onSubmit={addRoot}>
          <label>
            {t('Absolute folder path')}
            <input
              autoFocus
              required
              value={rootPath}
              onChange={event => setRootPath(event.target.value)}
              placeholder="C:\Development\Projects"
            />
          </label>
          <div className="root-form-options">
            <label>
              {t('Maximum depth')}
              <input
                type="number"
                min={1}
                max={20}
                value={maxDepth}
                onChange={event => setMaxDepth(parseBoundedInteger(event.target.value, 6, 1, 20))}
              />
            </label>
            <label>
              {t('Maximum folders')}
              <input
                type="number"
                min={1}
                max={50000}
                value={maxDirectories}
                onChange={event => setMaxDirectories(parseBoundedInteger(event.target.value, 5000, 1, 50000))}
              />
            </label>
          </div>
          <label className="check-label">
            <input
              type="checkbox"
              checked={followLinks}
              onChange={event => setFollowLinks(event.target.checked)}
            />
            {t('Follow links inside this root')}
          </label>
          <div className="ui-modal-actions">
            <button type="button" className="secondary-button" onClick={() => setShowRootForm(false)}>
              {t('Cancel')}
            </button>
            <button type="submit" className="primary-button" disabled={busy}>
              {t('Save and scan')}
            </button>
          </div>
        </form>
      </Modal>
    </section>
  )
}

function errorMessage(error: unknown) {
  return error instanceof Error ? error.message : 'An unexpected error occurred.'
}

function parseBoundedInteger(value: string, fallback: number, minimum: number, maximum: number) {
  const parsed = Number.parseInt(value, 10)
  return Number.isFinite(parsed) ? Math.min(maximum, Math.max(minimum, parsed)) : fallback
}
