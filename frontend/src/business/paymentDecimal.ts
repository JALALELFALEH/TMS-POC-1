// Only parsing and comparison happen in the browser. The database owns the balance.
export function cents(value: string): bigint | null {
  if (!/^[0-9]{1,15}\.[0-9]{2}$/.test(value)) return null
  const [whole, fraction] = value.split('.')
  return BigInt(whole) * 100n + BigInt(fraction)
}

export function paymentAmount(input: string) {
  const value = input.trim()
  const match = /^(\d{1,3}(?:[ \u00a0\u202f]\d{3})+|\d+)(?:([,.])(\d{1,2}))?$/.exec(value)
  if (!match) return { error: 'Saisissez un montant positif avec au plus deux décimales (ex. 1 234,50).' }
  const whole = match[1].replace(/[ \u00a0\u202f]/g, '').replace(/^0+(?=\d)/, '')
  const normalized = `${whole}.${(match[3] ?? '').padEnd(2, '0')}`
  const minor = cents(normalized)
  if (!minor || minor <= 0n || minor > 19999999978000000n || normalized.length > 18)
    return { error: 'Montant hors des limites autorisées.' }
  return { value: normalized, minor }
}

export function validPaymentDate(date: string, invoiceDate: string) {
  if (!/^\d{4}-\d{2}-\d{2}$/.test(date) || date < '2000-01-01' || date > '2099-12-31' || date < invoiceDate) return false
  const [year, month, day] = date.split('-').map(Number)
  const parsed = new Date(Date.UTC(year, month - 1, day))
  return parsed.getUTCFullYear() === year && parsed.getUTCMonth() + 1 === month && parsed.getUTCDate() === day
}
