import { createContext, useContext } from 'react'
import { messages } from './messages'

export type Language = 'es' | 'en'
type Translate = (message: string, ...values: (string | number | null | undefined)[]) => string

function translator(language: Language): Translate {
  return (message, ...values) => {
    const pair = Object.hasOwn(messages, message) ? messages[message] : undefined
    const translated = pair?.[language === 'en' ? 0 : 1] ?? message
    return values.length === 0
      ? translated
      : translated.replace(/\{(\d+)\}/g, (placeholder, index: string) =>
        Number(index) < values.length ? String(values[Number(index)] ?? '') : placeholder)
  }
}

const translate = { en: translator('en'), es: translator('es') }
const locales = { en: 'en-US', es: 'es-MX' }
export const LanguageContext = createContext<{
  language: Language
  setLanguage: (language: Language) => void
} | null>(null)

export function useLanguage() {
  const context = useContext(LanguageContext)
  if (!context) throw new Error('LanguageProvider is required')
  const { language, setLanguage } = context
  return { language, setLanguage, t: translate[language], locale: locales[language] }
}
