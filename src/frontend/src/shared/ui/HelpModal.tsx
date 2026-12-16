import { useLanguage } from '../language'
import { Modal } from './Modal'
import type { PaletteSection } from './CommandPalette'

type HelpModalProps = {
  open: boolean
  onClose: () => void
  onNavigate: (section: PaletteSection) => void
}

export function HelpModal({ open, onClose, onNavigate }: HelpModalProps) {
  const { t } = useLanguage()

  function jump(section: PaletteSection) {
    onNavigate(section)
    onClose()
  }

  const workflow: { step: string; title: string; copy: string; target: PaletteSection }[] = [
    {
      step: '01',
      title: t('Projects & repositories'),
      copy: t('Create projects, add authorized scan folders, and open repos in Explorer, VS Code, or Terminal.'),
      target: 'inventory',
    },
    {
      step: '02',
      title: t('Codex sessions'),
      copy: t('Save immutable checkpoints with templates and copy Markdown context for Codex.'),
      target: 'sessions',
    },
    {
      step: '03',
      title: `${t('Jira tasks')} · GitHub`,
      copy: t('Connect read-only Jira Cloud and GitHub App credentials (stored in Windows Credential Manager).'),
      target: 'github',
    },
    {
      step: '04',
      title: `${t('Deployments')} · ${t('SQL scripts')}`,
      copy: t('Track releases, verified artifacts, and SHA-256 SQL script revisions without remote writes.'),
      target: 'deployments',
    },
    {
      step: '05',
      title: `${t('Dashboard')} · ${t('Alerts')}`,
      copy: t('Review your Action Queue, health semaphores, and alert episodes from local cache.'),
      target: 'overview',
    },
  ]

  return (
    <Modal
      open={open}
      eyebrow="DEVELOPER CONTROL CENTER"
      title={t('Quick guide')}
      closeLabel={t('Close dialog')}
      onClose={onClose}
    >
      <div className="help-modal-content">
        <section className="help-section">
          <h3>{t('Shortcuts & tips')}</h3>
          <ul className="help-tips">
            <li>
              <kbd className="palette-kbd">Ctrl K</kbd>
              <span>{t('Open Command Palette from anywhere to jump to sections, projects, repos, or alerts.')}</span>
            </li>
            <li>
              <span className="help-badge">{t('Active project scope')}</span>
              <span>{t('Use the top Project Switcher to focus all 7 screens on a single project.')}</span>
            </li>
            <li>
              <span className="help-badge">{t('LOCAL ONLY')}</span>
              <span>{t('Always close DCC from the system tray (Exit) so SQLite releases cleanly.')}</span>
            </li>
          </ul>
        </section>

        <section className="help-section">
          <h3>{t('Recommended workflow')}</h3>
          <div className="help-workflow">
            {workflow.map(item => (
              <button
                type="button"
                className="help-step"
                key={item.step}
                onClick={() => jump(item.target)}
              >
                <span className="help-step-num">{item.step}</span>
                <span className="help-step-body">
                  <strong>{item.title}</strong>
                  <small>{item.copy}</small>
                </span>
                <span className="help-step-arrow">›</span>
              </button>
            ))}
          </div>
        </section>
      </div>
    </Modal>
  )
}
