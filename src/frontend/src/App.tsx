import './App.css'
import { useState } from 'react'
import { InventoryPage } from './features/inventory/InventoryPage'
import { WorkSessionsPage } from './features/work-sessions/WorkSessionsPage'
import { JiraPage } from './features/jira/JiraPage'
import { GitHubPage } from './features/github/GitHubPage'
import { DeploymentsPage } from './features/deployments/DeploymentsPage'
import { SqlScriptsPage } from './features/sql-scripts/SqlScriptsPage'
import { AlertsDashboardPage } from './features/alerts/AlertsDashboardPage'

type Section = 'overview' | 'alerts' | 'inventory' | 'sessions' | 'jira' | 'github' | 'deployments' | 'sql-scripts'
const navigation: { section: Section; label: string; icon: string }[] = [
  { section: 'overview', label: 'Dashboard', icon: '⌂' },
  { section: 'alerts', label: 'Alerts', icon: '◉' },
  { section: 'inventory', label: 'Projects & repositories', icon: '▦' },
  { section: 'sessions', label: 'Codex sessions', icon: '◷' },
  { section: 'jira', label: 'Jira tasks', icon: '↗' },
  { section: 'github', label: 'GitHub', icon: '⑂' },
  { section: 'deployments', label: 'Deployments', icon: '⇢' },
  { section: 'sql-scripts', label: 'SQL scripts', icon: '⌘' },
]

function App() {
  const [section, setSection] = useState<Section>('overview')
  return (
    <div className="shell">
      <aside className="sidebar">
        <a className="brand" href="#home"><span className="brand-mark">DC</span><span>Developer<br />Control Center</span></a>
        <p className="nav-label">WORKSPACE</p>
        <nav aria-label="Main navigation">
          {navigation.map(item => <button type="button" key={item.section} className={`nav-item nav-button ${section === item.section ? 'active' : ''}`} onClick={() => setSection(item.section)}><span>{item.icon}</span> {item.label}</button>)}
        </nav>
        <div className="sidebar-foot"><span className="status-dot" /> Local workspace</div>
      </aside>
      <main id="home" className="main-content">
        <header className="topbar"><span>Workspace <b>/</b> {sectionTitle(section)}</span><span className="local-badge">LOCAL ONLY</span></header>
        <SectionContent section={section} onNavigate={setSection} />
      </main>
    </div>
  )
}

function SectionContent({ section, onNavigate }: { section: Section; onNavigate: (section: Section) => void }) {
  if (section === 'overview') return <AlertsDashboardPage />
  if (section === 'alerts') return <AlertsDashboardPage initialView="inbox" />
  if (section === 'inventory') return <InventoryPage />
  if (section === 'sessions') return <WorkSessionsPage />
  if (section === 'jira') return <JiraPage />
  if (section === 'github') return <GitHubPage />
  if (section === 'deployments') return <DeploymentsPage />
  if (section === 'sql-scripts') return <SqlScriptsPage />
  return <OverviewPage onManageInventory={() => onNavigate('inventory')} />
}

function OverviewPage({ onManageInventory }: { onManageInventory: () => void }) {
  return <>
    <section className="welcome">
      <p className="eyebrow">DEVELOPER WORKSPACE</p>
      <h1>Good morning.</h1>
      <p className="subtitle">Your projects and delivery workflow, in one place.</p>
    </section>
    <section className="summary-grid" aria-label="Workspace summary">
      <article className="summary-card"><span className="card-icon violet">⌘</span><span className="card-label">Active projects</span><strong>—</strong><small>Ready to set up</small></article>
      <article className="summary-card"><span className="card-icon blue">⎇</span><span className="card-label">Repositories</span><strong>—</strong><small>Local Git repositories</small></article>
      <article className="summary-card"><span className="card-icon amber">◷</span><span className="card-label">In progress</span><strong>—</strong><small>Tasks and changes</small></article>
      <article className="summary-card"><span className="card-icon green">↗</span><span className="card-label">Environments</span><strong>4</strong><small>TEST · QA · UAT · PROD</small></article>
    </section>
    <section className="lower-grid">
      <article className="panel quick-panel"><div className="panel-heading"><div><p className="eyebrow">GET STARTED</p><h2>Build your workspace</h2></div><span className="panel-arrow">↗</span></div><p className="panel-copy">Add a project to bring its repository, tasks, sessions and deployment history together.</p><button type="button" onClick={onManageInventory}>＋ Manage inventory <span>Projects &amp; repositories</span></button></article>
      <article className="panel environment-panel"><div className="panel-heading"><div><p className="eyebrow">DELIVERY PIPELINE</p><h2>Environments</h2></div></div><div className="environment-list">{['TEST', 'QA', 'UAT', 'PRODUCTION'].map((environment, index) => <div className="environment-row" key={environment}><span className={`environment-number n${index}`}>0{index + 1}</span><span>{environment}</span><span className="environment-state">Not configured</span></div>)}</div></article>
    </section>
    <footer>Developer Control Center <span>·</span> Local development foundation</footer>
  </>
}

function sectionTitle(section: Section) {
  return navigation.find(item => item.section === section)?.label ?? 'Overview'
}

export default App
