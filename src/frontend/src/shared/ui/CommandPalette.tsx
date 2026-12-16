import { useEffect, useMemo, useRef, useState } from 'react'
import { useLanguage } from '../language'
import { useTheme } from '../theme'
import { useProjectContext } from '../projectContext'
import { SearchIcon } from './Icons'

export type PaletteSection =
  | 'overview'
  | 'alerts'
  | 'inventory'
  | 'sessions'
  | 'jira'
  | 'github'
  | 'deployments'
  | 'sql-scripts'

type PaletteItem = {
  id: string
  group: string
  title: string
  subtitle?: string
  keywords?: string
  onSelect: () => void
}

type CommandPaletteProps = {
  open: boolean
  onClose: () => void
  onNavigate: (section: PaletteSection) => void
  onQuickPause?: () => void
}

type CatalogSnapshot = {
  projects: { id: string; name: string }[]
  repositories: { id: string; path: string; currentBranch?: string | null }[]
  sessions: { id: string; title: string; projectNameSnapshot: string; status: string }[]
  alerts: { id: string; title: string; severity: string; state: string }[]
}

const emptySnapshot: CatalogSnapshot = {
  projects: [],
  repositories: [],
  sessions: [],
  alerts: [],
}

export function CommandPalette({ open, onClose, onNavigate, onQuickPause }: CommandPaletteProps) {
  if (!open) return null
  return <CommandPaletteDialog onClose={onClose} onNavigate={onNavigate} onQuickPause={onQuickPause} />
}

