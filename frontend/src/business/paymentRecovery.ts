import { api, ApiError } from '../accessApi'
import { assertScope, withTenantLock, type Scope } from './contracts'
import type { Payment, PaymentInput } from './Payments'

type PendingPayment = {
  key: string
  invoiceId: string
  body?: PaymentInput
  actor: string
  tenant: string
}
const uuid = /^[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}$/i
const prefix = 'tms-p5b-payment-v1:'
const store = (scope: Scope) => `${prefix}${scope.actor}:${scope.tenant}`
const bodyKey = (scope: Scope, key: string) => `${store(scope)}:${key}`
export class PaymentPendingConflict extends Error {}

// Scrub legacy payloads without discarding the duplicate-posting guard.
export function scrubLegacyPaymentRecovery() {
  for (const name of Object.keys(localStorage).filter(name => name.startsWith(prefix))) {
    try {
      const record = JSON.parse(localStorage.getItem(name) ?? 'null') as PendingPayment | null
      if (record && typeof record === 'object' && !('body' in record)) continue
      const marker = record && [record.key, record.invoiceId, record.actor, record.tenant]
        .every(value => typeof value === 'string' && uuid.test(value))
        ? { key: record.key, invoiceId: record.invoiceId, actor: record.actor, tenant: record.tenant }
        : {}
      localStorage.setItem(name, JSON.stringify(marker))
    } catch (error) {
      if (!(error instanceof SyntaxError)) throw error
      localStorage.setItem(name, '{}')
    }
  }
}

export function pendingPayment(scope: Scope): PendingPayment | null {
  const saved = localStorage.getItem(store(scope))
  if (!saved) return null
  const record = JSON.parse(saved) as PendingPayment
  if (record.actor !== scope.actor || record.tenant !== scope.tenant ||
      !uuid.test(record.key) || !uuid.test(record.invoiceId)) throw new PaymentPendingConflict()
  const payload = sessionStorage.getItem(bodyKey(scope, record.key))
  if (!payload) return { ...record, body: undefined }
  const body = JSON.parse(payload) as PaymentInput
  if (!body || !/^\d{1,15}\.\d{2}$/.test(body.amount) || body.currency !== 'MAD' ||
      !/^\d{4}-\d{2}-\d{2}$/.test(body.paymentDate) ||
      !['Cash', 'BankTransfer', 'Cheque', 'Card', 'Other'].includes(body.paymentMethod) ||
      (body.externalReference?.length ?? 0) > 100 || (body.notes?.length ?? 0) > 500) {
    throw new PaymentPendingConflict()
  }
  return { ...record, body }
}

export async function sendPayment(scope: Scope, invoiceId: string, body: PaymentInput, recovery = false): Promise<Payment> {
  return withTenantLock(async () => {
    await assertScope(scope)
    const existing = pendingPayment(scope)
    if (existing && (!recovery || existing.invoiceId !== invoiceId || JSON.stringify(existing.body) !== JSON.stringify(body)))
      throw new PaymentPendingConflict()
    if (recovery && !existing) throw new PaymentPendingConflict()
    const pending = existing ?? { key: crypto.randomUUID(), invoiceId, ...scope }
    const clear = () => {
      sessionStorage.removeItem(bodyKey(scope, pending.key))
      localStorage.removeItem(store(scope))
    }
    if (!existing) {
      localStorage.setItem(store(scope), JSON.stringify(pending))
      try {
        sessionStorage.setItem(bodyKey(scope, pending.key), JSON.stringify(body))
      } catch (error) {
        clear()
        throw error
      }
    }
    try {
      const payment = await api<Payment>(`/invoices/${invoiceId}/payments`, 'POST', body, { key: pending.key })
      await assertScope(scope)
      clear()
      return payment
    } catch (error) {
      // A 500, transport failure, revoked session, or changed entitlement cannot prove rollback.
      if (error instanceof ApiError && error.status < 500 &&
          ![401, 403, 408, 429].includes(error.status) &&
          !error.title.toLowerCase().includes('idempotency key')) {
        clear()
      }
      throw error
    }
  })
}
