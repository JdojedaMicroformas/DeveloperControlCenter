import { useLanguage } from '../../shared/language'
import { useProjectContext } from '../../shared/projectContext'
import { useCallback, useEffect, useMemo, useState, type FormEvent } from 'react'
import { Modal } from '../../shared/ui/Modal'
import { HistoryIcon } from '../../shared/ui/Icons'
import { SafeMarkdown } from '../../shared/ui/SafeMarkdown'
import { workApi, type CheckpointContent, type Project, type Repository, type Session } from './api'
import './work-sessions.css'

const emptyContent = (): CheckpointContent => ({
  formatVersion: 1,
  title: '',
  summary: '',
  contentMarkdown: '',
  decisions: [],
  pendingItems: [],
  evidence: [],
})

export function WorkSessionsPage() {
  const { t, locale } = useLanguage()
  const { activeProjectId } = useProjectContext()

  const [sessions, setSessions] = useState<Session[]>([])
  const [projects, setProjects] = useState<Project[]>([])
  const [repos, setRepos] = useState<Repository[]>([])
  const [selected, setSelected] = useState<any>(null)
  const [search, setSearch] = useState('')
  const [status, setStatus] = useState('')
  const [title, setTitle] = useState('')
  const [projectId, setProjectId] = useState('')
  const [repositoryIds, setRepositoryIds] = useState<string[]>([])
  const [showCreateModal, setShowCreateModal] = useState(false)
  const [content, setContent] = useState<CheckpointContent>(emptyContent)
  const [error, setError] = useState('')
  const [copied, setCopied] = useState(false)
  const [busy, setBusy] = useState(false)
  const [decisionsText, setDecisionsText] = useState('')
  const [pendingText, setPendingText] = useState('')
  const [editingCheckpointId, setEditingCheckpointId] = useState<string | undefined>()

  const reload = useCallback(async () => {
    const [s, p, r] = await Promise.all([
      workApi.sessions(search, status),
      workApi.projects(),
      workApi.repositories(),
    ])
    setSessions(s)
    setProjects(p)
    setRepos(r)
  }, [search, status])

  useEffect(() => {
    const timer = window.setTimeout(() => {
      void reload().catch(e => setError(e instanceof Error ? e.message : 'Unexpected error'))
    }, 0)
    return () => window.clearTimeout(timer)
  }, [reload])

  async function act(fn: () => Promise<unknown>) {
    setBusy(true)
    setError('')
    try {
      await fn()
      await reload()
      if (selected) setSelected(await workApi.detail(selected.id))
    } catch (e) {
      setError(e instanceof Error ? e.message : t('Unexpected error'))
    } finally {
      setBusy(false)
    }
  }

  async function create(event: FormEvent) {
    event.preventDefault()
    await act(async () => {
      await workApi.create({ projectId: effectiveCreateProjectId, title, repositoryIds, idempotencyKey: crypto.randomUUID() })
      setTitle('')
      setRepositoryIds([])
      setShowCreateModal(false)
    })
  }

  async function saveCheckpoint(event: FormEvent) {
    event.preventDefault()
    if (!selected) return
    await act(async () => {
      const structured = {
        ...content,
        decisions: parseStructuredLines(decisionsText).map(item => ({
          title: item.title,
          description: item.description,
          rationale: null,
        })),
        pendingItems: parseStructuredLines(pendingText).map(item => ({
          title: item.title,
          description: item.description,
          status: item.blocked ? 'Blocked' : 'Open',
          priority: item.blocked ? 'High' : 'Normal',
        })),
      }
      await workApi.checkpoint(selected.id, structured, editingCheckpointId)
      setContent(emptyContent())
      setDecisionsText('')
      setPendingText('')
      setEditingCheckpointId(undefined)
      setSelected(await workApi.detail(selected.id))
    })
  }

  async function copyContext() {
    if (!selected) return
    try {
      await navigator.clipboard.writeText(await workApi.context(selected.id))
      setCopied(true)
      window.setTimeout(() => setCopied(false), 2200)
    } catch (e) {
      setError(e instanceof Error ? e.message : t('Could not copy context'))
    }
  }

  const visibleSessions = useMemo(
    () => (activeProjectId ? sessions.filter(s => s.projectId === activeProjectId) : sessions),
    [sessions, activeProjectId],
  )
  const effectiveCreateProjectId = projectId || activeProjectId
  const projectRepos = repos.filter(r => r.projectId === effectiveCreateProjectId)
  const selectedRepositoryIds = useMemo(() => new Set(repositoryIds), [repositoryIds])

  return (
    <section className="work-page">
      <div className="work-heading">
        <div>
          <p className="eyebrow">{t('PERSISTENT WORK MEMORY')}</p>
          <h1>{t('Codex sessions')}</h1>
          <p className="subtitle">{t('Save project context, decisions, and next steps between work sessions.')}</p>
        </div>
        <button type="button" className="primary-button" onClick={() => setShowCreateModal(true)}>
          ＋ {t('New session')}
        </button>
      </div>

      {error && (
        <div role="alert" className="work-error">
          {error}
        </div>
      )}

      <div className="work-layout">
        <div className="work-list-column">
          <div className="session-search">
            <input
              aria-label={t('Search sessions')}
              placeholder={t('Search saved context…')}
              value={search}
              onChange={e => setSearch(e.target.value)}
            />
            <select
              aria-label={t('Filter by session status')}
              value={status}
              onChange={e => setStatus(e.target.value)}
            >
              <option value="">{t('All statuses')}</option>
              <option value="Open">{t('Open')}</option>
              <option value="Closed">{t('Closed')}</option>
              <option value="Abandoned">{t('Abandoned')}</option>
            </select>
          </div>

          <div className="session-cards">
            {visibleSessions.map(s => (
              <button
                type="button"
                className={`session-card ${selected?.id === s.id ? 'selected' : ''}`}
                key={s.id}
                onClick={() =>
                  void workApi
                    .detail(s.id)
                    .then(detail => {
                      setSelected(detail)
                      setEditingCheckpointId(undefined)
                    })
                    .catch(e => setError(e instanceof Error ? e.message : t('Unexpected error')))
                }
              >
                <span className={`session-status ${s.status.toLowerCase()}`}>{t(s.status)}</span>
                <strong>{s.title}</strong>
                <small>
                  {s.projectNameSnapshot} · {new Date(s.startedAtUtc).toLocaleDateString(locale)}
                </small>
                <small>
                  {s.repositoryCount} {t('repositories ·')} {s.checkpointCount} {t('checkpoints')}
                </small>
              </button>
            ))}
            {visibleSessions.length === 0 && <p className="empty-copy">{t('No sessions match this search.')}</p>}
          </div>
        </div>

        <div className="session-detail">
          {!selected ? (
            <div className="detail-empty">
              <HistoryIcon size={32} />
              <h2>{t('Choose a session')}</h2>
              <p>{t('Saved work context and checkpoints appear here.')}</p>
            </div>
          ) : (
            <>
              <div className="detail-title">
                <div>
                  <span className={`session-status ${selected.status.toLowerCase()}`}>{t(selected.status)}</span>
                  <h2>{selected.title}</h2>
                  <p>
                    {selected.projectNameSnapshot} {t('· Started')} {new Date(selected.startedAtUtc).toLocaleString(locale)}
                  </p>
                </div>
                <div className="detail-actions">
                  <button type="button" className="secondary-button" onClick={() => void copyContext()}>
                    {copied ? t('Copied to clipboard') : t('Copy Codex context')}
                  </button>
                  {selected.status !== 'Open' ? (
                    <button
                      type="button"
                      className="secondary-button"
                      onClick={() => void act(() => workApi.transition(selected.id, 'resume'))}
                    >
                      {t('Resume')}
                    </button>
                  ) : (
                    <>
                      <button
                        type="button"
                        className="secondary-button"
                        onClick={() => void act(() => workApi.transition(selected.id, 'close'))}
                      >
                        {t('Close')}
                      </button>
                      <button
                        type="button"
                        className="text-button"
                        onClick={() => void act(() => workApi.transition(selected.id, 'abandon'))}
                      >
                        {t('Abandon')}
                      </button>
                    </>
                  )}
                </div>
              </div>

              <div className="detail-repos">
                <strong>{t('Repositories')}</strong>
                {selected.repositories.map((r: any) => (
                  <span key={r.repositoryId}>{r.path}</span>
                ))}
              </div>

              <h3>{t('Checkpoints')}</h3>
              {selected.checkpoints.length === 0 ? (
                <p className="empty-copy">{t('No checkpoints yet. Save the current state below.')}</p>
              ) : (
                <div className="checkpoint-list">
                  {selected.checkpoints.map((cp: any) => {
                    const rev = cp.revisions.at(-1)
                    return (
                      <article className="checkpoint-card" key={cp.id}>
                        <header>
                          <span>
                            {t('Checkpoint {0}', cp.sequence)} {t('· revision')} {rev.revision}
                          </span>
                          <strong>{rev.title}</strong>
                          <small>{new Date(rev.createdAtUtc).toLocaleString(locale)}</small>
                        </header>
                        <p>{rev.summary}</p>
                        <SafeMarkdown content={rev.contentMarkdown} />
                        {rev.decisions.length > 0 && (
                          <div>
                            <h4>{t('Decisions')}</h4>
                            {rev.decisions.map((d: any) => (
                              <p key={d.title}>
                                <b>{d.title}</b> — {d.description}
                              </p>
                            ))}
                          </div>
                        )}
                        {rev.pendingItems.length > 0 && (
                          <div>
                            <h4>{t('Pending and blockers')}</h4>
                            {rev.pendingItems.map((item: any) => (
                              <p key={item.title}>
                                <span className={`session-status ${item.status.toLowerCase()}`}>{t(item.status)}</span>{' '}
                                {item.title} — {item.description}
                              </p>
                            ))}
                          </div>
                        )}
                        {rev.evidence.length > 0 && (
                          <div>
                            <h4>{t('Evidence')}</h4>
                            {rev.evidence.map((item: any) => (
                              <p key={item.id}>
                                {item.label} — {item.relativePath ?? item.value}
                              </p>
                            ))}
                          </div>
                        )}
                        {selected.status === 'Open' && (
                          <button
                            type="button"
                            className="text-button"
                            onClick={() => {
                              setEditingCheckpointId(cp.id)
                              setContent({
                                ...content,
                                title: rev.title,
                                summary: rev.summary,
                                contentMarkdown: rev.contentMarkdown,
                              })
                              setDecisionsText(rev.decisions.map((d: any) => `${d.title}: ${d.description}`).join('\n'))
                              setPendingText(
                                rev.pendingItems
                                  .map(
                                    (item: any) =>
                                      `${item.status === 'Blocked' ? '[blocked] ' : ''}${item.title}: ${item.description}`,
                                  )
                                  .join('\n'),
                              )
                            }}
                          >
                            {t('Correct checkpoint')}
                          </button>
                        )}
                      </article>
                    )
                  })}
                </div>
              )}

              {selected.status === 'Open' && (
                <form className="checkpoint-form" onSubmit={saveCheckpoint}>
                  <div className="checkpoint-form-head">
                    <h3>{editingCheckpointId ? t('Add checkpoint correction') : t('Save checkpoint')}</h3>
                    {!editingCheckpointId && (
                      <div className="checkpoint-templates">
                        <span>{t('Quick templates')}:</span>
                        <button
                          type="button"
                          className="text-button"
                          onClick={() =>
                            setContent(current => ({
                              ...current,
                              title: current.title || t('End of day'),
                              contentMarkdown: '## Completed\n- [x] \n\n## In progress\n- [ ] \n\n## Next steps\n- [ ] ',
                            }))
                          }
                        >
                          {t('End of day')}
                        </button>
                        <button
                          type="button"
                          className="text-button"
                          onClick={() =>
                            setContent(current => ({
                              ...current,
                              title: current.title || t('Before refactor'),
                              contentMarkdown: '## Baseline state\n- \n\n## Planned changes\n- [ ] \n\n## Rollback notes\n- ',
                            }))
                          }
                        >
                          {t('Before refactor')}
                        </button>
                        <button
                          type="button"
                          className="text-button"
                          onClick={() =>
                            setContent(current => ({
                              ...current,
                              title: current.title || t('Investigation'),
                              contentMarkdown: '## Hypothesis\n- \n\n## Findings\n- \n\n## Open questions\n- [ ] ',
                            }))
                          }
                        >
                          {t('Investigation')}
                        </button>
                      </div>
                    )}
                  </div>
                  <label>
                    {t('Checkpoint title')}
                    <input
                      required
                      maxLength={160}
                      value={content.title}
                      onChange={e => setContent({ ...content, title: e.target.value })}
                    />
                  </label>
                  <label>
                    {t('Summary')}
                    <textarea
                      required
                      maxLength={4000}
                      rows={2}
                      value={content.summary}
                      onChange={e => setContent({ ...content, summary: e.target.value })}
                    />
                  </label>
                  <label>
                    {t('Markdown notes')}
                    <textarea
                      required
                      rows={7}
                      maxLength={60000}
                      value={content.contentMarkdown}
                      onChange={e => setContent({ ...content, contentMarkdown: e.target.value })}
                      placeholder={t('## Progress\n- ...\n\n## Next steps\n- ...')}
                    />
                  </label>
                  <label>
                    {t('Decisions, one per line as title: details')}
                    <textarea
                      rows={3}
                      value={decisionsText}
                      onChange={e => setDecisionsText(e.target.value)}
                      placeholder={t('Keep local storage: no external sync')}
                    />
                  </label>
                  <label>
                    {t('Pending items and blockers, one per line as title: details')}
                    <textarea
                      rows={3}
                      value={pendingText}
                      onChange={e => setPendingText(e.target.value)}
                      placeholder={t('[blocked] Need access: waiting for approval')}
                    />
                  </label>
                  <p className="form-note">
                    {t(
                      'HTML is removed, content is displayed as plain text, and secrets are rejected. Prefix pending items with [blocked] to mark blockers.',
                    )}
                  </p>
                  <button type="submit" className="primary-button" disabled={busy}>
                    {editingCheckpointId ? t('Save new revision') : t('Save immutable checkpoint')}
                  </button>
                </form>
              )}
            </>
          )}
        </div>
      </div>

      <Modal
        open={showCreateModal}
        eyebrow={t('PERSISTENT WORK MEMORY')}
        title={t('Start a session')}
        closeLabel={t('Close dialog')}
        onClose={() => setShowCreateModal(false)}
      >
        <form className="ui-modal-form" onSubmit={create}>
          <label>
            {t('Project')}
            <select
              required
              value={effectiveCreateProjectId}
              onChange={e => {
                setProjectId(e.target.value)
                setRepositoryIds([])
              }}
            >
              <option value="">{t('Select project')}</option>
              {projects.map(p => (
                <option key={p.id} value={p.id}>
                  {p.name}
                </option>
              ))}
            </select>
          </label>
          <label>
            {t('Session title')}
            <input
              required
              maxLength={160}
              value={title}
              onChange={e => setTitle(e.target.value)}
              placeholder={t('Implement account settings')}
            />
          </label>
          <fieldset className="work-modal-repos">
            <legend>{t('Repositories')}</legend>
            {projectRepos.length ? (
              projectRepos.map(r => (
                <label className="repo-check" key={r.id}>
                  <input
                    type="checkbox"
                    checked={selectedRepositoryIds.has(r.id)}
                    onChange={e =>
                      setRepositoryIds(
                        e.target.checked ? [...repositoryIds, r.id] : repositoryIds.filter(id => id !== r.id),
                      )
                    }
                  />
                  {r.path.split(/[\\/]/).filter(Boolean).at(-1)} <small>{r.path}</small>
                </label>
              ))
            ) : (
              <small>{t('Choose a project with inventoried repositories.')}</small>
            )}
          </fieldset>
          <div className="ui-modal-actions">
            <button type="button" className="secondary-button" onClick={() => setShowCreateModal(false)}>
              {t('Cancel')}
            </button>
            <button type="submit" className="primary-button" disabled={busy || !effectiveCreateProjectId}>
              {t('Start session')}
            </button>
          </div>
        </form>
      </Modal>
    </section>
  )
}

function parseStructuredLines(value: string) {
  return value
    .split(/\r?\n/)
    .map(line => line.trim())
    .filter(Boolean)
    .map(line => {
      const blocked = /^\[blocked\]\s*/i.test(line)
      const clean = line.replace(/^\[blocked\]\s*/i, '')
      const separator = clean.indexOf(':')
      return {
        title: separator < 0 ? clean : clean.slice(0, separator),
        description: separator < 0 ? '' : clean.slice(separator + 1).trim(),
        blocked,
      }
    })
}
