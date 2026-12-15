import assert from 'node:assert/strict'
import { execFileSync } from 'node:child_process'
import { randomUUID } from 'node:crypto'
import { mkdir, writeFile } from 'node:fs/promises'
import { resolve } from 'node:path'
import { chromium } from 'playwright'

const origin = 'http://127.0.0.1:5690'
const A = '10000000-0000-4000-8000-000000000001'
const B = '10000000-0000-4000-8000-000000000002'
const db = 'tmspro_poc01_p5a_test'
const pg = 'tms-pro-poc-01-p5b-postgres-1'
const docker = ['--context', 'desktop-linux']
const results = resolve(process.env.POC_P5B_ARTIFACTS ?? '../.git/p5b/pu')
const report = []
const run = randomUUID().slice(0, 8)
const date = '2026-04-15'
let browser, platform, admin, peer
const fixture = alias => {
  const value = process.env[`POC_SEED_${alias.replaceAll('-', '_').toUpperCase()}_PASSWORD`]
  assert.ok(value, `Missing fictional fixture for ${alias}`)
  return value
}
async function request(context, path, method = 'GET', body, key) {
  const headers = {}
  if (method !== 'GET') {
    const csrf = await context.request.get(`${origin}/api/v1/auth/csrf`)
    assert.equal(csrf.status(), 200)
    headers['X-CSRF-TOKEN'] = (await csrf.json()).token
  }
  if (key) headers['Idempotency-Key'] = key
  return context.request.fetch(`${origin}/api/v1${path}`, { method, data: body, headers })
}
async function json(context, path, expected = 200, method = 'GET', body, key) {
  const response = await request(context, path, method, body, key)
  assert.equal(response.status(), expected, `${method} ${path}: ${response.status()}`)
  return expected === 204 ? null : response.json()
}
async function login(alias, password = fixture(alias)) {
  const context = await browser.newContext({ viewport: { width: 1440, height: 900 } })
  await json(context, '/auth/login', 204, 'POST', { email: `${alias}@example.test`, password })
  if (alias !== 'platform') await json(context, '/auth/select-tenant', 204, 'POST',
    { tenantId: alias === 'admin-b' ? B : A })
  return context
}
async function signIn(page, alias, password = fixture(alias)) {
  await page.goto(`${origin}/#/login`)
  await page.getByLabel('Email', { exact: true }).fill(`${alias}@example.test`)
  await page.getByLabel('Mot de passe').fill(password)
  await page.getByRole('button', { name: 'Se connecter', exact: true }).click()
  await page.getByRole('heading', { name: 'Tableau de bord' }).waitFor()
  if (alias === 'admin-a') {
    await json(page.context(), '/auth/select-tenant', 204, 'POST', { tenantId: A })
    await page.reload()
  }
}
function sql(command) {
  return execFileSync('docker', [...docker, 'exec', pg, 'psql', '-XAt', '-v', 'ON_ERROR_STOP=1',
    '-U', 'tmspro_poc_bootstrap', '-d', db, '-c', command], { encoding: 'utf8' }).trim()
}
function count(id) {
  assert.match(id, /^[0-9a-f-]{36}$/i)
  return sql(`SELECT count(*)||':'||coalesce(sum("Amount"),0) FROM tmspro.payments WHERE "TenantId"='${A}' AND "InvoiceId"='${id}'`)
}
function evidence(id) {
  assert.match(id, /^[0-9a-f-]{36}$/i)
  return sql(`SELECT (SELECT count(*) FROM tmspro.payments p WHERE p."Id"='${id}'),` +
    `(SELECT count(*) FROM tmspro.payment_idempotency r WHERE r."PaymentId"='${id}'),` +
    `(SELECT count(*) FROM tmspro.audit_log a WHERE a."TargetId"='${id}' AND a."Action"='payment.create' AND a."Outcome"='success')`)
}
function integrity() {
  return sql(`SELECT count(*) FROM (SELECT i."Id" FROM tmspro.invoices i JOIN tmspro.payments p
    ON p."TenantId"=i."TenantId" AND p."InvoiceId"=i."Id"
    GROUP BY i."TenantId",i."Id",i."TotalIncludingTax",i."Status"
    HAVING sum(p."Amount")>i."TotalIncludingTax" OR i."Status"<>'Validated') x`)
}
async function restoreInterruptedDatabase(wasStopped) {
  if (wasStopped) execFileSync('docker', [...docker, 'start', pg])
  for (let i = 0; i < 40; i++) {
    try {
      sql('SELECT 1')
      sql('DROP TRIGGER pu_interrupt ON tmspro.payments; DROP FUNCTION tmspro.pu_interrupt()')
      return
    } catch (error) {
      if (i === 39) throw error
      await new Promise(resolve => setTimeout(resolve, 250))
    }
  }
}
async function grant(tenant, feature, enabled) {
  const path = `/admin/tenants/${tenant}/features`
  const row = (await json(platform, path)).find(item => item.definition.code === feature)
  if (row.configured !== enabled) await json(platform, `${path}/${feature}`, 200, 'PUT', { enabled, version: row.version })
}
async function newCustomer(owner = admin) {
  return json(owner, '/clients', 201, 'POST', { reference: `PU-${run}-${randomUUID().slice(0, 7)}`,
    companyName: `Client PU ${run}` })
}
async function newInvoice(customer, total = '10000', draft = false, owner = admin) {
  const row = await json(owner, '/invoices', 201, 'POST', { customerId: customer.id, currency: 'MAD', invoiceDate: date,
    lines: [{ description: 'Service fictif', quantity: '1', unitPriceExcludingTax: total, taxRate: '0' }] }, randomUUID())
  return draft ? row : json(owner, `/invoices/${row.id}/validate`, 200, 'POST', { concurrencyVersion: 1 }, randomUUID())
}
const paymentBody = (amount = '10000') => ({
  amount, currency: 'MAD', paymentDate: date, paymentMethod: 'BankTransfer', externalReference: null, notes: null,
})
const goto = (page, path) => page.goto(`${origin}/#${path}`)
const button = (page, name) => page.getByRole('button', { name, exact: true })
const screenshot = (page, name) => page.screenshot({ path: resolve(results, `${name}.png`), fullPage: true })
async function step(id, work) {
  try {
    await work()
    report.push({ id, result: 'PASS' })
    console.log(`${id} PASS`)
  } catch (error) {
    report.push({ id, result: 'FAIL', detail: String(error.message) })
    console.error(`${id} FAIL: ${error.message}`)
    throw error
  } finally { await writeFile(resolve(results, 'results.json'), JSON.stringify(report, null, 2)) }
}
async function begin(page, invoice, customerId = '') {
  const path = `/payments/new?invoiceId=${invoice.id}${customerId ? `&customerId=${customerId}` : ''}`
  if (page.url() === `${origin}/#${path}`) await page.reload()
  else await goto(page, path)
  await page.getByRole('heading', { name: 'Enregistrer un règlement' }).waitFor()
  try { await page.getByLabel('Solde confirmé par le serveur').waitFor() }
  catch (error) { throw new Error(`${error.message}\nPage: ${(await page.locator('main').innerText()).slice(0, 1800)}`) }
}
async function confirm(page, amount, invoice) {
  await page.getByRole('textbox', { name: 'Montant (MAD) *' }).fill(amount)
  await button(page, 'Vérifier et confirmer').click()
  await page.getByRole('group', { name: 'Confirmer le règlement' }).waitFor()
  const group = page.getByRole('group', { name: 'Confirmer le règlement' })
  assert.ok((await group.innerText()).includes(invoice.invoiceNumber))
}
async function save(page) {
  const response = page.waitForResponse(r => r.url().includes('/payments') && r.request().method() === 'POST')
  await button(page, 'Enregistrer définitivement').click()
  const committed = await response
  await page.getByText('Règlement confirmé par le serveur :', { exact: false }).waitFor()
  return committed.json()
}

