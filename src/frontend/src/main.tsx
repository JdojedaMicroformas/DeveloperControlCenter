import { StrictMode } from 'react'
import { createRoot } from 'react-dom/client'
import './index.css'
import App from './App.tsx'
import { LanguageProvider } from './shared/LanguageProvider'
import { ThemeProvider } from './shared/ThemeProvider'
import { ProjectProvider } from './shared/ProjectProvider'

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <ThemeProvider>
      <LanguageProvider>
        <ProjectProvider>
          <App />
        </ProjectProvider>
      </LanguageProvider>
    </ThemeProvider>
  </StrictMode>,
)
