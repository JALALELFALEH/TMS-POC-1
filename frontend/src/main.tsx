import { StrictMode } from 'react'
import { createRoot } from 'react-dom/client'
import './status.css'
import StatusPage from './StatusPage.tsx'

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <StatusPage />
  </StrictMode>,
)
