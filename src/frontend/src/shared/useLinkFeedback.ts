import { useState } from 'react'

export type LinkFeedbackState = {
  scope: string
  phase: 'saving' | 'saved' | 'failed'
  target: string
  detail?: string
  removed?: boolean
}

export function useLinkFeedback() {
  const [feedback, setFeedback] = useState<LinkFeedbackState | null>(null)

  async function saveLink(scope: string, target: string, write: () => Promise<unknown>, removed = false) {
    setFeedback({ scope, target, phase: 'saving' })
    try {
      await write()
      setFeedback({ scope, target, phase: 'saved', removed })
      return true
    } catch (error) {
      const detail = error instanceof Error ? error.message : undefined
      setFeedback({ scope, target, phase: 'failed', detail })
      return false
    }
  }

  return { feedback, saveLink }
}
