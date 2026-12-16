import { useState, type ReactNode } from 'react'
import { useLanguage } from '../language'

type Block =
  | { kind: 'heading'; level: 1 | 2 | 3; text: string }
  | { kind: 'code'; language: string; code: string }
  | { kind: 'list'; items: { text: string; checked?: boolean }[] }
  | { kind: 'paragraph'; text: string }

/**
 * Pure React Markdown renderer with zero active HTML or clickable links.
 * Compliant with DCC security rules: all content is rendered as React text nodes.
 */
export function SafeMarkdown({ content }: { content: string }) {
  const blocks = parseBlocks(content)
  return (
    <div className="safe-md">
      {blocks.map((block, index) => {
        if (block.kind === 'heading') {
          if (block.level === 1) return <h3 key={index}>{renderInline(block.text)}</h3>
          if (block.level === 2) return <h4 key={index}>{renderInline(block.text)}</h4>
          return <h5 key={index}>{renderInline(block.text)}</h5>
        }
        if (block.kind === 'code') {
          return <CodeBlock key={index} language={block.language} code={block.code} />
        }
        if (block.kind === 'list') {
          return (
            <ul key={index}>
              {block.items.map((item, itemIdx) => (
                <li key={itemIdx} className={item.checked !== undefined ? 'safe-md-task' : undefined}>
                  {item.checked !== undefined && (
                    <span className={`safe-md-check ${item.checked ? 'done' : ''}`} aria-hidden="true">
                      {item.checked ? '✓' : ''}
                    </span>
                  )}
                  <span>{renderInline(item.text)}</span>
                </li>
              ))}
            </ul>
          )
        }
        return <p key={index}>{renderInline(block.text)}</p>
      })}
    </div>
  )
}

function CodeBlock({ language, code }: { language: string; code: string }) {
  const { t } = useLanguage()
  const [copied, setCopied] = useState(false)

  async function handleCopy() {
    try {
      await navigator.clipboard.writeText(code)
      setCopied(true)
      window.setTimeout(() => setCopied(false), 1800)
    } catch {
      // Ignore clipboard failures in restricted contexts.
    }
  }

  return (
    <div className="safe-md-code">
      <div className="safe-md-code-head">
        <span>{language || 'text'}</span>
        <button type="button" onClick={() => void handleCopy()}>
          {copied ? t('Copied') : t('Copy')}
        </button>
      </div>
      <pre>
        <code>{code}</code>
      </pre>
    </div>
  )
}

function parseBlocks(raw: string): Block[] {
  const lines = raw.replace(/\r\n/g, '\n').split('\n')
  const blocks: Block[] = []
  let i = 0

  while (i < lines.length) {
    const line = lines[i]
    const trimmed = line.trim()

    if (!trimmed) {
      i++
      continue
    }

    const fence = /^```([a-zA-Z0-9_-]*)\s*$/.exec(trimmed)
    if (fence) {
      const codeLines: string[] = []
      i++
      while (i < lines.length && !/^```\s*$/.test(lines[i].trim())) {
        codeLines.push(lines[i])
        i++
      }
      if (i < lines.length) i++
      blocks.push({ kind: 'code', language: fence[1] ?? '', code: codeLines.join('\n') })
      continue
    }

    const heading = /^(#{1,3})\s+(.+)$/.exec(trimmed)
    if (heading) {
      blocks.push({ kind: 'heading', level: heading[1].length as 1 | 2 | 3, text: heading[2] })
      i++
      continue
    }

    if (/^[-*]\s+/.test(trimmed)) {
      const items: { text: string; checked?: boolean }[] = []
      while (i < lines.length && /^[-*]\s+/.test(lines[i].trim())) {
        const body = lines[i].trim().replace(/^[-*]\s+/, '')
        const task = /^\[([ xX])\]\s+(.*)$/.exec(body)
        if (task) {
          items.push({ checked: task[1].toLowerCase() === 'x', text: task[2] })
        } else {
          items.push({ text: body })
        }
        i++
      }
      blocks.push({ kind: 'list', items })
      continue
    }

    const paragraphLines: string[] = [line]
    i++
    while (
      i < lines.length &&
      lines[i].trim() !== '' &&
      !/^(#{1,3}\s+|[-*]\s+|```)/.test(lines[i].trim())
    ) {
      paragraphLines.push(lines[i])
      i++
    }
    blocks.push({ kind: 'paragraph', text: paragraphLines.join('\n') })
  }

  return blocks
}

function renderInline(text: string): ReactNode[] {
  const parts: ReactNode[] = []
  const pattern = /(`[^`]+`|\*\*[^*]+\*\*)/g
  let lastIndex = 0
  let match: RegExpExecArray | null

  while ((match = pattern.exec(text)) !== null) {
    if (match.index > lastIndex) {
      parts.push(text.slice(lastIndex, match.index))
    }
    const token = match[0]
    if (token.startsWith('`')) {
      parts.push(<code key={match.index}>{token.slice(1, -1)}</code>)
    } else {
      parts.push(<strong key={match.index}>{token.slice(2, -2)}</strong>)
    }
    lastIndex = match.index + token.length
  }

  if (lastIndex < text.length) {
    parts.push(text.slice(lastIndex))
  }

  return parts
}
