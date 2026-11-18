import './App.css'

const modules = ['Projects', 'Repositories', 'Jira tasks', 'Codex sessions', 'SQL changes', 'Deployments']

function App() {
  return (
    <div className="shell">
      <aside className="sidebar">
        <a className="brand" href="#home"><span className="brand-mark">DC</span><span>Developer<br />Control Center</span></a>
        <p className="nav-label">WORKSPACE</p>
        <nav aria-label="Main navigation">
          <a className="nav-item active" href="#overview"><span>⌂</span> Overview</a>
          {modules.map((module) => <a className="nav-item muted" href="#modules" key={module}><span>○</span> {module}</a>)}
        </nav>
        <div className="sidebar-foot"><span className="status-dot" /> Local workspace</div>
      </aside>
      <main className="main-content">
        <header className="topbar"><span>Workspace <b>/</b> Overview</span><span className="local-badge">LOCAL ONLY</span></header>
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
          <article className="panel quick-panel"><div className="panel-heading"><div><p className="eyebrow">GET STARTED</p><h2>Build your workspace</h2></div><span className="panel-arrow">↗</span></div><p className="panel-copy">Add a project to bring its repository, tasks, sessions and deployment history together.</p><button type="button" disabled>＋ Add a project <span>Coming in INC-01</span></button></article>
          <article className="panel environment-panel"><div className="panel-heading"><div><p className="eyebrow">DELIVERY PIPELINE</p><h2>Environments</h2></div></div><div className="environment-list">{['TEST', 'QA', 'UAT', 'PRODUCTION'].map((environment, index) => <div className="environment-row" key={environment}><span className={`environment-number n${index}`}>0{index + 1}</span><span>{environment}</span><span className="environment-state">Not configured</span></div>)}</div></article>
        </section>
        <footer>Developer Control Center <span>·</span> Local development foundation</footer>
      </main>
    </div>
  )
}

export default App
