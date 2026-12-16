#!/usr/bin/env node
/**
 * Developer Control Center — Local MCP Server (Zero-dependency stdio JSON-RPC 2.0)
 * Connects exclusively to the local DCC HTTP API (default: http://127.0.0.1:5191).
 */

import { randomUUID } from 'node:crypto'
import { createInterface } from 'node:readline'

const rawBaseUrl = (process.env.DCC_API_URL || 'http://127.0.0.1:5191').replace(/\/+$/, '')
const parsedBaseUrl = new URL(rawBaseUrl)
if (!['127.0.0.1', 'localhost'].includes(parsedBaseUrl.hostname) || parsedBaseUrl.protocol !== 'http:') {
  throw new Error(`DCC_API_URL must point to local loopback HTTP (127.0.0.1 or localhost). Got: ${rawBaseUrl}`)
}

const apiBase = `${rawBaseUrl}/api`

async function dccRequest(path, init = {}) {
  const url = path.startsWith('http') ? path : `${apiBase}${path}`
  let response
  try {
    response = await fetch(url, {
      ...init,
      headers: {
        'Content-Type': 'application/json',
        ...(init.headers || {}),
      },
    })
  } catch (error) {
    throw new Error(
      `Could not reach Developer Control Center at ${rawBaseUrl}. Make sure DeveloperControlCenter.Launcher.exe is running. (${error instanceof Error ? error.message : String(error)})`,
    )
  }

  if (!response.ok) {
    let detail = `HTTP ${response.status} ${response.statusText}`
    try {
      const body = await response.json()
      detail = body?.message || body?.title || JSON.stringify(body)
    } catch {
      // Keep status text
    }
    throw new Error(detail)
  }

  if (response.status === 204) return null
  const contentType = response.headers.get('content-type') || ''
  if (contentType.includes('text/markdown') || contentType.includes('text/plain')) {
    return response.text()
  }
  return response.json()
}

async function resolveProject(projectId, projectName) {
  const projects = await dccRequest('/projects')
  if (projectId) {
    const match = projects.find(p => p.id.toLowerCase() === projectId.toLowerCase())
    if (!match) throw new Error(`Project with id '${projectId}' not found.`)
    return match
  }
  if (projectName) {
    const needle = projectName.trim().toLowerCase()
    const exact = projects.find(p => p.name.toLowerCase() === needle)
    if (exact) return exact
    const partial = projects.find(p => p.name.toLowerCase().includes(needle))
    if (partial) return partial
    throw new Error(`Project matching '${projectName}' not found. Available: ${projects.map(p => p.name).join(', ') || 'none'}.`)
  }
  throw new Error('Provide either projectId or projectName.')
}