await mkdir(results, { recursive: true })
try {
  browser = await chromium.launch({ executablePath: process.env.POC_CHROME_PATH })
  platform = await login('platform')
  for (const tenant of [A, B]) for (const feature of ['INVOICING', 'PAYMENTS', 'PARTIAL_PAYMENTS'])
    await grant(tenant, feature, true)
  admin = await login('admin-a')
  peer = await login('admin-a')
  const context = await browser.newContext({ viewport: { width: 1440, height: 900 } })
  const page = await context.newPage()
  page.setDefaultTimeout(12000)
  await signIn(page, 'admin-a')
  const customer = await newCustomer()
  const invoice = await newInvoice(customer)
  await step('PU01', async () => {
    await goto(page, '/payments')
    await page.getByRole('heading', { name: 'Règlements', exact: true }).waitFor()
    await page.getByRole('table', { name: 'Règlements' }).waitFor()
    await screenshot(page, 'liste-reglements')
  })
  await step('PU02', async () => {
    await page.getByRole('combobox', { name: 'Mode de règlement' }).selectOption('BankTransfer')
    await button(page, 'Filtrer les règlements').click()
    await page.getByRole('table', { name: 'Règlements' }).waitFor()
    await button(page, 'Suivante').click()
    await page.getByText('Page 2').waitFor()
    const response = await json(admin, '/payments?paymentMethod=BankTransfer&page=2&pageSize=25')
    assert.equal(response.page, 2)
  })
  await step('PU03', async () => {
    await goto(page, '/payments')
    await page.getByRole('table', { name: 'Règlements' }).waitFor()
    await page.getByRole('table', { name: 'Règlements' }).getByRole('link', { name: 'Consulter' }).first().click()
    await page.getByRole('heading', { name: 'Règlement enregistré' }).waitFor()
    assert.ok((await page.locator('main').innerText()).includes('définitif'))
  })
  await step('PU04', async () => {
    await goto(page, `/invoices/${invoice.id}`)
    await page.getByLabel('Solde confirmé par le serveur').waitFor()
    await page.getByText('Non réglée').waitFor()
    await screenshot(page, 'facture-solde-non-reglee')
    assert.equal((await json(admin, `/invoices/${invoice.id}/payment-summary`)).outstandingBalance, '10000.00')
  })
  await step('PU05', async () => {
    await page.getByRole('link', { name: 'Enregistrer un règlement' }).click()
    await button(page, 'Régler le solde total').click()
    await button(page, 'Vérifier et confirmer').click()
    await page.getByRole('group', { name: 'Confirmer le règlement' }).waitFor()
    await screenshot(page, 'confirmation-reglement')
    const posted = await save(page)
    assert.equal(evidence(posted.id), '1|1|1')
    assert.equal(count(invoice.id), '1:10000.00')
    await goto(page, `/invoices/${invoice.id}`)
    await page.getByText('Réglée', { exact: true }).waitFor()
    await screenshot(page, 'facture-reglee')
  })
  const part = await newInvoice(customer)
  await step('PU06', async () => {
    await begin(page, part)
    await confirm(page, '1 500,00', await json(admin, `/invoices/${part.id}`).then(row => row.invoice))
    await screenshot(page, 'formulaire-reglement')
    const posted = await save(page)
    assert.equal(posted.amount, '1500.00')
    assert.equal(count(part.id), '1:1500.00')
    await goto(page, `/invoices/${part.id}`)
    await page.getByText('Partiellement réglée').waitFor()
    await screenshot(page, 'facture-partiellement-reglee')
  })
  await step('PU07', async () => {
    await begin(page, part)
    await confirm(page, '0,10', await json(admin, `/invoices/${part.id}`).then(row => row.invoice))
    await save(page)
    assert.equal(count(part.id), '2:1500.10')
    assert.equal((await json(admin, `/invoices/${part.id}/payments`)).items.length, 2)
  })
  await step('PU08', async () => {
    await begin(page, part)
    await button(page, 'Régler le solde total').click()
    await button(page, 'Vérifier et confirmer').click()
    await save(page)
    assert.equal((await json(admin, `/invoices/${part.id}/payment-summary`)).outstandingBalance, '0.00')
    assert.equal(count(part.id), '3:10000.00')
  })
  const fromCustomer = await newInvoice(customer, '2000')
  await step('PU09', async () => {
    await goto(page, `/clients/${customer.id}`)
    await page.getByRole('heading', { name: customer.companyName }).waitFor()
    await page.getByRole('link', { name: 'Enregistrer un règlement' }).click()
    await page.getByLabel('Facture validée').selectOption(fromCustomer.id)
    await page.getByLabel('Solde confirmé par le serveur').waitFor()
    await confirm(page, '500,00', (await json(admin, `/invoices/${fromCustomer.id}`)).invoice)
    const posted = await save(page)
    assert.equal(count(fromCustomer.id), '1:500.00')
    assert.equal(evidence(posted.id), '1|1|1')
  })
  const invalidInvoice = await newInvoice(customer, '2000')
  await step('PU10', async () => {
    await begin(page, invalidInvoice)
    for (const value of ['0', '-1']) {
      await page.getByRole('textbox', { name: 'Montant (MAD) *' }).fill(value)
      await button(page, 'Vérifier et confirmer').click()
      await page.getByText(/Montant hors des limites|Saisissez un montant positif/).waitFor()
      assert.equal(await page.getByRole('group', { name: 'Confirmer le règlement' }).count(), 0)
    }
    assert.equal(count(invalidInvoice.id), '0:0')
  })
  await step('PU11', async () => {
    await page.getByRole('textbox', { name: 'Montant (MAD) *' }).fill('1,001')
    await button(page, 'Vérifier et confirmer').click()
    await page.getByText('au plus deux décimales', { exact: false }).waitFor()
    assert.equal(count(invalidInvoice.id), '0:0')
  })
  await step('PU12', async () => {
    await confirm(page, '0,30', (await json(admin, `/invoices/${invalidInvoice.id}`)).invoice)
    const posted = await save(page)
    assert.equal(posted.amount, '0.30')
    assert.equal(count(invalidInvoice.id), '1:0.30')
  })
  await step('PU13', async () => {
    await begin(page, invalidInvoice)
    await page.getByRole('textbox', { name: 'Montant (MAD) *' }).fill('2 000,00')
    await button(page, 'Vérifier et confirmer').click()
    await page.getByText('supérieur au reste', { exact: false }).waitFor()
    await json(admin, `/invoices/${invalidInvoice.id}/payments`, 409, 'POST', paymentBody('2000'), randomUUID())
    assert.equal(count(invalidInvoice.id), '1:0.30')
  })
  await step('PU14', async () => {
    const draft = await newInvoice(customer, '100', true)
    await goto(page, `/invoices/${draft.id}`)
    await page.getByRole('heading', { name: 'Facture brouillon' }).waitFor()
    assert.equal(await page.getByText('Reste à payer').count(), 0)
    assert.equal(await page.getByRole('link', { name: 'Enregistrer un règlement' }).count(), 0)
    await json(admin, `/invoices/${draft.id}/payments`, 409, 'POST', paymentBody('1'), randomUUID())
  })
  await step('PU15', async () => {
    const zero = await newInvoice(customer, '0')
    await goto(page, `/invoices/${zero.id}`)
    await page.getByText('Réglée', { exact: true }).waitFor()
    assert.equal(await page.getByRole('link', { name: 'Enregistrer un règlement' }).count(), 0)
    await json(admin, `/invoices/${zero.id}/payments`, 409, 'POST', paymentBody('1'), randomUUID())
  })
  await step('PU16', async () => {
    const once = await newInvoice(customer, '10')
    await begin(page, once)
    await confirm(page, '10', (await json(admin, `/invoices/${once.id}`)).invoice)
    const pending = button(page, 'Enregistrer définitivement')
    const received = page.waitForResponse(r => r.request().method() === 'POST' &&
      r.url().endsWith(`/invoices/${once.id}/payments`))
    await Promise.all([pending.click(), pending.click({ timeout: 1000 }).catch(() => {})])
    const posted = await (await received).json()
    assert.equal(count(once.id), '1:10.00')
    assert.equal(evidence(posted.id), '1|1|1')
  })
  async function loseResponse(invoice) {
    await begin(page, invoice)
    await confirm(page, '10', (await json(admin, `/invoices/${invoice.id}`)).invoice)
    await page.route(`**/api/v1/invoices/${invoice.id}/payments`, async route => {
      const result = await route.fetch()
      assert.equal(result.status(), 201)
      await route.abort('failed')
    }, { times: 1 })
    await button(page, 'Enregistrer définitivement').click()
    await page.getByRole('link', { name: 'Vérifier le règlement incertain' }).waitFor()
    const { key, markerFields, tabHasPayload } = await page.evaluate(() => {
      const name = Object.keys(localStorage).find(item => item.startsWith('tms-p5b-payment-v1:'))
      const marker = JSON.parse(localStorage.getItem(name))
      return {
        key: marker.key, markerFields: Object.keys(marker).sort(),
        tabHasPayload: JSON.parse(sessionStorage.getItem(`${name}:${marker.key}`))?.amount === '10.00',
      }
    })
    assert.match(key, /^[0-9a-f-]{36}$/)
    assert.deepEqual(markerFields, ['actor', 'invoiceId', 'key', 'tenant'])
    assert.equal(tabHasPayload, true)
    return key
  }
  await step('PU17', async () => {
    const lost = await newInvoice(customer, '100')
    const key = await loseResponse(lost)
    assert.equal(count(lost.id), '1:10.00')
    await page.getByRole('link', { name: 'Vérifier le règlement incertain' }).click()
    await page.getByRole('heading', { name: 'Reprise de règlement' }).waitFor()
    await button(page, 'Reprendre explicitement avec la clé d’origine').click()
    await page.getByText('Règlement confirmé :', { exact: false }).waitFor()
    const item = (await json(admin, `/invoices/${lost.id}/payments`)).items[0]
    assert.equal(evidence(item.id), '1|1|1')
    assert.equal(count(lost.id), '1:10.00')
    assert.equal(sql(`SELECT count(*) FROM tmspro.payment_idempotency WHERE "Key"='${key}'`), '1')
  })
  await step('PU18', async () => {
    const lost = await newInvoice(customer, '100')
    const key = await loseResponse(lost)
    const other = await context.newPage()
    await goto(other, '/payments/recovery')
    await other.getByText('La demande initiale n’est pas disponible', { exact: false }).waitFor()
    assert.equal(await button(other, 'Reprendre explicitement avec la clé d’origine').count(), 0)
    await other.close()
    const name = await page.evaluate(() => Object.keys(localStorage).find(item => item.startsWith('tms-p5b-payment-v1:')))
    await page.reload()
    await goto(page, '/payments/recovery')
    await page.getByText('Résultat non confirmé', { exact: false }).waitFor()
    await button(page, 'Reprendre explicitement avec la clé d’origine').click()
    await page.getByText('Règlement confirmé :', { exact: false }).waitFor()
    assert.equal(count(lost.id), '1:10.00')
    assert.equal(await page.evaluate(([name, key]) =>
      localStorage.getItem(name) === null && sessionStorage.getItem(`${name}:${key}`) === null, [name, key]), true)
    const [, actor, tenant] = name.split(':')
    const legacy = { actor, tenant, key, invoiceId: lost.id }
    await page.evaluate(([name, legacy]) => localStorage.setItem(name, JSON.stringify({
      ...legacy, body: { notes: 'Fictional legacy note', externalReference: 'LEGACY-REF', amount: '10.00' },
    })), [name, legacy])
    await page.reload()
    await page.getByText('La demande initiale n’est pas disponible', { exact: false }).waitFor()
    assert.deepEqual(await page.evaluate(name => JSON.parse(localStorage.getItem(name)), name), legacy)
    assert.equal(await button(page, 'Reprendre explicitement avec la clé d’origine').count(), 0)
    await page.evaluate(name => localStorage.removeItem(name), name)
  })
  await step('PU19', async () => {
    const race = await newInvoice(customer, '2000')
    const other = await peer.newPage()
    const first = await admin.newPage()
    for (const participant of [first, other]) {
      await begin(participant, race)
      await confirm(participant, '1 500,00', (await json(admin, `/invoices/${race.id}`)).invoice)
    }
    const requests = [first, other].map(participant => participant.waitForResponse(r =>
      r.url().endsWith(`/invoices/${race.id}/payments`) && r.request().method() === 'POST'))
    await Promise.all([button(first, 'Enregistrer définitivement').click(),
      button(other, 'Enregistrer définitivement').click()])
    const responses = await Promise.all(requests)
    const statuses = responses.map(r => r.status()).sort()
    assert.deepEqual(statuses, [201, 409])
    const rejected = responses[0].status() === 409 ? first : other
    await rejected.getByText('Aucun montant n’a été ajusté automatiquement', { exact: false }).waitFor()
    await screenshot(rejected, 'conflit-reglement-concurrent')
    assert.equal(count(race.id), '1:1500.00')
    assert.equal((await json(admin, `/invoices/${race.id}/payment-summary`)).outstandingBalance, '500.00')
    await first.close()
    await other.close()
  })
  const restricted = await newInvoice(customer, '2000')
  await step('PU20', async () => {
    await grant(A, 'PARTIAL_PAYMENTS', false)
    await begin(page, restricted)
    await page.getByRole('textbox', { name: 'Montant (MAD) *' }).fill('1500')
    await button(page, 'Vérifier et confirmer').click()
    await page.getByText('Seul le règlement du solde total', { exact: false }).waitFor()
    await json(admin, `/invoices/${restricted.id}/payments`, 403, 'POST', paymentBody('1500'), randomUUID())
    assert.equal(count(restricted.id), '0:0')
  })
  await step('PU21', async () => {
    await button(page, 'Régler le solde total').click()
    await button(page, 'Vérifier et confirmer').click()
    const posted = await save(page)
    assert.equal(evidence(posted.id), '1|1|1')
    assert.equal(count(restricted.id), '1:2000.00')
    await grant(A, 'PARTIAL_PAYMENTS', true)
  })
  const revoked = await newInvoice(customer, '2000')
  await step('PU22', async () => {
    await grant(A, 'PAYMENTS', false)
    await goto(page, `/invoices/${revoked.id}`)
    await page.getByText('Non réglée').waitFor()
    assert.equal(await page.getByRole('link', { name: 'Enregistrer un règlement' }).count(), 0)
    await json(admin, `/invoices/${revoked.id}/payments`, 403, 'POST', paymentBody('2000'), randomUUID())
    await grant(A, 'PAYMENTS', true)
  })
  await step('PU23', async () => {
    await grant(A, 'INVOICING', false)
    await goto(page, `/invoices/${revoked.id}`)
    await page.getByText('Non réglée').waitFor()
    assert.equal(await page.getByRole('link', { name: 'Enregistrer un règlement' }).count(), 0)
    await json(admin, `/invoices/${revoked.id}/payments`, 403, 'POST', paymentBody('2000'), randomUUID())
    await grant(A, 'INVOICING', true)
  })
  await step('PU24', async () => {
    await grant(A, 'PAYMENTS', false)
    await goto(page, `/invoices/${invoice.id}`)
    await page.getByText('Réglée', { exact: true }).waitFor()
    await page.getByRole('table', { name: 'Règlements' }).waitFor()
    await screenshot(page, 'historique-apres-revocation')
    assert.equal((await json(admin, `/invoices/${invoice.id}/payment-summary`)).paymentStatus, 'Paid')
    await grant(A, 'PAYMENTS', true)
  })
  async function member(permissions) {
    const alias = `pu-${randomUUID().slice(0, 12)}`
    const password = `${randomUUID()}Z9!`
    const user = await json(admin, '/users', 201, 'POST', { email: `${alias}@example.test`, displayName: alias, password })
    const role = await json(admin, '/roles', 201, 'POST', { name: alias })
    await json(admin, `/roles/${role.id}/permissions`, 204, 'PUT', { permissions })
    await json(admin, `/users/${user.id}/roles`, 204, 'PUT', { roleIds: [role.id] })
    return { alias, password, role, user, context: await login(alias, password) }
  }
  await step('PU25', async () => {
    const memberAccount = await member(['payments.read', 'payments.create', 'invoices.read', 'clients.read'])
    const memberPage = await memberAccount.context.newPage()
    await begin(memberPage, revoked)
    await json(admin, `/roles/${memberAccount.role.id}/permissions`, 204, 'PUT', { permissions: [] })
    await json(memberAccount.context, `/invoices/${revoked.id}/payments`, 403, 'POST', paymentBody('10'), randomUUID())
    await json(memberAccount.context, `/invoices/${revoked.id}/payment-summary`, 403)
    await memberPage.reload()
    assert.equal(await memberPage.getByText('Reste à payer').count(), 0)
    await memberPage.close()
  })
  await step('PU26', async () => {
    const reader = await member(['invoices.read', 'clients.read'])
    const readerPage = await reader.context.newPage()
    await goto(readerPage, `/invoices/${invoice.id}`)
    await readerPage.getByRole('heading', { name: invoice.invoiceNumber }).waitFor()
    assert.equal(await readerPage.getByText('Reste à payer').count(), 0)
    assert.equal(await readerPage.getByText('Règlements de la facture').count(), 0)
    await goto(readerPage, `/clients/${customer.id}`)
    await readerPage.getByRole('heading', { name: customer.companyName }).waitFor()
    assert.equal(await readerPage.getByRole('link', { name: 'Enregistrer un règlement' }).count(), 0)
    await goto(readerPage, '/payments')
    await readerPage.getByRole('heading', { name: 'Accès refusé' }).waitFor()
    for (const path of [`/invoices/${invoice.id}/payment-summary`, `/invoices/${invoice.id}/payments`, '/payments'])
      await json(reader.context, path, 403)
    await readerPage.close()
  })
  await step('PU27', async () => {
    const foreign = await login('admin-b')
    const posted = (await json(admin, `/invoices/${invoice.id}/payments`)).items[0]
    const foreignPage = await foreign.newPage()
    await goto(foreignPage, `/payments/${posted.id}`)
    await foreignPage.getByRole('alert').waitFor()
    await json(foreign, `/payments/${posted.id}`, 404)
    await json(foreign, `/invoices/${invoice.id}/payment-summary`, 404)
    await json(foreign, `/invoices/${invoice.id}/payments`, 404, 'POST', paymentBody('1'), randomUUID())
    assert.equal((await json(foreign, `/payments?invoiceId=${invoice.id}`)).items.length, 0)
    await foreignPage.close()
  })
  await step('PU28', async () => {
    const other = await json(platform, '/admin/tenants', 201, 'POST', {
      code: `PU-${run}`, name: `Autre entreprise PU ${run}`, initialAdminEmail: 'admin-a@example.test',
    })
    await grant(other.id, 'INVOICING', true)
    await grant(other.id, 'PAYMENTS', true)
    await page.reload()
    await goto(page, '/payments')
    await page.getByRole('table', { name: 'Règlements' }).waitFor()
    await page.getByLabel('Entreprise active').selectOption(other.id)
    await page.getByText('Aucun règlement ne correspond', { exact: false }).waitFor()
    assert.equal(await page.getByText('Reste à payer').count(), 0)
    await page.getByLabel('Entreprise active').selectOption(A)
    await page.getByRole('table', { name: 'Règlements' }).waitFor()
  })
  await step('PU29', async () => {
    const operator = await platform.newPage()
    await goto(operator, '/payments')
    await operator.getByRole('heading', { name: 'Accès aux données de l’entreprise' }).waitFor()
    await json(platform, '/payments', 403)
    await json(platform, `/invoices/${invoice.id}/payment-summary`, 403)
    await operator.close()
  })
  await step('PU30', async () => {
    const interrupted = await newInvoice(customer, '100')
    const ident = sql('SELECT system_identifier FROM pg_control_system()')
    const before = execFileSync('docker', [...docker, 'inspect', pg, '--format', '{{range .Mounts}}{{.Name}}{{end}}'],
      { encoding: 'utf8' }).trim()
    const trigger = `CREATE FUNCTION tmspro.pu_interrupt() RETURNS trigger LANGUAGE plpgsql SET search_path=pg_catalog AS $$
      BEGIN IF NEW."InvoiceId"='${interrupted.id}' THEN PERFORM pg_sleep(60); END IF; RETURN NULL; END $$;
      CREATE TRIGGER pu_interrupt AFTER INSERT ON tmspro.payments FOR EACH ROW EXECUTE FUNCTION tmspro.pu_interrupt();`
    sql(trigger)
    let stopped = false
    try {
      await begin(page, interrupted)
      await confirm(page, '10', (await json(admin, `/invoices/${interrupted.id}`)).invoice)
      const response = page.waitForResponse(r => r.url().endsWith(`/invoices/${interrupted.id}/payments`) &&
        r.request().method() === 'POST')
      await button(page, 'Enregistrer définitivement').click()
      let sleeping = false
      for (let i = 0; i < 30; i++) {
        sleeping = sql(`SELECT count(*) FROM pg_stat_activity WHERE datname='${db}' AND wait_event='PgSleep'`) === '1'
        if (sleeping) break
        await new Promise(resolve => setTimeout(resolve, 100))
      }
      assert.ok(sleeping, 'Must interrupt a real payment transaction after insertion')
      execFileSync('docker', [...docker, 'stop', pg])
      stopped = true
      assert.equal((await response).status(), 500)
      await page.getByRole('link', { name: 'Vérifier le règlement incertain' }).waitFor()
      await screenshot(page, 'reprise-apres-interruption')
      const apiOrigin = 'http://127.0.0.1:5680'
      assert.equal((await page.request.get(`${apiOrigin}/health/live`)).status(), 200)
      let readyStatus
      for (let i = 0; i < 10; i++) {
        readyStatus = (await page.request.get(`${apiOrigin}/health/ready`)).status()
        if (readyStatus === 503) break
      }
      assert.equal(readyStatus, 503, 'Check the API directly after an outage; the proxy may transiently report 500')
      assert.equal((await page.request.get(`${apiOrigin}/api/v1/system/status`)).status(), 200)
    } finally {
      await restoreInterruptedDatabase(stopped)
    }
    assert.equal(ident, sql('SELECT system_identifier FROM pg_control_system()'))
    assert.equal(before, execFileSync('docker', [...docker, 'inspect', pg, '--format', '{{range .Mounts}}{{.Name}}{{end}}'],
      { encoding: 'utf8' }).trim())
    const recovered = 'http://127.0.0.1:5680'
    for (const endpoint of ['/health/live', '/health/ready', '/api/v1/system/status'])
      assert.equal((await page.request.get(`${recovered}${endpoint}`)).status(), 200)
    assert.equal(count(interrupted.id), '0:0')
    await goto(page, '/payments/recovery')
    await button(page, 'Reprendre explicitement avec la clé d’origine').click()
    await page.getByText('Règlement confirmé :', { exact: false }).waitFor()
    assert.equal(count(interrupted.id), '1:10.00')
    assert.equal(evidence((await json(admin, `/invoices/${interrupted.id}/payments`)).items[0].id), '1|1|1')
  })
  await step('PU31', async () => {
    const posted = (await json(admin, `/invoices/${invoice.id}/payments`)).items[0]
    await goto(page, `/payments/${posted.id}`)
    await page.getByRole('heading', { name: 'Règlement enregistré' }).waitFor()
    assert.equal(await button(page, 'Modifier le règlement').count(), 0)
    assert.equal(await button(page, 'Supprimer le règlement').count(), 0)
    assert.throws(() => sql(`UPDATE tmspro.payments SET "Amount"=1 WHERE "Id"='${posted.id}'`))
    assert.equal((await json(admin, `/invoices/${invoice.id}`)).invoice.status, 'Validated')
  })
  await step('PU32', async () => {
    await goto(page, `/clients/${customer.id}`)
    await page.getByRole('heading', { name: customer.companyName }).waitFor()
    await goto(page, `/invoices/${invoice.id}`)
    await page.getByRole('heading', { name: invoice.invoiceNumber }).waitFor()
    assert.equal(integrity(), '0')
  })
} finally {
  if (platform) {
    for (const feature of ['INVOICING', 'PAYMENTS', 'PARTIAL_PAYMENTS'])
      await grant(A, feature, true).catch(error => console.error(`Grant restore failed: ${error.message}`))
  }
  await browser?.close()
}
