import { api, ApiError } from '../accessApi'
import { assertScope, withTenantLock, type Scope } from './contracts'
import type { Payment, PaymentInput } from './Payments'

type PendingPayment = {
  key: string
  invoiceId: string
  body: PaymentInput
  actor: string
  tenant: string
}
const uuid = /^[0-9a-f]{8}(?:-[0-9a-f]{4}){3}-[0-9a-f]{12}$/i
const store = (scope: Scope) => `tms-p5b-payment-v1:${scope.actor}:${scope.tenant}`
export class PaymentPendingConflict extends Error {}

export function pendingPayment(scope: Scope): PendingPayment | null {
  const saved = localStorage.getItem(store(scope))
  if (!saved) return null
  const record = JSON.parse(saved) as PendingPayment
  const body = record.body
  if (record.actor !== scope.actor || record.tenant !== scope.tenant ||
      !uuid.test(record.key) || !uuid.test(record.invoiceId) ||
      !body || !/^\d{1,15}\.\d{2}$/.test(body.amount) || body.currency !== 'MAD' ||
      !/^\d{4}-\d{2}-\d{2}$/.test(body.paymentDate) ||
      !['Cash', 'BankTransfer', 'Cheque', 'Card', 'Other'].includes(body.paymentMethod) ||
      (body.externalReference?.length ?? 0) > 100 || (body.notes?.length ?? 0) > 500) {
    throw new PaymentPendingConflict()
  }
  return record
}

export async function sendPayment(scope: Scope, invoiceId: string, body: PaymentInput, recovery = false): Promise<Payment> {
  return withTenantLock(async () => {
    await assertScope(scope)
    const existing = pendingPayment(scope)
    if (existing && (!recovery || existing.invoiceId !== invoiceId || JSON.stringify(existing.body) !== JSON.stringify(body)))
      throw new PaymentPendingConflict()
    if (recovery && !existing) throw new PaymentPendingConflict()
    const pending = existing ?? { key: crypto.randomUUID(), invoiceId, body, ...scope }
    if (!existing) localStorage.setItem(store(scope), JSON.stringify(pending))
    try {
      const payment = await api<Payment>(`/invoices/${invoiceId}/payments`, 'POST', body, { key: pending.key })
      await assertScope(scope)
      localStorage.removeItem(store(scope))
      return payment
    } catch (error) {
      // A 500, transport failure, revoked session, or changed entitlement cannot prove rollback.
      if (error instanceof ApiError && error.status < 500 &&
          ![401, 403, 408, 429].includes(error.status) &&
          !error.title.toLowerCase().includes('idempotency key')) {
        localStorage.removeItem(store(scope))
      }
      throw error
    }
  })
}