const tools = [
  {
    name: 'dcc_status',
    description: 'Check if Developer Control Center is running locally and return high-level counts.',
    inputSchema: { type: 'object', properties: {} },
  },
  {
    name: 'dcc_overview',
    description: 'Get a summary of all projects in Developer Control Center (alerts, Jira, GitHub PRs, deployments, and local repositories).',
    inputSchema: { type: 'object', properties: {} },
  },
  {
    name: 'dcc_get_project_context',
    description: 'Get full 360-degree context for a specific project: description, local repositories, latest open Codex session & checkpoint Markdown, active alerts, environments, components, and latest release matrix.',
    inputSchema: {
      type: 'object',
      properties: {
        projectId: { type: 'string', description: 'Project GUID (optional if projectName is provided).' },
        projectName: { type: 'string', description: 'Project name or substring (optional if projectId is provided).' },
      },
    },
  },
  {
    name: 'dcc_upsert_project',
    description: 'Create a new project or update an existing project name and description in Developer Control Center.',
    inputSchema: {
      type: 'object',
      required: ['name'],
      properties: {
        projectId: { type: 'string', description: 'Existing project GUID to update. Omit to create a new project.' },
        name: { type: 'string', description: 'Project display name (1-160 chars).' },
        description: { type: 'string', description: 'Optional project description (up to 2000 chars).' },
      },
    },
  },
  {
    name: 'dcc_assign_repository',
    description: 'Assign an inventoried local Git repository to a project.',
    inputSchema: {
      type: 'object',
      required: ['repositoryMatch'],
      properties: {
        projectId: { type: 'string', description: 'Target project GUID.' },
        projectName: { type: 'string', description: 'Target project name or substring.' },
        repositoryMatch: { type: 'string', description: 'Repository GUID or path substring to match.' },
      },
    },
  },
  {
    name: 'dcc_save_checkpoint',
    description: 'Save an immutable Codex work checkpoint for a project. Automatically reuses an open work session for that project or creates one linked to its repositories.',
    inputSchema: {
      type: 'object',
      required: ['title', 'summary', 'contentMarkdown'],
      properties: {
        projectId: { type: 'string', description: 'Project GUID (optional if projectName is provided).' },
        projectName: { type: 'string', description: 'Project name or substring.' },
        title: { type: 'string', description: 'Short checkpoint title.' },
        summary: { type: 'string', description: 'Brief 1-2 sentence summary.' },
        contentMarkdown: { type: 'string', description: 'Plain Markdown notes (no active HTML, no secrets).' },
        decisions: {
          type: 'array',
          description: 'Optional list of architectural or product decisions.',
          items: {
            type: 'object',
            required: ['title', 'description'],
            properties: {
              title: { type: 'string' },
              description: { type: 'string' },
            },
          },
        },
        pendingItems: {
          type: 'array',
          description: 'Optional list of next steps or blockers.',
          items: {
            type: 'object',
            required: ['title', 'description'],
            properties: {
              title: { type: 'string' },
              description: { type: 'string' },
              blocked: { type: 'boolean' },
            },
          },
        },
      },
    },
  },
  {
    name: 'dcc_setup_deployments',
    description: 'Configure standard environments (TEST, QA, UAT, PROD) and/or import the project local repositories as deployment components in one step.',
    inputSchema: {
      type: 'object',
      properties: {
        projectId: { type: 'string' },
        projectName: { type: 'string' },
        createStandardEnvironments: { type: 'boolean', default: true },
        importRepositoriesAsComponents: { type: 'boolean', default: true },
      },
    },
  },
  {
    name: 'dcc_record_deployment',
    description: 'Record a 1-step deployment in Developer Control Center (creates/reuses active release, adds component if missing, records Planned -> Started -> Succeeded, attaches evidence, and optionally marks as manually verified). Always confirm with the user before calling this.',
    inputSchema: {
      type: 'object',
      required: ['componentName', 'environmentCode', 'version'],
      properties: {
        projectId: { type: 'string' },
        projectName: { type: 'string' },
        componentName: { type: 'string', description: 'Component name (e.g. Launcher, Frontend, Backend).' },
        environmentCode: { type: 'string', description: 'Environment code or name (e.g. TEST, QA, UAT, PROD).' },
        version: { type: 'string', description: 'Artifact/release version (e.g. 0.1.15).' },
        responsiblePerson: { type: 'string', description: 'Operator name (defaults to Local user).' },
        evidenceNote: { type: 'string', description: 'Short evidence note (required if markVerified is true).' },
        markVerified: { type: 'boolean', default: true },
      },
    },
  },
  {
    name: 'dcc_list_alerts',
    description: 'List active or recent alert episodes from Developer Control Center, optionally scoped to a project.',
    inputSchema: {
      type: 'object',
      properties: {
        projectId: { type: 'string' },
        projectName: { type: 'string' },
        includeResolved: { type: 'boolean', default: false },
      },
    },
  },
]

