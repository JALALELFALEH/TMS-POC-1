const rules = {
  quantity: { scale: 3, ceiling: 999999999n, minimum: 1n, label: 'Quantité' },
  unitPriceExcludingTax: { scale: 4, ceiling: 9999999999n, minimum: 0n, label: 'Prix HT' },
  taxRate: { scale: 2, ceiling: 10000n, minimum: 0n, label: 'Taux de TVA' },
}

export type DecimalField = keyof typeof rules
export function decimalInput(field: DecimalField, input: string) {
  const { scale, minimum, ceiling, label } = rules[field]
  const value = input.replace(',', '.')
  if (value.length > 18 || !new RegExp(`^[0-9]+(?:\\.[0-9]{1,${scale}})?$`).test(value)) {
    return { error: `${label} : saisissez un montant avec au plus ${scale} décimales.` }
  }
  const [whole, fraction = ''] = value.split('.')
  const scaled = BigInt(whole + fraction.padEnd(scale, '0'))
  return scaled < minimum || scaled > ceiling ? { error: `${label} : valeur hors limites.` } : { value }
}

export function mad(value: string) {
  const match = /^([0-9]+)\.([0-9]{2})$/.exec(value)
  if (!match) return '—'
  return `${match[1].replace(/\B(?=(\d{3})+(?!\d))/g, '\u202f')},${match[2]}\u00a0MAD`
}
