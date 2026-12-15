import { StrictMode } from 'react'
import { createRoot } from 'react-dom/client'
import './status.css'
import { AccessApp } from './AccessApp.tsx'
import { scrubLegacyPaymentRecovery } from './business/paymentRecovery'
import './access.css'

try { scrubLegacyPaymentRecovery() } catch { /* Storage may be disabled by the browser. */ }

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <AccessApp />
  </StrictMode>,
)