async function executeTool(name, args = {}) {
  switch (name) {
    case 'dcc_status': {
      const health = await dccRequest(`${rawBaseUrl}/health`)
      const [projects, repos, sessions, alertPage] = await Promise.all([
        dccRequest('/projects'),
        dccRequest('/repositories'),
        dccRequest('/work-sessions?status=Open'),
        dccRequest('/alerts?page=1&pageSize=50'),
      ])
      const activeAlerts = (alertPage.items || []).filter(a => a.state !== 'Resolved')
      return {
        health,
        url: rawBaseUrl,
        projects: projects.length,
        repositories: repos.length,
        openWorkSessions: sessions.length,
        activeAlerts: activeAlerts.length,
        criticalAlerts: activeAlerts.filter(a => a.severity === 'Critical').length,
      }
    }

    case 'dcc_overview': {
      const [projects, summaries, repos] = await Promise.all([
        dccRequest('/projects'),
        dccRequest('/dashboard/projects'),
        dccRequest('/repositories'),
      ])
      return {
        projects: projects.map(p => {
          const summary = summaries.find(s => s.projectId === p.id)
          const projectRepos = repos.filter(r => r.projectId === p.id)
          return {
            id: p.id,
            name: p.name,
            description: p.description,
            repositories: projectRepos.map(r => ({
              name: r.path.split(/[\\/]/).filter(Boolean).at(-1),
              branch: r.currentBranch,
              status: r.status,
              technologies: r.technologies,
            })),
            activeAlerts: summary?.activeAlerts ?? 0,
            criticalAlerts: summary?.criticalAlerts ?? 0,
            openJiraIssues: summary?.openJiraIssues ?? 0,
            openPullRequests: summary?.openPullRequests ?? 0,
            pendingDeployments: summary?.pendingDeployments ?? 0,
            failedDeployments: summary?.failedDeployments ?? 0,
          }
        }),
      }
    }

    case 'dcc_get_project_context': {
      const project = await resolveProject(args.projectId, args.projectName)
      const [repos, sessions, envs, comps, releases, dashboard] = await Promise.all([
        dccRequest(`/repositories?projectId=${encodeURIComponent(project.id)}`),
        dccRequest(`/work-sessions?projectId=${encodeURIComponent(project.id)}`),
        dccRequest(`/deployments/environments?projectId=${encodeURIComponent(project.id)}`),
        dccRequest(`/deployments/components?projectId=${encodeURIComponent(project.id)}`),
        dccRequest(`/deployments/releases?projectId=${encodeURIComponent(project.id)}`),
        dccRequest(`/dashboard/projects/${encodeURIComponent(project.id)}`),
      ])

      const openSession = sessions.find(s => s.status === 'Open') || sessions[0]
      let latestContextMarkdown = null
      if (openSession) {
        try {
          latestContextMarkdown = await dccRequest(`/work-sessions/${encodeURIComponent(openSession.id)}/context.md`)
        } catch {
          latestContextMarkdown = null
        }
      }

      const activeRelease = releases.find(r => r.status === 'Active') || releases[0]
      const latestMatrix = activeRelease
        ? await dccRequest(`/deployments/releases/${encodeURIComponent(activeRelease.id)}/matrix`)
        : []

      return {
        project,
        repositories: repos.map(r => ({
          id: r.id,
          path: r.path,
          branch: r.currentBranch,
          status: r.status,
          lastCommitSha: r.lastCommitSha,
          lastCommitMessage: r.lastCommitMessage,
          technologies: r.technologies,
        })),
        openSession: openSession || null,
        latestContextMarkdown,
        environments: envs.map(e => ({ code: e.code, name: e.name, isActive: e.isActive })),
        components: comps.map(c => ({ id: c.id, name: c.name, kind: c.kind, isActive: c.isActive, repositoryCount: c.repositoryIds.length })),
        latestRelease: activeRelease ? { id: activeRelease.id, name: activeRelease.name, status: activeRelease.status } : null,
        latestMatrix,
        activeAlerts: dashboard?.activeAlerts || [],
      }
    }

    case 'dcc_upsert_project': {
      const name = String(args.name || '').trim()
      const description = args.description !== undefined ? String(args.description).trim() || null : null
      if (args.projectId) {
        await dccRequest(`/projects/${encodeURIComponent(args.projectId)}`, {
          method: 'PUT',
          body: JSON.stringify({ name, description }),
        })
        return { updated: true, id: args.projectId, name, description }
      }
      const created = await dccRequest('/projects', {
        method: 'POST',
        body: JSON.stringify({ name, description }),
      })
      return { created: true, project: created }
    }

    case 'dcc_assign_repository': {
      const project = await resolveProject(args.projectId, args.projectName)
      const repos = await dccRequest('/repositories')
      const needle = String(args.repositoryMatch || '').trim().toLowerCase()
      const repo = repos.find(r => r.id.toLowerCase() === needle || r.path.toLowerCase().includes(needle))
      if (!repo) throw new Error(`No inventoried repository matched '${args.repositoryMatch}'.`)
      await dccRequest(`/repositories/${encodeURIComponent(repo.id)}/project`, {
        method: 'PUT',
        body: JSON.stringify({ projectId: project.id }),
      })
      return { assigned: true, repositoryPath: repo.path, projectName: project.name }
    }

    case 'dcc_save_checkpoint': {
      const project = await resolveProject(args.projectId, args.projectName)
      const openSessions = await dccRequest('/work-sessions?status=Open')
      let session = openSessions.find(s => s.projectId === project.id)

      if (!session) {
        const repos = await dccRequest(`/repositories?projectId=${encodeURIComponent(project.id)}`)
        session = await dccRequest('/work-sessions', {
          method: 'POST',
          body: JSON.stringify({
            projectId: project.id,
            title: `${project.name} · ${new Date().toISOString().slice(0, 10)}`,
            repositoryIds: repos.map(r => r.id),
            idempotencyKey: randomUUID(),
          }),
        })
      }

      const decisions = (args.decisions || []).map(d => ({
        title: String(d.title),
        description: String(d.description || ''),
        rationale: null,
      }))
      const pendingItems = (args.pendingItems || []).map(p => ({
        title: String(p.title),
        description: String(p.description || ''),
        status: p.blocked ? 'Blocked' : 'Open',
        priority: p.blocked ? 'High' : 'Normal',
      }))

      const checkpoint = await dccRequest(`/work-sessions/${encodeURIComponent(session.id)}/checkpoints`, {
        method: 'POST',
        body: JSON.stringify({
          idempotencyKey: randomUUID(),
          content: {
            formatVersion: 1,
            title: String(args.title).trim(),
            summary: String(args.summary).trim(),
            contentMarkdown: String(args.contentMarkdown).trim(),
            decisions,
            pendingItems,
            evidence: [],
          },
        }),
      })

      return { saved: true, projectName: project.name, sessionId: session.id, checkpoint }
    }

    case 'dcc_setup_deployments': {
      const project = await resolveProject(args.projectId, args.projectName)
      const createEnvs = args.createStandardEnvironments !== false
      const importRepos = args.importRepositoriesAsComponents !== false

      const createdEnvironments = []
      const createdComponents = []

      if (createEnvs) {
        const existingEnvs = await dccRequest(`/deployments/environments?projectId=${encodeURIComponent(project.id)}`)
        const presets = [
          { name: 'Test', code: 'TEST' },
          { name: 'QA', code: 'QA' },
          { name: 'UAT', code: 'UAT' },
          { name: 'Production', code: 'PROD' },
        ]
        for (const preset of presets) {
          if (!existingEnvs.some(e => e.code.toUpperCase() === preset.code)) {
            const env = await dccRequest('/deployments/environments', {
              method: 'POST',
              body: JSON.stringify({ projectId: project.id, name: preset.name, code: preset.code }),
            })
            createdEnvironments.push(env.code)
          }
        }
      }

      if (importRepos) {
        const [existingComps, repos] = await Promise.all([
          dccRequest(`/deployments/components?projectId=${encodeURIComponent(project.id)}`),
          dccRequest(`/repositories?projectId=${encodeURIComponent(project.id)}`),
        ])
        for (const repo of repos) {
          const repoName = repo.path.split(/[\\/]/).filter(Boolean).at(-1) || repo.path
          if (existingComps.some(c => c.name.toLowerCase() === repoName.toLowerCase())) continue
          const kind = /front|web|ui|portal|client|app/i.test(repoName) ? 'Frontend' : 'Backend'
          const comp = await dccRequest('/deployments/components', {
            method: 'POST',
            body: JSON.stringify({ projectId: project.id, name: repoName, kind }),
          })
          await dccRequest(`/deployments/components/${encodeURIComponent(comp.id)}/repositories/${encodeURIComponent(repo.id)}`, {
            method: 'PUT',
          })
          createdComponents.push(`${comp.name} (${comp.kind})`)
        }
      }

      return { projectName: project.name, createdEnvironments, createdComponents }
    }

    case 'dcc_record_deployment': {
      const project = await resolveProject(args.projectId, args.projectName)
      const [envs, comps, releases] = await Promise.all([
        dccRequest(`/deployments/environments?projectId=${encodeURIComponent(project.id)}`),
        dccRequest(`/deployments/components?projectId=${encodeURIComponent(project.id)}`),
        dccRequest(`/deployments/releases?projectId=${encodeURIComponent(project.id)}`),
      ])

      const envNeedle = String(args.environmentCode).trim().toLowerCase()
      const env = envs.find(e => e.isActive && (e.code.toLowerCase() === envNeedle || e.name.toLowerCase() === envNeedle))
      if (!env) throw new Error(`Active environment '${args.environmentCode}' not found for project '${project.name}'.`)

      const compNeedle = String(args.componentName).trim().toLowerCase()
      const comp = comps.find(c => c.isActive && c.name.toLowerCase() === compNeedle)
      if (!comp) throw new Error(`Active component '${args.componentName}' not found for project '${project.name}'.`)

      const version = String(args.version).trim()
      const actor = String(args.responsiblePerson || 'Local user').trim()
      const evidenceNote = args.evidenceNote ? String(args.evidenceNote).trim() : ''
      const markVerified = args.markVerified !== false

      const normalizedNames = new Set([version.toLowerCase(), `v${version}`.toLowerCase()])
      let release = releases.find(r => r.status === 'Active' && normalizedNames.has(r.name.toLowerCase()))
      let releaseComponentId

      if (!release) {
        release = await dccRequest('/deployments/releases', {
          method: 'POST',
          body: JSON.stringify({
            projectId: project.id,
            name: version.startsWith('v') ? version : `v${version}`,
            idempotencyKey: randomUUID(),
          }),
        })
        const added = await dccRequest(`/deployments/releases/${encodeURIComponent(release.id)}/components`, {
          method: 'POST',
          body: JSON.stringify({
            projectComponentId: comp.id,
            sourceCommitSha: null,
            artifactVersion: version,
            artifactHashSha256: null,
            artifactIdentifier: null,
          }),
        })
        releaseComponentId = added.id
        await dccRequest(`/deployments/releases/${encodeURIComponent(release.id)}/status`, {
          method: 'PUT',
          body: JSON.stringify({ status: 'Active', actor, idempotencyKey: randomUUID() }),
        })
      } else {
        const existingComp = release.components.find(c => c.projectComponentId === comp.id)
        if (existingComp) {
          releaseComponentId = existingComp.id
        } else {
          const added = await dccRequest(`/deployments/releases/${encodeURIComponent(release.id)}/components`, {
            method: 'POST',
            body: JSON.stringify({
              projectComponentId: comp.id,
              sourceCommitSha: null,
              artifactVersion: version,
              artifactHashSha256: null,
              artifactIdentifier: null,
            }),
          })
          releaseComponentId = added.id
        }
      }

      const attempt = await dccRequest('/deployments/attempts', {
        method: 'POST',
        body: JSON.stringify({
          releaseComponentId,
          environmentId: env.id,
          kind: 'Standard',
          sourceCommitSha: null,
          artifactVersion: version,
          artifactHashSha256: null,
          artifactIdentifier: null,
          responsiblePerson: actor,
          notes: 'Recorded via DCC MCP assistant.',
          idempotencyKey: randomUUID(),
        }),
      })

      await dccRequest(`/deployments/attempts/${encodeURIComponent(attempt.id)}/events`, {
        method: 'POST',
        body: JSON.stringify({ kind: 'StatusChanged', declaredStatus: 'Started', actor, message: null, idempotencyKey: randomUUID() }),
      })

      await dccRequest(`/deployments/attempts/${encodeURIComponent(attempt.id)}/events`, {
        method: 'POST',
        body: JSON.stringify({ kind: 'StatusChanged', declaredStatus: 'Succeeded', actor, message: null, idempotencyKey: randomUUID() }),
      })

      let verified = false
      if (evidenceNote) {
        const evidence = await dccRequest(`/deployments/attempts/${encodeURIComponent(attempt.id)}/evidence`, {
          method: 'POST',
          body: JSON.stringify({ kind: 'Text', label: 'Operator evidence', value: evidenceNote, addedBy: actor, idempotencyKey: randomUUID() }),
        })
        if (markVerified) {
          await dccRequest(`/deployments/attempts/${encodeURIComponent(attempt.id)}/verifications`, {
            method: 'POST',
            body: JSON.stringify({
              kind: 'Manual',
              outcome: 'Approved',
              verifiedBy: actor,
              observedArtifactVersion: version,
              observedArtifactHashSha256: null,
              observedArtifactIdentifier: null,
              notes: null,
              evidenceIds: [evidence.id],
              idempotencyKey: randomUUID(),
            }),
          })
          verified = true
        }
      }

      return {
        recorded: true,
        projectName: project.name,
        releaseName: release.name,
        component: comp.name,
        environment: `${env.name} (${env.code})`,
        version,
        verified,
        attemptId: attempt.id,
      }
    }

    case 'dcc_list_alerts': {
      let projectId = args.projectId || null
      if (!projectId && args.projectName) {
        const project = await resolveProject(null, args.projectName)
        projectId = project.id
      }
      const alertPage = await dccRequest('/alerts?page=1&pageSize=50')
      const items = (alertPage.items || []).filter(item => {
        if (!args.includeResolved && item.state === 'Resolved') return false
        if (projectId && item.projectId !== projectId) return false
        return true
      })
      return { total: items.length, items }
    }

    default:
      throw new Error(`Unknown tool: ${name}`)
  }
}