function CommandPaletteDialog({
  onClose,
  onNavigate,
  onQuickPause,
}: {
  onClose: () => void
  onNavigate: (section: PaletteSection) => void
  onQuickPause?: () => void
}) {
  const { t, language, setLanguage } = useLanguage()
  const { theme, toggleTheme } = useTheme()
  const { setActiveProjectId } = useProjectContext()

  const [query, setQuery] = useState('')
  const [activeIndex, setActiveIndex] = useState(0)
  const [snapshot, setSnapshot] = useState<CatalogSnapshot>(emptySnapshot)
  const inputRef = useRef<HTMLInputElement>(null)

  useEffect(() => {
    const focusTimer = window.setTimeout(() => inputRef.current?.focus(), 0)

    const controller = new AbortController()
    const fetchJson = async <T,>(url: string, fallback: T): Promise<T> => {
      try {
        const response = await fetch(url, { signal: controller.signal })
        if (!response.ok) return fallback
        return (await response.json()) as T
      } catch {
        return fallback
      }
    }

    void Promise.all([
      fetchJson<CatalogSnapshot['projects']>('/api/projects', []),
      fetchJson<CatalogSnapshot['repositories']>('/api/repositories', []),
      fetchJson<CatalogSnapshot['sessions']>('/api/work-sessions?status=Open', []),
      fetchJson<{ items?: CatalogSnapshot['alerts'] }>('/api/alerts?page=1&pageSize=20', {}),
    ]).then(([projects, repositories, sessions, alertPage]) => {
      if (controller.signal.aborted) return
      setSnapshot({
        projects,
        repositories: repositories.slice(0, 40),
        sessions: sessions.slice(0, 15),
        alerts: (alertPage.items ?? []).filter(a => a.state !== 'Resolved').slice(0, 15),
      })
    })

    return () => {
      window.clearTimeout(focusTimer)
      controller.abort()
    }
  }, [])

  const items = useMemo<PaletteItem[]>(() => {
    const go = (section: PaletteSection) => () => {
      onNavigate(section)
      onClose()
    }

    const navItems: PaletteItem[] = [
      { id: 'nav-overview', group: t('Navigation'), title: t('Dashboard'), subtitle: t('Overview'), onSelect: go('overview') },
      { id: 'nav-alerts', group: t('Navigation'), title: t('Alerts'), subtitle: t('Alert inbox'), onSelect: go('alerts') },
      { id: 'nav-inventory', group: t('Navigation'), title: t('Projects & repositories'), subtitle: t('LOCAL CATALOG'), onSelect: go('inventory') },
      { id: 'nav-sessions', group: t('Navigation'), title: t('Codex sessions'), subtitle: t('PERSISTENT WORK MEMORY'), onSelect: go('sessions') },
      { id: 'nav-jira', group: t('Navigation'), title: t('Jira tasks'), subtitle: 'Atlassian Cloud', onSelect: go('jira') },
      { id: 'nav-github', group: t('Navigation'), title: 'GitHub', subtitle: 'GitHub App', onSelect: go('github') },
      { id: 'nav-deployments', group: t('Navigation'), title: t('Deployments'), subtitle: t('Releases & Matrix'), onSelect: go('deployments') },
      { id: 'nav-sql', group: t('Navigation'), title: t('SQL scripts'), subtitle: t('Script catalog'), onSelect: go('sql-scripts') },
    ]

    const actionItems: PaletteItem[] = [
      ...(onQuickPause
        ? [
            {
              id: 'act-quick-pause',
              group: t('Quick actions'),
              title: t('Quick pause'),
              subtitle: t('Codex sessions'),
              keywords: 'pause pausa checkpoint handoff contexto',
              onSelect: () => {
                onClose()
                onQuickPause()
              },
            },
          ]
        : []),
      {
        id: 'act-theme',
        group: t('Quick actions'),
        title: theme === 'dark' ? t('Switch to light mode') : t('Switch to dark mode'),
        keywords: 'theme dark light modo oscuro claro',
        onSelect: () => {
          toggleTheme()
          onClose()
        },
      },
      {
        id: 'act-lang',
        group: t('Quick actions'),
        title: `${t('Switch language')}: ${language === 'es' ? 'English' : 'Español'}`,
        keywords: 'language idioma english español',
        onSelect: () => {
          setLanguage(language === 'es' ? 'en' : 'es')
          onClose()
        },
      },
    ]

    const projectItems: PaletteItem[] = snapshot.projects.map(project => ({
      id: `proj-${project.id}`,
      group: t('PROJECTS'),
      title: project.name,
      subtitle: t('Dashboard'),
      onSelect: () => {
        setActiveProjectId(project.id)
        onNavigate('overview')
        onClose()
      },
    }))

    const repoItems: PaletteItem[] = snapshot.repositories.map(repo => {
      const name = repo.path.split(/[\\/]/).filter(Boolean).at(-1) ?? repo.path
      return {
        id: `repo-${repo.id}`,
        group: t('Repositories'),
        title: name,
        subtitle: `${repo.currentBranch ? `${repo.currentBranch} · ` : ''}${repo.path}`,
        keywords: repo.path,
        onSelect: go('inventory'),
      }
    })

    const sessionItems: PaletteItem[] = snapshot.sessions.map(session => ({
      id: `sess-${session.id}`,
      group: t('Codex sessions'),
      title: session.title,
      subtitle: `${session.projectNameSnapshot} · ${t(session.status)}`,
      onSelect: go('sessions'),
    }))

    const alertItems: PaletteItem[] = snapshot.alerts.map(alert => ({
      id: `alert-${alert.id}`,
      group: t('Active alerts'),
      title: alert.title,
      subtitle: `${t(alert.severity)} · ${t(alert.state)}`,
      onSelect: go('alerts'),
    }))

    return [...navItems, ...actionItems, ...projectItems, ...repoItems, ...sessionItems, ...alertItems]
  }, [t, theme, language, toggleTheme, setLanguage, setActiveProjectId, snapshot, onNavigate, onClose, onQuickPause])

  const filtered = useMemo(() => {
    const q = query.trim().toLowerCase()
    if (!q) return items.slice(0, 14)
    return items
      .filter(item =>
        `${item.title} ${item.subtitle ?? ''} ${item.group} ${item.keywords ?? ''}`.toLowerCase().includes(q),
      )
      .slice(0, 20)
  }, [items, query])

  const boundedIndex = filtered.length === 0 ? 0 : Math.min(activeIndex, filtered.length - 1)

  return (
    <div
      className="ui-modal-backdrop palette-backdrop"
      role="presentation"
      onMouseDown={event => {
        if (event.target === event.currentTarget) onClose()
      }}
    >
      <div
        className="palette-dialog"
        role="dialog"
        aria-modal="true"
        aria-label={t('Quick jump…')}
        onKeyDown={event => {
          if (event.key === 'Escape') {
            event.preventDefault()
            onClose()
          } else if (event.key === 'ArrowDown') {
            event.preventDefault()
            setActiveIndex(current => (filtered.length ? (current + 1) % filtered.length : 0))
          } else if (event.key === 'ArrowUp') {
            event.preventDefault()
            setActiveIndex(current => (filtered.length ? (current - 1 + filtered.length) % filtered.length : 0))
          } else if (event.key === 'Enter' && filtered[boundedIndex]) {
            event.preventDefault()
            filtered[boundedIndex].onSelect()
          }
        }}
      >
        <div className="palette-input-row">
          <SearchIcon size={17} />
          <input
            ref={inputRef}
            value={query}
            onChange={event => {
              setQuery(event.target.value)
              setActiveIndex(0)
            }}
            placeholder={t('Search sections, projects, repositories, sessions, alerts…')}
          />
          <kbd className="palette-kbd">Esc</kbd>
        </div>

        <div className="palette-list" role="listbox">
          {filtered.length === 0 ? (
            <div className="palette-empty">{t('No results found.')}</div>
          ) : (
            filtered.map((item, index) => (
              <button
                type="button"
                role="option"
                aria-selected={index === boundedIndex}
                key={item.id}
                className={`palette-item ${index === boundedIndex ? 'active' : ''}`}
                onMouseEnter={() => setActiveIndex(index)}
                onClick={item.onSelect}
              >
                <span className="palette-item-main">
                  <strong>{item.title}</strong>
                  {item.subtitle && <small>{item.subtitle}</small>}
                </span>
                <span className="palette-item-group">{item.group}</span>
              </button>
            ))
          )}
        </div>

        <div className="palette-footer">
          <span>{t('Press ↑↓ to navigate, Enter to open, Esc to close')}</span>
        </div>
      </div>
    </div>
  )
}
