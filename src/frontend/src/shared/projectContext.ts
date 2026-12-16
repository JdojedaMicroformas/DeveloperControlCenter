import { createContext, useContext } from 'react'

export type GlobalProject = {
  id: string
  name: string
  description?: string | null
}

export const ProjectContext = createContext<{
  projects: GlobalProject[]
  activeProjectId: string
  activeProject: GlobalProject | null
  setActiveProjectId: (projectId: string) => void
  refreshProjects: () => Promise<void>
} | null>(null)

export function useProjectContext() {
  const context = useContext(ProjectContext)
  if (!context) throw new Error('ProjectProvider is required')
  return context
}
