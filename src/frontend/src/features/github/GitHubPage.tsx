import { useCallback, useEffect, useState, type FormEvent } from 'react'
import { githubApi, type Installation, type JiraAssociation, type LocalRepository, type Repository } from './api'
import './github.css'

export function GitHubPage() {
  const [installations, setInstallations] = useState<Installation[]>([])
  const [repositories, setRepositories] = useState<Repository[]>([])
  const [locals, setLocals] = useState<LocalRepository[]>([])
  const [selected, setSelected] = useState('')
  const [localChoice, setLocalChoice] = useState<Record<number, string>>({})
  const [search, setSearch] = useState('')
  const [name, setName] = useState('')
  const [appId, setAppId] = useState('')
  const [installationId, setInstallationId] = useState('')
  const [privateKeyPem, setPrivateKeyPem] = useState('')
  const [associations, setAssociations] = useState<Record<number, JiraAssociation[]>>({})
  const [error, setError] = useState('')
  const [notice, setNotice] = useState('')
  const [busy, setBusy] = useState(false)

  const reload = useCallback(async () => {
    const [nextInstallations, localRepositories] = await Promise.all([githubApi.installations(), githubApi.locals()])
    setInstallations(nextInstallations); setLocals(localRepositories)
    setRepositories(await githubApi.repositories({ search }))
  }, [search])
  useEffect(() => {
    const timer = window.setTimeout(() => { void reload().catch(reason => setError(message(reason))) }, 0)
    return () => window.clearTimeout(timer)
  }, [reload])

  async function action(work: () => Promise<unknown>, success?: string) {
    setBusy(true); setError(''); setNotice('')
    try { await work(); if (success) setNotice(success); await reload() } catch (reason) { setError(message(reason)) } finally { setBusy(false) }
  }
  async function save(event: FormEvent) {
    event.preventDefault()
    await action(async () => { const saved = await githubApi.save({ name, appId: Number(appId), installationId: Number(installationId), privateKeyPem }); setPrivateKeyPem(''); setName(''); setSelected(saved.id) }, 'Configuración guardada; la clave solo se conserva en Windows Credential Manager.')
  }
  async function showJira(githubId: number) {
    try { const links = await githubApi.jiraLinks(githubId); setAssociations(current => ({ ...current, [githubId]: links })) } catch (reason) { setError(message(reason)) }
  }

  return <div className="github-page">
    <header className="github-heading"><div><p className="eyebrow">READ ONLY INTEGRATION</p><h1>GitHub</h1><p>Repositorios permitidos, pull requests y verificaciones desde la instalación de GitHub App.</p></div><span className="local-badge">LOCAL CACHE</span></header>
    <div className="github-grid">
      <section className="panel github-connection"><div className="panel-heading"><div><p className="eyebrow">CONNECTION</p><h2>GitHub App</h2></div></div>
        {installations.map(item => <div className={`gh-install ${selected === item.id ? 'selected' : ''}`} key={item.id}>
          <button className="gh-select" type="button" onClick={() => setSelected(item.id)}><strong>{item.name}</strong><span>{item.accountLogin ?? `Installation ${item.installationId}`}</span><small>{item.state} · {item.repositoryCount} repos</small></button>
          <div className="gh-actions"><button disabled={busy} type="button" onClick={() => void action(() => githubApi.test(item.id), 'Instalación autorizada y repositorios permitidos consultados.')}>Test access</button><button disabled={busy} type="button" onClick={() => void action(async () => { const result = await githubApi.sync(item.id); setNotice(result.message ?? `${result.items} elementos sincronizados.`) })}>Sync</button><button disabled={busy} type="button" className="danger-link" onClick={() => void action(() => githubApi.remove(item.id), 'Conexión local y credencial eliminadas.')}>Remove</button></div>
          {item.lastError && <p className="gh-error">{item.lastError}{item.rateLimitResetAtUtc ? ` · Límite reinicia ${new Date(item.rateLimitResetAtUtc).toLocaleString()}` : ''}</p>}
          {item.lastSuccessfulSyncAtUtc && <small>Última sincronización {new Date(item.lastSuccessfulSyncAtUtc).toLocaleString()}</small>}
        </div>)}
        <form className="gh-form" onSubmit={event => void save(event)}><h3>Agregar instalación</h3><label>Nombre<input required maxLength={160} value={name} onChange={e => setName(e.target.value)} /></label><div className="gh-numbers"><label>App ID<input required type="number" min="1" value={appId} onChange={e => setAppId(e.target.value)} /></label><label>Installation ID<input required type="number" min="1" value={installationId} onChange={e => setInstallationId(e.target.value)} /></label></div><label>Clave privada PEM<textarea required rows={5} autoComplete="off" value={privateKeyPem} onChange={e => setPrivateKeyPem(e.target.value)} placeholder="-----BEGIN RSA PRIVATE KEY-----" /></label><small>Se envía a la API local para guardarse en Windows Credential Manager. No se devuelve ni se persiste en SQLite.</small><button disabled={busy} type="submit">Save connection</button></form>
      </section>
      <section className="github-content"><div className="panel gh-repository-list"><div className="panel-heading"><div><p className="eyebrow">AUTHORIZED REPOSITORIES</p><h2>Repositories and activity</h2></div></div><input aria-label="Search GitHub repositories and activity" className="gh-search" value={search} onChange={e => setSearch(e.target.value)} placeholder="Search repositories, PRs, branches or commits" />
        {repositories.length === 0 ? <p className="github-empty">Prueba o sincroniza una instalación para cargar los repositorios que le fueron autorizados.</p> : repositories.map(repository => <article className="gh-repo" key={repository.gitHubId}><div className="gh-repo-head"><div><a href={`https://github.com/${encodeURIComponent(repository.fullName).replace('%2F', '/')}`} target="_blank" rel="noreferrer">{repository.fullName}</a><small>{repository.isPrivate ? 'Private' : 'Public'}{repository.defaultBranch ? ` · ${repository.defaultBranch}` : ''} · ID {repository.gitHubId}</small></div><span className={repository.isStale ? 'gh-stale' : 'gh-fresh'}>{repository.isStale ? 'Stale / partial' : 'Cached'}</span></div>
          <div className="gh-link-row"><select aria-label={`Local repository for ${repository.fullName}`} value={localChoice[repository.gitHubId] ?? ''} onChange={e => setLocalChoice(current => ({ ...current, [repository.gitHubId]: e.target.value }))}><option value="">Link local repository…</option>{locals.map(local => <option key={local.id} value={local.id}>{local.projectName ? `${local.projectName} · ` : ''}{local.path}</option>)}</select><button disabled={busy || !localChoice[repository.gitHubId]} type="button" onClick={() => void action(() => githubApi.link(repository.gitHubId, localChoice[repository.gitHubId]), 'Asociación local confirmada.')}>Link</button><button type="button" onClick={() => void showJira(repository.gitHubId)}>Jira links</button></div>
          {(associations[repository.gitHubId] ?? []).map(link => <div className="gh-jira-row" key={link.id}><span><b>{link.jiraKey}</b> · {link.jiraIssue?.summary ?? link.evidence} · {link.state}</span><button disabled={busy || link.state === 'Confirmed'} type="button" onClick={() => void action(() => githubApi.setJira(repository.gitHubId, link.jiraIssueId, 'Confirmed'), 'Relación Jira confirmada.')}>Confirm</button><button disabled={busy || link.state === 'Dismissed'} type="button" onClick={() => void action(() => githubApi.setJira(repository.gitHubId, link.jiraIssueId, 'Dismissed'), 'Sugerencia descartada.')}>Dismiss</button></div>)}
          <div className="gh-items">{repository.items.slice(0, 14).map(item => <div className="gh-item" key={`${item.kind}-${item.externalKey}`}><span className="gh-kind">{item.kind}</span><span className="gh-item-title">{item.title ?? item.externalKey}</span><span className={`gh-state state-${(item.state ?? 'pending').toLowerCase()}`}>{item.state ?? 'pending'}</span>{item.url && <a href={item.url} target="_blank" rel="noreferrer">Open</a>}</div>)}</div>
        </article>)}
      </div></section>
    </div>
    {error && <div className="github-message error" role="alert">{error}</div>}{notice && <div className="github-message success" role="status">{notice}</div>}
  </div>
}

function message(error: unknown) { return error instanceof Error ? error.message : 'GitHub request failed.' }
