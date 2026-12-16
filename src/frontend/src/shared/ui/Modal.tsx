import { useEffect, type ReactNode } from 'react'
import { CloseIcon } from './Icons'

type ModalProps = {
  open: boolean
  title: string
  eyebrow?: string
  description?: string
  closeLabel: string
  onClose: () => void
  children: ReactNode
}

export function Modal({ open, title, eyebrow, description, closeLabel, onClose, children }: ModalProps) {
  useEffect(() => {
    if (!open) return
    const handleKeyDown = (event: KeyboardEvent) => {
      if (event.key === 'Escape') onClose()
    }
    window.addEventListener('keydown', handleKeyDown)
    return () => window.removeEventListener('keydown', handleKeyDown)
  }, [open, onClose])

  if (!open) return null

  return (
    <div
      className="ui-modal-backdrop"
      role="presentation"
      onMouseDown={event => {
        if (event.target === event.currentTarget) onClose()
      }}
    >
      <div className="ui-modal" role="dialog" aria-modal="true" aria-labelledby="ui-modal-title">
        <div className="ui-modal-header">
          <div>
            {eyebrow && <p className="eyebrow">{eyebrow}</p>}
            <h2 id="ui-modal-title">{title}</h2>
            {description && <p className="ui-modal-description">{description}</p>}
          </div>
          <button type="button" className="ui-icon-btn" aria-label={closeLabel} onClick={onClose}>
            <CloseIcon size={16} />
          </button>
        </div>
        <div className="ui-modal-body">{children}</div>
      </div>
    </div>
  )
}
