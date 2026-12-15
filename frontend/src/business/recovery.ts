import { api, ApiError } from '../accessApi'
import { assertScope, withTenantLock, type Invoice, type Scope } from './contracts'

export type Pending = { key: string; path: string; digest: string; version?: number }
const createPath = '/invoices'
const validatePath = /^\/invoices\/[0-9a-f-]{36}\/validate$/i

const storageKey = ({ actor, tenant }: Scope) => `tms-p4c-invoice-v1:${actor}:${tenant}`

export function pendingOperation(scope: Scope): Pending | null {
  const raw = localStorage.getItem(storageKey(scope))
  if (!raw) return null
  const value = JSON.parse(raw) as Pending
  if (!(value.path === createPath || validatePath.test(value.path)) || !/^[0-9a-f-]{36}$/.test(value.key) ||
      !/^[0-9a-f]{64}$/.test(value.digest)) throw new Error('Invalid invoice recovery record.')
  return value
}

export function recoverableBody(scope: Scope, pending: Pending): unknown {
  if (pending.version !== undefined) return { concurrencyVersion: pending.version }
  const saved = sessionStorage.getItem(`${storageKey(scope)}:${pending.key}`)
  return saved ? JSON.parse(saved) as unknown : undefined
}

async function digestOf(body: string) {
  const bytes = await crypto.subtle.digest('SHA-256', new TextEncoder().encode(body))
  return Array.from(new Uint8Array(bytes), byte => byte.toString(16).padStart(2, '0')).join('')
}

export class RecoveryMismatch extends Error {}

export function sendInvoice(scope: Scope, path: string, body: unknown, version?: number) {
  return withTenantLock(async () => {
    await assertScope(scope)
    const payload = JSON.stringify(body)
    const digest = await digestOf(payload)
    const existing = pendingOperation(scope)
    if (existing && (existing.path !== path || existing.digest !== digest)) throw new RecoveryMismatch()
    const pending = existing ?? { key: crypto.randomUUID(), path, digest, version }
    const marker = storageKey(scope)
    const bodyKey = `${marker}:${pending.key}`
    if (!existing) localStorage.setItem(marker, JSON.stringify(pending))
    // Keep the editable financial payload in the initiating tab only, and only until resolution.
    if (version === undefined) sessionStorage.setItem(bodyKey, payload)
    try {
      const receipt = await api<Invoice>(path, 'POST', body, { key: pending.key })
      localStorage.removeItem(marker)
      sessionStorage.removeItem(bodyKey)
      return receipt
    } catch (error) {
      if (!existing && error instanceof ApiError && error.status < 500 && error.status !== 408 &&
          !error.title.includes('idempotency key')) {
        localStorage.removeItem(marker)
        sessionStorage.removeItem(bodyKey)
      }
      throw error
    }
  })
}
