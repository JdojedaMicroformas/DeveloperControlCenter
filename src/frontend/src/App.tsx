import { useEffect, useState, type ComponentType } from 'react'
import { useLanguage } from './shared/language'
import { useTheme } from './shared/theme'
import { useProjectContext } from './shared/projectContext'
import {
  BellIcon,
  CheckSquareIcon,
  ChevronRightIcon,
  DashboardIcon,
  DatabaseIcon,
  FolderGitIcon,
  GitBranchIcon,
  GlobeIcon,
  HelpIcon,
  HistoryIcon,
  MoonIcon,
  PanelLeftIcon,
  RocketIcon,
  SearchIcon,
  ShieldIcon,
  SunIcon,
} from './shared/ui/Icons'
import { CommandPalette, type PaletteSection } from './shared/ui/CommandPalette'
import { HelpModal } from './shared/ui/HelpModal'
import { QuickPauseModal } from './shared/ui/QuickPauseModal'
import { InventoryPage } from './features/inventory/InventoryPage'
import { WorkSessionsPage } from './features/work-sessions/WorkSessionsPage'
import { JiraPage } from './features/jira/JiraPage'
import { GitHubPage } from './features/github/GitHubPage'
import { DeploymentsPage } from './features/deployments/DeploymentsPage'
import { SqlScriptsPage } from './features/sql-scripts/SqlScriptsPage'
import { AlertsDashboardPage } from './features/alerts/AlertsDashboardPage'
import './App.css'

type Section = PaletteSection

type NavItem = {
  section: Section
  label: string
  icon: ComponentType<{ size?: number }>
}

type NavGroup = {
  id: string
  label: string
  items: NavItem[]
}

const navigationGroups: NavGroup[] = [
  {
    id: 'overview',
    label: 'OVERVIEW',
    items: [
      { section: 'overview', label: 'Dashboard', icon: DashboardIcon },
      { section: 'alerts', label: 'Alerts', icon: BellIcon },
    ],
  },
  {
    id: 'workspace',
    label: 'WORKSPACE',
    items: [
      { section: 'inventory', label: 'Projects & repositories', icon: FolderGitIcon },
      { section: 'sessions', label: 'Codex sessions', icon: HistoryIcon },
    ],
  },
  {
    id: 'integrations',
    label: 'INTEGRATIONS',
    items: [
      { section: 'jira', label: 'Jira tasks', icon: CheckSquareIcon },
      { section: 'github', label: 'GitHub', icon: GitBranchIcon },
    ],
  },
  {
    id: 'delivery',
    label: 'DELIVERY',
    items: [
      { section: 'deployments', label: 'Deployments', icon: RocketIcon },
      { section: 'sql-scripts', label: 'SQL scripts', icon: DatabaseIcon },
    ],
  },
]

const allNavItems = navigationGroups.flatMap(group => group.items)
const validSections = new Set<Section>(allNavItems.map(item => item.section))
const sidebarStorageKey = 'dcc.sidebar.collapsed'

