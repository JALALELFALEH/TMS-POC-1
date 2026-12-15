import { api, ApiError } from '../accessApi'

export type CustomerInput = {
  reference: string; companyName: string; email: string; phone: string; billingAddress: string; taxIdentifier: string
}
export type Customer = { [K in keyof CustomerInput]: string | null } & {
  id: string; reference: string; companyName: string; isActive: boolean; concurrencyVersion: number
}
export type Page<T> = { page: number; pageSize: number; items: T[]; hasMore: boolean }
export type Party = Pick<Customer, 'reference' | 'companyName' | 'billingAddress' | 'taxIdentifier'>
export type Line = { description: string; quantity: string; unitPriceExcludingTax: string; taxRate: string }
export type Totals = { totalExcludingTax: string; totalTax: string; totalIncludingTax: string }
export type Invoice = Totals & {
  id: string; customerId: string; currency: 'MAD'; status: 'Draft' | 'Validated'; invoiceDate: string
  invoiceNumber: string | null; concurrencyVersion: number
}
export type InvoiceDetail = {
  invoice: Invoice
  lines: (Line & { id: string; position: number; lineTotalExcludingTax: string; lineTaxAmount: string; lineTotalIncludingTax: string })[]
  customerBillingSnapshot: Party | null
}
export type Feature = { code: string; effective: boolean; isImplemented: boolean }
export type Scope = { actor: string; tenant: string }

export function withTenantLock<T>(work: () => Promise<T>): Promise<T> {
  return navigator.locks ? navigator.locks.request('tms-p4c-tenant', work) : work()
}

export async function assertScope(scope: Scope) {
  const session = await api<{ id: string; tenant: { id: string } | null }>('/auth/me')
  if (session.id !== scope.actor || session.tenant?.id !== scope.tenant) throw new ApiError(403)
}

export async function businessWrite<T>(scope: Scope, path: string, method: string, body: unknown) {
  return withTenantLock(async () => {
    await assertScope(scope)
    return api<T>(path, method, body)
  })
}

export function query(path: string, values: Record<string, string | number>) {
  const params = new URLSearchParams()
  for (const [key, value] of Object.entries(values)) if (value !== '') params.set(key, String(value))
  return `${path}?${params}`
}
