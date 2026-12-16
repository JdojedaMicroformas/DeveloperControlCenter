import { useState, type FormEvent } from 'react'
import { useLanguage } from '../language'
import { useProjectContext } from '../projectContext'
import { Modal } from './Modal'

type QuickPauseModalProps = {
  open: boolean
  onClose: () => void
  onSaved: (message: string) => void
}

export function QuickPauseModal({ open, onClose, onSaved }: QuickPauseModalProps) {
  if (!open) return null
  return <QuickPauseDialog onClose={onClose} onSaved={onSaved} />
}

function QuickPauseDialog({
  onClose,
  onSaved,
}: {
  onClose: () => void
  onSaved: (message: string) => void
}) {
  const { t, locale } = useLanguage()
  const { projects, activeProjectId } = useProjectContext()

  const [projectId, setProjectId] = useState(() => activeProjectId || projects[0]?.id || '')
  const [title, setTitle] = useState('')
  const [notes, setNotes] = useState('')
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState('')

  async function handleSubmit(event: FormEvent) {
    event.preventDefault()
    if (!projectId || !notes.trim()) return

    setBusy(true)
    setError('')
    try {
      const sessionsRes = await fetch('/api/work-sessions?status=Open')
      if (!sessionsRes.ok) throw new Error(`Request failed (${sessionsRes.status})`)
      const openSessions = (await sessionsRes.json()) as { id: string; projectId: string }[]
      let sessionId = openSessions.find(s => s.projectId === projectId)?.id

      if (!sessionId) {
        const reposRes = await fetch(`/api/repositories?projectId=${encodeURIComponent(projectId)}`)
        const repos = reposRes.ok ? ((await reposRes.json()) as { id: string }[]) : []
        const projectName = projects.find(p => p.id === projectId)?.name ?? 'Project'
        const createRes = await fetch('/api/work-sessions', {
          method: 'POST',
          headers: { 'Content-Type': 'application/json' },
          body: JSON.stringify({
            projectId,
            title: `${projectName} · ${new Date().toLocaleDateString(locale)}`,
            repositoryIds: repos.map(r => r.id),
            idempotencyKey: crypto.randomUUID(),
          }),
        })
        if (!createRes.ok) {
          const detail = (await createRes.json().catch(() => null)) as { message?: string; title?: string } | null
          throw new Error(detail?.message ?? detail?.title ?? `Request failed (${createRes.status})`)
        }
        const created = (await createRes.json()) as { id: string }
        sessionId = created.id
      }

      const trimmedNotes = notes.trim()
      const checkpointTitle =
        title.trim() || `${t('Quick pause')} · ${new Date().toLocaleTimeString(locale, { hour: '2-digit', minute: '2-digit' })}`
      const summary = trimmedNotes.split(/\r?\n/)[0].slice(0, 280)

      const cpRes = await fetch(`/api/work-sessions/${sessionId}/checkpoints`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({
          idempotencyKey: crypto.randomUUID(),
          content: {
            formatVersion: 1,
            title: checkpointTitle,
            summary,
            contentMarkdown: trimmedNotes,
            decisions: [],
            pendingItems: [],
            evidence: [],
          },
        }),
      })
      if (!cpRes.ok) {
        const detail = (await cpRes.json().catch(() => null)) as { message?: string; title?: string } | null
        throw new Error(detail?.message ?? detail?.title ?? `Request failed (${cpRes.status})`)
      }

      onSaved(t('Quick pause saved to Codex session.'))
      onClose()
    } catch (reason) {
      setError(reason instanceof Error ? reason.message : t('Unexpected error'))
    } finally {
      setBusy(false)
    }
  }

  return (
    <Modal
      open
      eyebrow={t('PERSISTENT WORK MEMORY')}
      title={t('Quick pause')}
      description={t(
        'Save where you stopped before switching projects. Creates or reuses an open Codex session automatically.',
      )}
      closeLabel={t('Close dialog')}
      onClose={() => !busy && onClose()}
    >
      <form className="ui-modal-form" onSubmit={event => void handleSubmit(event)}>
        <label>
          {t('Project')}
          <select required value={projectId} onChange={event => setProjectId(event.target.value)}>
            <option value="">{t('Select project')}</option>
            {projects.map(project => (
              <option key={project.id} value={project.id}>
                {project.name}
              </option>
            ))}
          </select>
        </label>
        <label>
          {t('Short title (optional)')}
          <input
            maxLength={160}
            value={title}
            onChange={event => setTitle(event.target.value)}
            placeholder={t('End of day')}
          />
        </label>
        <label>
          {t('What did you finish and what is next?')}
          <textarea
            autoFocus
            required
            rows={4}
            maxLength={60000}
            value={notes}
            onChange={event => setNotes(event.target.value)}
            placeholder={t('e.g. Finished API validation; next: connect modal in frontend and test in QA')}
          />
        </label>
        {error && (
          <p role="alert" className="ui-modal-error">
            {error}
          </p>
        )}
        <div className="ui-modal-actions">
          <button type="button" className="secondary-button" disabled={busy} onClick={onClose}>
            {t('Cancel')}
          </button>
          <button type="submit" className="primary-button" disabled={busy || !projectId || !notes.trim()}>
            {t('Save checkpoint')}
          </button>
        </div>
      </form>
    </Modal>
  )
}
