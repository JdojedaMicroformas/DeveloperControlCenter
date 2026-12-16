import { useEffect, useRef, useState, type ReactNode } from 'react'
import { LanguageContext, type Language } from './language'

const storageKey = 'dcc.language'
const preferenceUrl = '/api/preferences/language'

function initialLanguage(): Language {
  try {
    const saved = localStorage.getItem(storageKey)
    if (saved === 'es' || saved === 'en') return saved
  } catch {
    // The browser can disable storage. The in-memory preference is still usable.
  }
  return navigator.language.toLowerCase().startsWith('es') ? 'es' : 'en'
}

export function LanguageProvider({ children }: { children: ReactNode }) {
  const [language, setCurrentLanguage] = useState(initialLanguage)
  const choice = useRef<Language | null>(null)
  const pendingSave = useRef(Promise.resolve())

  function setLanguage(next: Language) {
    choice.current = next
    setCurrentLanguage(next)
    pendingSave.current = pendingSave.current.then(() => saveLanguage(next))
  }

  useEffect(() => {
    const request = new AbortController()
    async function restoreLanguage() {
      try {
        const response = await fetch(preferenceUrl, { signal: request.signal })
        if (!response.ok) return
        const preference: { language: unknown } = await response.json()
        if (request.signal.aborted || choice.current !== null) return
        if (preference.language === 'es' || preference.language === 'en') {
          setCurrentLanguage(preference.language)
        } else if (preference.language === null) {
          const firstChoice = initialLanguage()
          pendingSave.current = pendingSave.current.then(() => saveLanguage(firstChoice))
        }
      } catch {
        // Standalone previews and older hosts can still use the browser preference.
      }
    }
    void restoreLanguage()
    return () => request.abort()
  }, [])

  useEffect(() => {
    document.documentElement.lang = language
    try {
      localStorage.setItem(storageKey, language)
    } catch {
      // The preference still applies for the current session.
    }
  }, [language])

  return <LanguageContext.Provider value={{ language, setLanguage }}>{children}</LanguageContext.Provider>
}

async function saveLanguage(language: Language) {
  try {
    await fetch(preferenceUrl, {
      method: 'PUT',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify({ language }),
    })
  } catch {
    // A temporarily unavailable host does not prevent changing the browser language.
  }
}
