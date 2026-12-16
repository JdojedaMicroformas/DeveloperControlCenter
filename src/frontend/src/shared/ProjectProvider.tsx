import { useCallback, useEffect, useMemo, useState, type ReactNode } from 'react'
import { ProjectContext, type GlobalProject } from './projectContext'

const storageKey = 'dcc.activeProjectId'

function initialProjectId(): string {
  try {
    return localStorage.getItem(storageKey) ?? ''
  } catch {
    return ''
  }
}

export function ProjectProvider({ children }: { children: ReactNode }) {
  const [projects, setProjects] = useState<GlobalProject[]>([])
  const [activeProjectId, setActiveProjectIdState] = useState<string>(initialProjectId)

  const refreshProjects = useCallback(async () => {
    try {
      const response = await fetch('/api/projects')
      if (!response.ok) return
      const rows = (await response.json()) as GlobalProject[]
      if (!Array.isArray(rows)) return
      setProjects(rows)
      setActiveProjectIdState(current => {
        if (!current) return ''
        return rows.some(project => project.id === current) ? current : ''
      })
    } catch {
      // Ignore network errors while API is unavailable.
    }
  }, [])

  useEffect(() => {
    const timer = window.setTimeout(() => {
      void refreshProjects()
    }, 0)
    return () => window.clearTimeout(timer)
  }, [refreshProjects])

  const setActiveProjectId = useCallback((nextId: string) => {
    setActiveProjectIdState(nextId)
    try {
      if (nextId) localStorage.setItem(storageKey, nextId)
      else localStorage.removeItem(storageKey)
    } catch {
      // Ignore storage errors.
    }
  }, [])

  const activeProject = useMemo(
    () => projects.find(project => project.id === activeProjectId) ?? null,
    [projects, activeProjectId],
  )

  return (
    <ProjectContext.Provider
      value={{
        projects,
        activeProjectId,
        activeProject,
        setActiveProjectId,
        refreshProjects,
      }}
    >
      {children}
    </ProjectContext.Provider>
  )
}