function sectionFromHash(): Section {
  const hash = window.location.hash.replace(/^#\/?/, '') as Section
  return validSections.has(hash) ? hash : 'overview'
}

function initialSidebarCollapsed(): boolean {
  try {
    return localStorage.getItem(sidebarStorageKey) === 'true'
  } catch {
    return false
  }
}

function App() {
  const { t, language, setLanguage } = useLanguage()
  const { theme, toggleTheme } = useTheme()
  const { projects, activeProjectId, setActiveProjectId } = useProjectContext()

  const [section, setSection] = useState<Section>(sectionFromHash)
  const [sidebarCollapsed, setSidebarCollapsed] = useState<boolean>(initialSidebarCollapsed)
  const [alertCounts, setAlertCounts] = useState<{ active: number; critical: number }>({ active: 0, critical: 0 })
  const [paletteOpen, setPaletteOpen] = useState(false)
  const [helpOpen, setHelpOpen] = useState(false)
  const [quickPauseOpen, setQuickPauseOpen] = useState(false)
  const [globalNotice, setGlobalNotice] = useState('')

  useEffect(() => {
    if (!globalNotice) return
    const timer = window.setTimeout(() => setGlobalNotice(''), 4000)
    return () => window.clearTimeout(timer)
  }, [globalNotice])

  useEffect(() => {
    const onKeyDown = (event: KeyboardEvent) => {
      if ((event.ctrlKey || event.metaKey) && event.key.toLowerCase() === 'k') {
        event.preventDefault()
        setPaletteOpen(current => !current)
      }
    }
    window.addEventListener('keydown', onKeyDown)
    return () => window.removeEventListener('keydown', onKeyDown)
  }, [])

  useEffect(() => {
    const onHashChange = () => setSection(sectionFromHash())
    window.addEventListener('hashchange', onHashChange)
    return () => window.removeEventListener('hashchange', onHashChange)
  }, [])

  useEffect(() => {
    const controller = new AbortController()
    void fetch('/api/dashboard/projects', { signal: controller.signal })
      .then(response => (response.ok ? response.json() : null))
      .then((rows: { activeAlerts?: number; criticalAlerts?: number }[] | null) => {
        if (!Array.isArray(rows)) return
        const active = rows.reduce((sum, row) => sum + (row.activeAlerts ?? 0), 0)
        const critical = rows.reduce((sum, row) => sum + (row.criticalAlerts ?? 0), 0)
        setAlertCounts({ active, critical })
      })
      .catch(() => {
        // Keep current badge counts if API is offline or request aborted.
      })
    return () => controller.abort()
  }, [section])

  function navigate(next: Section) {
    setSection(next)
    const targetHash = `#${next}`
    if (window.location.hash !== targetHash) {
      window.history.pushState(null, '', targetHash)
    }
  }

  function toggleSidebar() {
    setSidebarCollapsed(current => {
      const next = !current
      try {
        localStorage.setItem(sidebarStorageKey, String(next))
      } catch {
        // Ignore storage errors.
      }
      return next
    })
  }

  return (
    <div className={`shell ${sidebarCollapsed ? 'sidebar-collapsed' : ''}`}>
      <aside className="sidebar" aria-label={t('Main navigation')}>
        <div className="sidebar-header">
          <a
            className="brand"
            href="#overview"
            onClick={event => {
              event.preventDefault()
              navigate('overview')
            }}
          >
            <span className="brand-mark">DC</span>
            <span className="brand-text">
              <strong>Developer</strong>
              <small>Control Center</small>
            </span>
          </a>
        </div>

        <nav className="sidebar-nav" aria-label={t('Main navigation')}>
          {navigationGroups.map(group => (
            <div className="nav-group" key={group.id}>
              <p className="nav-label">{t(group.label)}</p>
              {group.items.map(item => {
                const Icon = item.icon
                const active = section === item.section
                return (
                  <button
                    type="button"
                    key={item.section}
                    className={`nav-item ${active ? 'active' : ''}`}
                    aria-current={active ? 'page' : undefined}
                    title={sidebarCollapsed ? t(item.label) : undefined}
                    onClick={() => navigate(item.section)}
                  >
                    <span className="nav-icon">
                      <Icon size={17} />
                    </span>
                    <span className="nav-text">{t(item.label)}</span>
                    {item.section === 'alerts' && alertCounts.active > 0 && (
                      <span className={`nav-badge ${alertCounts.critical > 0 ? 'critical' : ''}`}>
                        {alertCounts.active}
                      </span>
                    )}
                  </button>
                )
              })}
            </div>
          ))}
        </nav>

        <div className="sidebar-foot">
          <span className="status-dot" />
          <span className="sidebar-foot-text">{t('Local workspace')}</span>
        </div>
      </aside>

      <div className="main-frame">
        <header className="topbar">
          <div className="topbar-left">
            <button
              type="button"
              className="topbar-icon-btn sidebar-toggle"
              aria-label={sidebarCollapsed ? t('Expand sidebar') : t('Collapse sidebar')}
              title={sidebarCollapsed ? t('Expand sidebar') : t('Collapse sidebar')}
              onClick={toggleSidebar}
            >
              <PanelLeftIcon size={16} />
            </button>
            <div className="breadcrumb">
              <span className="breadcrumb-root">{t('Workspace')}</span>
              <ChevronRightIcon size={14} className="breadcrumb-sep" />
              <span className="breadcrumb-current">{t(sectionTitle(section))}</span>
            </div>
            {projects.length > 0 && (
              <label className={`project-switcher ${activeProjectId ? 'filtered' : ''}`}>
                <span className="sr-only">{t('Active project scope')}</span>
                <FolderGitIcon size={14} className="project-switcher-icon" />
                <select
                  aria-label={t('Active project scope')}
                  value={activeProjectId}
                  onChange={event => setActiveProjectId(event.target.value)}
                >
                  <option value="">{t('All projects')}</option>
                  {projects.map(project => (
                    <option key={project.id} value={project.id}>
                      {project.name}
                    </option>
                  ))}
                </select>
              </label>
            )}
          </div>

          <div className="topbar-actions">
            {projects.length > 0 && (
              <button
                type="button"
                className="topbar-quick-pause"
                onClick={() => setQuickPauseOpen(true)}
              >
                <HistoryIcon size={14} />
                <span>{t('Quick pause')}</span>
              </button>
            )}

            <button
              type="button"
              className="topbar-search-btn"
              onClick={() => setPaletteOpen(true)}
            >
              <SearchIcon size={14} />
              <span>{t('Quick jump…')}</span>
              <kbd className="palette-kbd">Ctrl K</kbd>
            </button>

            <button
              type="button"
              className="topbar-icon-btn"
              aria-label={t('Help & guide')}
              title={t('Help & guide')}
              onClick={() => setHelpOpen(true)}
            >
              <HelpIcon size={16} />
            </button>

            <button
              type="button"
              className="topbar-icon-btn"
              aria-label={theme === 'dark' ? t('Switch to light mode') : t('Switch to dark mode')}
              title={theme === 'dark' ? t('Switch to light mode') : t('Switch to dark mode')}
              onClick={toggleTheme}
            >
              {theme === 'dark' ? <SunIcon size={16} /> : <MoonIcon size={16} />}
            </button>

            <label className="language-control">
              <GlobeIcon size={14} className="language-icon" />
              <span className="sr-only">{t('Language')}</span>
              <select
                aria-label={t('Language')}
                value={language}
                onChange={event => setLanguage(event.target.value === 'es' ? 'es' : 'en')}
              >
                <option value="es" lang="es">Español</option>
                <option value="en" lang="en">English</option>
              </select>
            </label>

            <span className="local-badge">
              <ShieldIcon size={12} />
              {t('LOCAL ONLY')}
            </span>
          </div>
        </header>

        <main id="home" className="main-content">
          <SectionContent section={section} onNavigate={navigate} />
        </main>
      </div>

      <CommandPalette
        open={paletteOpen}
        onClose={() => setPaletteOpen(false)}
        onNavigate={navigate}
        onQuickPause={() => setQuickPauseOpen(true)}
      />

      <HelpModal
        open={helpOpen}
        onClose={() => setHelpOpen(false)}
        onNavigate={navigate}
      />

      <QuickPauseModal
        open={quickPauseOpen}
        onClose={() => setQuickPauseOpen(false)}
        onSaved={setGlobalNotice}
      />

      {globalNotice && (
        <div className="global-toast" role="status">
          {globalNotice}
        </div>
      )}
    </div>
  )
}

function SectionContent({ section, onNavigate }: { section: Section; onNavigate: (section: Section) => void }) {
  if (section === 'overview') return <AlertsDashboardPage key="overview" onNavigate={onNavigate} />
  if (section === 'alerts') return <AlertsDashboardPage key="alerts" initialView="inbox" onNavigate={onNavigate} />
  if (section === 'inventory') return <InventoryPage />
  if (section === 'sessions') return <WorkSessionsPage />
  if (section === 'jira') return <JiraPage />
  if (section === 'github') return <GitHubPage />
  if (section === 'deployments') return <DeploymentsPage />
  if (section === 'sql-scripts') return <SqlScriptsPage />
  return <AlertsDashboardPage key="fallback" onNavigate={onNavigate} />
}

function sectionTitle(section: Section) {
  return allNavItems.find(item => item.section === section)?.label ?? 'Dashboard'
}

export default App
