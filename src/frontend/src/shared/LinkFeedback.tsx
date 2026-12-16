import { useLanguage } from './language'
import type { LinkFeedbackState } from './useLinkFeedback'
import './link-feedback.css'

export function LinkFeedback({ feedback, scope }: { feedback: LinkFeedbackState | null; scope: string }) {
  const { t } = useLanguage()
  const current = feedback?.scope === scope ? feedback : null
  const isError = current?.phase === 'failed'
  return <>
    <div className={`link-feedback ${current?.phase ?? ''}`} role="status">
      {current?.phase === 'saving' && t('Saving link…')}
      {current?.phase === 'saved' && t(current.removed ? 'Suggestion dismissed for {0}.' : 'Linked to {0}.', current.target)}
    </div>
    {isError && <div className="link-feedback failed" role="alert">
      <strong>{t('Could not update the link for {0}.', current.target)}</strong>
      {current.detail && <div>{current.detail}</div>}
    </div>}
  </>
}
