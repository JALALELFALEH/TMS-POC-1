import { StrictMode } from 'react'
import { createRoot } from 'react-dom/client'
import './status.css'
import { AccessApp } from './AccessApp.tsx'
import './access.css'

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <AccessApp />
  </StrictMode>,
)