function send(message) {
  process.stdout.write(`${JSON.stringify(message)}\n`)
}

const rl = createInterface({ input: process.stdin, crlfDelay: Infinity })

rl.on('line', async line => {
  const trimmed = line.trim()
  if (!trimmed) return

  let request
  try {
    request = JSON.parse(trimmed)
  } catch {
    return
  }

  const { id, method, params } = request
  if (id === undefined || id === null) {
    // Notification (e.g., notifications/initialized) — no response required.
    return
  }

  try {
    if (method === 'initialize') {
      send({
        jsonrpc: '2.0',
        id,
        result: {
          protocolVersion: '2024-11-05',
          capabilities: { tools: {} },
          serverInfo: { name: 'dcc-mcp', version: '0.1.0' },
        },
      })
      return
    }

    if (method === 'ping') {
      send({ jsonrpc: '2.0', id, result: {} })
      return
    }

    if (method === 'tools/list') {
      send({ jsonrpc: '2.0', id, result: { tools } })
      return
    }

    if (method === 'tools/call') {
      const toolName = params?.name
      const toolArgs = params?.arguments || {}
      try {
        const data = await executeTool(toolName, toolArgs)
        send({
          jsonrpc: '2.0',
          id,
          result: {
            content: [{ type: 'text', text: JSON.stringify(data, null, 2) }],
          },
        })
      } catch (toolError) {
        send({
          jsonrpc: '2.0',
          id,
          result: {
            isError: true,
            content: [{ type: 'text', text: toolError instanceof Error ? toolError.message : String(toolError) }],
          },
        })
      }
      return
    }

    send({
      jsonrpc: '2.0',
      id,
      error: { code: -32601, message: `Method not found: ${method}` },
    })
  } catch (error) {
    send({
      jsonrpc: '2.0',
      id,
      error: { code: -32603, message: error instanceof Error ? error.message : String(error) },
    })
  }
})
