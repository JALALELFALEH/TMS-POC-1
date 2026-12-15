import assert from 'node:assert/strict'
import { execFileSync } from 'node:child_process'
import { randomUUID } from 'node:crypto'
import { mkdir, writeFile } from 'node:fs/promises'
import { resolve } from 'node:path'
import { chromium } from 'playwright'

const origin = 'http://127.0.0.1:5490'
const original = 'http://127.0.0.1:5173'
const A = '10000000-0000-4000-8000-000000000001'
const B = '10000000-0000-4000-8000-000000000002'
const docker = ['--context', 'desktop-linux']
const db = 'tmspro_poc01_p4b_test'
const container = 'tms-pro-poc-01-p4c-api'
const results = resolve(process.env.POC_P4C_ARTIFACTS ?? '../.git/p4c/browser')
const run = randomUUID().slice(0, 8).toUpperCase()
const day = '2026-12-15'
const report = []
const testTimeout = 12000
let browser
let platform
let secondary
let grantBefore
let stopped = false

function fixture(alias) {
  const value = process.env[`POC_SEED_${alias.replaceAll('-', '_').toUpperCase()}_PASSWORD`]
  assert.ok(value, 'Supply fixture passwords outside the repository')
  return value
}

async function request(context, path, method = 'GET', body, key, base = origin) {
  const headers = {}
  if (method !== 'GET') {
    const token = await context.request.get(`${base}/api/v1/auth/csrf`)
    assert.equal(token.status(), 200)
    headers['X-CSRF-TOKEN'] = (await token.json()).token
  }
  if (key) headers['Idempotency-Key'] = key
  return context.request.fetch(`${base}/api/v1${path}`, { method, data: body, headers })
}

async function json(context, path, expected = 200, method = 'GET', body) {
  const response = await request(context, path, method, body)
  assert.equal(response.status(), expected, `${method} ${path}`)
  return expected === 204 ? null : response.json()
}

async function loginApi(alias, password = fixture(alias)) {
  const context = await browser.newContext()
  await json(context, '/auth/login', 204, 'POST', { email: `${alias}@example.test`, password })
  return context
}

async function signIn(page, alias, password = fixture(alias)) {
  await page.goto(`${origin}/#/login`)
  await page.getByLabel('Email', { exact: true }).fill(`${alias}@example.test`)
  await page.getByLabel('Mot de passe').fill(password)
  await page.getByRole('button', { name: 'Se connecter', exact: true }).click()
  await heading(page, 'Tableau de bord')
}

const heading = (page, name) => page.getByRole('heading', { name, exact: true }).waitFor()
const button = (page, name) => page.getByRole('button', { name, exact: true })
const link = (page, name) => page.getByRole('link', { name, exact: true })
const goto = (page, route) => page.goto(`${origin}/#${route}`)
const lines = page => page.getByRole('group', { name: /^Ligne \d+$/ })
const invoiceResponse = (page, verb, suffix, status) => page.waitForResponse(response =>
  response.url().endsWith(`/api/v1${suffix}`) && response.request().method() === verb && response.status() === status)

async function step(id, test) {
  try {
    await test()
    report.push({ id, result: 'PASS' })
    console.log(`${id} PASS`)
  } catch (error) {
    report.push({ id, result: 'FAIL', detail: String(error.message) })
    console.error(`${id} FAIL: ${error.message}`)
    throw error
  } finally {
    await writeFile(resolve(results, 'results.json'), JSON.stringify(report, null, 2))
  }
}

async function grant(enabled) {
  const path = `/admin/tenants/${A}/features`
  const items = await json(platform, path)
  const item = items.find(row => row.definition.code === 'INVOICING')
  if (item.configured !== enabled) await json(platform, path + '/INVOICING', 200, 'PUT', { enabled, version: item.version })
  return item.configured
}

async function selectApi(context, id) { await json(context, '/auth/select-tenant', 204, 'POST', { tenantId: id }) }
async function seedCustomer(context, term) {
  return json(context, '/clients', 201, 'POST', { reference: `${run}-${term}`, companyName: `Client ${term} ${run}` })
}
async function completeLine(line, description, quantity, price, tax) {
  await line.getByLabel('Description', { exact: true }).fill(description)
  await line.getByLabel('Quantité', { exact: true }).fill(quantity)
  await line.getByLabel('Prix unitaire HT', { exact: true }).fill(price)
  await line.getByLabel('Taux de TVA (%)', { exact: true }).fill(tax)
}
async function chooseCustomer(page, customer) {
  await page.getByLabel('Recherche client').fill(customer.reference)
  await button(page, 'Chercher un client').click()
  await page.getByLabel('Client', { exact: true }).selectOption(customer.id)
}
async function newInvoice(page, customer) {
  await goto(page, '/invoices/new')
  await heading(page, 'Nouvelle facture')
  await chooseCustomer(page, customer)
  await page.getByLabel('Date de facture').fill(day)
}
async function saveDraft(page) {
  const saved = invoiceResponse(page, 'POST', '/invoices', 201)
  await button(page, 'Créer le brouillon').click()
  const receipt = await (await saved).json()
  await heading(page, 'Facture brouillon')
  return receipt
}

function postgresCount(customer, key) {
  assert.match(customer, /^[a-f0-9-]{36}$/)
  if (key) assert.match(key, /^[a-f0-9-]{36}$/)
  const predicate = key ? ` AND r."Key"='${key}'` : ''
  const sql = `SELECT count(DISTINCT i."Id") || ':' || count(DISTINCT a."Id") || ':' || count(DISTINCT r."Key")
    FROM tmspro.invoices i LEFT JOIN tmspro.audit_log a ON a."TargetId"=i."Id" AND a."Action"='invoice.create'
    LEFT JOIN tmspro.invoice_idempotency r ON r."InvoiceId"=i."Id" AND r."TenantId"=i."TenantId" AND r."Operation"='invoices.create'
    WHERE i."TenantId"='${A}' AND i."CustomerId"='${customer}'${predicate};`
  return execFileSync('docker', [...docker, 'exec', 'tms-pro-poc-01-p4c-postgres-1', 'psql',
    '-XAt', '-v', 'ON_ERROR_STOP=1', '-U', 'tmspro_poc_bootstrap', '-d', db, '-c', sql], { encoding: 'utf8' }).trim()
}

await mkdir(results, { recursive: true })
try {
  browser = await chromium.launch({ executablePath: process.env.POC_CHROME_PATH })
  platform = await loginApi('platform')
  grantBefore = await grant(true)
  secondary = await json(platform, '/admin/tenants', 201, 'POST', {
    code: `P4C-${run}`, name: `P4C ${run}`, initialAdminEmail: 'admin-a@example.test',
  })
  const context = await browser.newContext({ viewport: { width: 1440, height: 1000 } })
  const page = await context.newPage()
  page.setDefaultTimeout(testTimeout)
  let customer, draft, finalized
  const peer = await loginApi('admin-a')
  await selectApi(peer, A)
  const search = await seedCustomer(peer, 'FILTRE')
  const unauthorized = await loginApi('accountant-a')

  await step('UI01', async () => {
    await signIn(page, 'admin-a')
    await page.getByLabel('Entreprise active').selectOption(A)
    await link(page, 'Clients').waitFor()
    assert.equal((await json(context, '/auth/me')).tenant.id, A)
  })
  await step('UI02', async () => {
    const initial = await json(peer, '/clients?pageSize=25')
    if (!initial.hasMore) for (let i = initial.items.length; i < 26; i++) await seedCustomer(peer, `PAGE-${i}`)
    await link(page, 'Clients').click()
    await heading(page, 'Portefeuille clients')
    await page.getByRole('table', { name: 'Clients' }).waitFor()
    const next = page.waitForRequest(req => req.url().includes('/clients?') && req.url().includes('page=2'))
    await button(page, 'Suivante').click()
    await next
    await page.getByText('Page 2', { exact: true }).waitFor()
  })
  await step('UI03', async () => {
    await page.getByLabel('Rechercher un client').fill(search.reference)
    await page.getByLabel('Statut', { exact: true }).selectOption('true')
    await page.getByLabel('Trier par').selectOption('-companyName')
    const found = page.waitForResponse(response => response.url().includes('sort=-companyName') && response.url().includes('active=true'))
    await button(page, 'Rechercher').click()
    assert.equal((await found).status(), 200)
    await page.getByText(search.companyName, { exact: true }).waitFor()
    await page.getByLabel('Statut', { exact: true }).selectOption('false')
    await button(page, 'Rechercher').click()
    await page.getByText('Aucun client ne correspond à ces critères.').waitFor()
  })
  await step('UI04', async () => {
    await link(page, 'Nouveau client').click()
    await heading(page, 'Nouveau client')
    await page.getByLabel('Référence').fill(`${run}-E2E`)
    await page.getByLabel('Raison sociale').fill(`Atelier ${run}`)
    await page.getByLabel('E-mail').fill('contact@example.test')
    await page.getByLabel('Téléphone').fill('0500000000')
    await page.getByLabel('Adresse de facturation').fill('10 rue du POC')
    await page.getByLabel('Identifiant fiscal').fill(`IF-${run}`)
    const saved = invoiceResponse(page, 'POST', '/clients', 201)
    await button(page, 'Créer le client').click()
    customer = await (await saved).json()
    await heading(page, customer.companyName)
  })
  await step('UI05', async () => {
    await page.getByText('10 rue du POC', { exact: true }).waitFor()
    await button(page, 'Modifier le client').click()
    await page.getByLabel('Téléphone').fill('0512345678')
    await button(page, 'Enregistrer le client').click()
    await page.getByText('0512345678', { exact: true }).waitFor()
    assert.equal((await json(peer, `/clients/${customer.id}`)).phone, '0512345678')
  })
  await step('UI06', async () => {
    await button(page, 'Modifier le client').click()
    const fresh = await json(peer, `/clients/${customer.id}`)
    await json(peer, `/clients/${customer.id}`, 200, 'PATCH', { concurrencyVersion: fresh.concurrencyVersion, phone: '0599999999' })
    await page.getByLabel('Téléphone').fill('0501010101')
    await button(page, 'Enregistrer le client').click()
    await page.getByRole('alert').getByText(/Conflit/).waitFor()
    assert.equal(await page.getByLabel('Téléphone').inputValue(), '0501010101')
    page.once('dialog', dialog => dialog.accept())
    await button(page, 'Actualiser les données').click()
    await page.getByText('0599999999', { exact: true }).waitFor()
  })
  await step('UI07', async () => {
    await button(page, 'Désactiver le client').click()
    await button(page, 'Confirmer la désactivation').click()
    await page.getByText('Inactif', { exact: true }).waitFor()
    assert.equal(await link(page, 'Nouvelle facture').count(), 0)
    await button(page, 'Réactiver le client').click()
    await page.getByText('Actif', { exact: true }).waitFor()
  })
  await step('UI08', async () => {
    const denied = await unauthorized.newPage()
    await goto(denied, '/clients/new')
    await heading(denied, 'Accès refusé')
    await json(unauthorized, '/clients', 403, 'POST', { reference: `${run}-DENIED`, companyName: 'Interdit' })
  })
  await step('UI09', async () => {
    await link(page, 'Nouvelle facture').click()
    await heading(page, 'Nouvelle facture')
    assert.equal(await page.getByLabel('Client', { exact: true }).inputValue(), customer.id)
    await completeLine(lines(page).first(), 'Prestation libre', '3', '1250', '20')
    draft = await saveDraft(page)
    assert.equal(draft.customerId, customer.id)
    assert.equal(draft.invoiceNumber, null)
  })
  await step('UI10', async () => {
    await newInvoice(page, customer)
    assert.equal(await page.getByLabel(/mission|devis|transport/i).count(), 0)
    await completeLine(lines(page).first(), 'Deuxième prestation libre', '1', '10', '20')
    await saveDraft(page)
  })
  await step('UI11', async () => {
    await newInvoice(page, customer)
    await completeLine(lines(page).first(), 'Précision invalide', '1,0000', '10', '20')
    const before = postgresCount(customer.id)
    await button(page, 'Créer le brouillon').click()
    await page.getByRole('alert').getByText(/au plus 3 décimales/).waitFor()
    assert.equal(postgresCount(customer.id), before)
    await page.screenshot({ path: resolve(results, 'saisie-facture.png'), fullPage: true })
  })
  await step('UI12', async () => {
    await button(page, 'Ajouter une ligne').click()
    assert.equal(await lines(page).count(), 2)
    await completeLine(lines(page).nth(1), 'Supplément', '2', '4,25', '0')
    await button(page, 'Ajouter une ligne').click()
    await button(page, 'Supprimer la ligne 3').click()
    assert.equal(await lines(page).count(), 2)
    await completeLine(lines(page).first(), 'Ligne principale', '1', '10', '20')
    const saved = await saveDraft(page)
    assert.equal((await json(peer, `/invoices/${saved.id}`)).lines.length, 2)
  })
  await step('UI13', async () => {
    await goto(page, `/invoices/${draft.id}`)
    await page.getByText('4\u202f500,00\u00a0MAD', { exact: true }).first().waitFor()
    assert.equal((await json(peer, `/invoices/${draft.id}`)).invoice.totalIncludingTax, '4500.00')
  })
  await step('UI14', async () => {
    await button(page, 'Modifier le brouillon').click()
    assert.equal(await button(page, 'Valider la facture').count(), 0)
    await lines(page).first().getByLabel('Quantité', { exact: true }).fill('2')
    const saved = invoiceResponse(page, 'PATCH', `/invoices/${draft.id}`, 200)
    await button(page, 'Enregistrer les modifications').click()
    assert.equal((await (await saved).json()).invoice.totalIncludingTax, '3000.00')
    await button(page, 'Modifier le brouillon').waitFor()
  })
  await step('UI15', async () => {
    await button(page, 'Modifier le brouillon').click()
    const current = (await json(peer, `/invoices/${draft.id}`)).invoice
    await json(peer, `/invoices/${draft.id}`, 200, 'PATCH', { concurrencyVersion: current.concurrencyVersion, invoiceDate: '2026-12-16' })
    await button(page, 'Enregistrer les modifications').click()
    await page.getByRole('alert').getByText(/Conflit/).waitFor()
    page.once('dialog', dialog => dialog.accept())
    await button(page, 'Actualiser les données').click()
    await page.getByText(/16\/12\/2026/).waitFor()
  })
  await step('UI16', async () => {
    await button(page, 'Valider la facture').click()
    await heading(page, 'Confirmer la validation')
    const saved = invoiceResponse(page, 'POST', `/invoices/${draft.id}/validate`, 200)
    await button(page, 'Confirmer la validation').click()
    finalized = await (await saved).json()
    await heading(page, finalized.invoiceNumber)
    assert.equal(finalized.status, 'Validated')
  })
  await step('UI17', async () => {
    assert.match(finalized.invoiceNumber, /^FAC-2026-\d{6}$/)
    const previous = (await json(peer, `/clients/${customer.id}`))
    await json(peer, `/clients/${customer.id}`, 200, 'PATCH', { concurrencyVersion: previous.concurrencyVersion, companyName: `Nouveau nom ${run}` })
    await page.reload()
    await heading(page, 'Données de facturation figées')
    await page.getByText(customer.companyName, { exact: true }).waitFor()
    const content = await json(peer, `/invoices/${draft.id}`)
    assert.equal(content.customerBillingSnapshot.companyName, customer.companyName)
    await page.screenshot({ path: resolve(results, 'facture-validee.png'), fullPage: true })
  })
  await step('UI18', async () => {
    assert.equal(await button(page, 'Modifier le brouillon').count(), 0)
    assert.equal(await button(page, 'Valider la facture').count(), 0)
    await json(peer, `/invoices/${draft.id}`, 409, 'PATCH', { concurrencyVersion: finalized.concurrencyVersion, invoiceDate: day })
  })
  await step('UI19', async () => {
    const duplicate = await seedCustomer(peer, 'DOUBLE')
    await newInvoice(page, duplicate)
    await completeLine(lines(page).first(), 'Double clic', '1', '15', '20')
    let count = 0
    const listener = req => { if (req.url().endsWith('/api/v1/invoices') && req.method() === 'POST') count++ }
    page.on('request', listener)
    const saved = invoiceResponse(page, 'POST', '/invoices', 201)
    await button(page, 'Créer le brouillon').evaluate(element => { element.click(); element.click() })
    await saved
    await heading(page, 'Facture brouillon')
    assert.equal(count, 1)
    assert.equal(postgresCount(duplicate.id), '1:1:1')
    page.off('request', listener)
  })
  await step('UI20', async () => {
    const lost = await seedCustomer(peer, 'REPRISE')
    await newInvoice(page, lost)
    await completeLine(lines(page).first(), 'Réponse interrompue', '1', '10,0050', '20')
    let key
    await page.route('**/api/v1/invoices', async route => {
      if (route.request().method() !== 'POST') return route.continue()
      key = route.request().headers()['idempotency-key']
      const committed = await route.fetch()
      assert.equal(committed.status(), 201)
      await route.abort('failed')
    }, { times: 1 })
    await button(page, 'Créer le brouillon').click()
    await link(page, 'Ouvrir la reprise de facture').click()
    await heading(page, 'Reprise de facture')
    assert.equal(postgresCount(lost.id, key), '1:1:1')
    await page.reload()
    const response = invoiceResponse(page, 'POST', '/invoices', 201)
    await button(page, 'Reprendre la même demande').click()
    assert.equal((await response).request().headers()['idempotency-key'], key)
    await heading(page, 'Facture brouillon')
    assert.equal(postgresCount(lost.id, key), '1:1:1')
  })
  await step('UI21', async () => {
    await newInvoice(page, customer)
    await completeLine(lines(page).first(), 'Entitlement désactivé', '1', '10', '0')
    await grant(false)
    const denied = invoiceResponse(page, 'POST', '/invoices', 403)
    await button(page, 'Créer le brouillon').click()
    await denied
    await page.getByText('Vos autorisations ou accès commerciaux ont été actualisés.').waitFor()
    await heading(page, 'Accès refusé')
  })
  await step('UI22', async () => {
    await link(page, 'Factures').click()
    await heading(page, 'Factures')
    assert.equal(await link(page, 'Nouvelle facture').count(), 0)
    await page.getByRole('table', { name: 'Liste des factures' }).waitFor()
    await page.screenshot({ path: resolve(results, 'historique-factures.png'), fullPage: true })
    await goto(page, `/invoices/${draft.id}`)
    await heading(page, finalized.invoiceNumber)
    await grant(true)
  })
  await step('UI23', async () => {
    const alias = `p4c-${run.toLowerCase()}`
    const password = `Fixture!${randomUUID()}9`
    const account = await json(peer, '/users', 201, 'POST', { email: `${alias}@example.test`, displayName: alias, password })
    const role = await json(peer, '/roles', 201, 'POST', { name: `P4C ${run} lecteur` })
    await json(peer, `/roles/${role.id}/permissions`, 204, 'PUT', { permissions: ['invoices.read'] })
    await json(peer, `/users/${account.id}/roles`, 204, 'PUT', { roleIds: [role.id] })
    const limited = await loginApi(alias, password)
    const viewer = await limited.newPage()
    await goto(viewer, `/invoices/${draft.id}`)
    await heading(viewer, finalized.invoiceNumber)
    await json(peer, `/roles/${role.id}/permissions`, 204, 'PUT', { permissions: [] })
    await viewer.reload()
    await heading(viewer, 'Accès refusé')
    assert.equal((await json(limited, '/auth/me')).id, account.id)
  })
  await step('UI24', async () => {
    // Keep a real tenant-A response in flight while changing the session to the new tenant.
    let release
    let entered
    const caught = new Promise(resolve => { entered = resolve })
    const blocked = new Promise(resolve => { release = resolve })
    const pattern = `**/api/v1/invoices/${draft.id}`
    await page.route(pattern, async route => {
      const response = await route.fetch()
      entered()
      await blocked
      await route.fulfill({ response }).catch(() => {})
    }, { times: 1 })
    const navigation = page.reload()
    try {
      await caught
      await page.getByLabel('Entreprise active').selectOption(secondary.id)
      await page.getByRole('alert').getByText(/introuvable ou inaccessible/).waitFor()
    } finally { release() }
    await navigation
    assert.equal(await page.getByText(finalized.invoiceNumber, { exact: true }).count(), 0)
  })
  await step('UI25', async () => {
    await json(context, `/invoices/${draft.id}`, 404)
    await json(context, `/clients/${customer.id}`, 404)
    const foreign = await loginApi('admin-b')
    assert.equal((await json(foreign, '/auth/me')).tenant.id, B)
    await json(foreign, `/invoices/${draft.id}`, 404)
    await page.getByLabel('Entreprise active').selectOption(A)
    await heading(page, finalized.invoiceNumber)
  })
  await step('UI26', async () => {
    const admin = await platform.newPage()
    await goto(admin, `/invoices/${draft.id}`)
    await heading(admin, 'Accès aux données de l’entreprise')
    await json(platform, `/invoices/${draft.id}`, 403)
  })
  await step('UI27', async () => {
    const resumed = await seedCustomer(peer, 'PANNE')
    await newInvoice(page, resumed)
    await completeLine(lines(page).first(), 'Panne sans enregistrement', '1', '20', '0')
    const dbCheck = execFileSync('docker', [...docker, 'inspect', container, '--format', '{{json .NetworkSettings.Ports}}'], { encoding: 'utf8' })
    assert.match(dbCheck, /5481/)
    execFileSync('docker', [...docker, 'stop', container])
    stopped = true
    try {
      await button(page, 'Créer le brouillon').click()
      await page.getByRole('alert').getByText(/indisponible|interrompue/).waitFor()
      assert.equal(postgresCount(resumed.id), '0:0:0')
    } finally {
      execFileSync('docker', [...docker, 'start', container])
      stopped = false
    }
    for (let attempt = 0; attempt < 25; attempt++) {
      const readiness = await context.request.get(`${origin}/health/ready`).catch(() => null)
      if (readiness?.ok()) break
      await new Promise(resolve => setTimeout(resolve, 200))
    }
    await saveDraft(page)
    assert.equal(postgresCount(resumed.id), '1:1:1')
  })
  await step('UI28', async () => {
    const operator = await platform.newPage()
    await goto(operator, '/platform')
    await heading(operator, 'Platform overview')
    await link(operator, 'Companies').click()
    await operator.getByLabel('Search companies').waitFor()
    const names = (await context.cookies(origin)).map(cookie => cookie.name)
    assert.ok(names.includes('tms-p4c-auth') && names.includes('tms-p4c-csrf'))
    assert.ok(!names.includes('tms-poc-auth'))
    assert.equal((await request(context, '/auth/me', 'GET', undefined, undefined, original)).status(), 401)
    const originalOnly = await browser.newContext()
    const originalLogin = await request(originalOnly, '/auth/login', 'POST',
      { email: 'admin-a@example.test', password: fixture('admin-a') }, undefined, original)
    assert.equal(originalLogin.status(), 204)
    assert.equal((await request(originalOnly, '/auth/me')).status(), 401)
    await link(page, 'Clients').click()
    await heading(page, 'Portefeuille clients')
    await page.getByRole('table', { name: 'Clients' }).waitFor()
    await page.keyboard.press('Tab')
    assert.ok(await page.evaluate(() => document.activeElement !== document.body))
    await page.screenshot({ path: resolve(results, 'portefeuille-clients.png'), fullPage: true })
    await page.setViewportSize({ width: 390, height: 844 })
    await page.screenshot({ path: resolve(results, 'portefeuille-mobile.png'), fullPage: true })
    await button(page, 'Déconnexion').click()
    await heading(page, 'Connexion')
    assert.equal((await request(context, '/auth/me')).status(), 401)
  })
} finally {
  if (stopped) execFileSync('docker', [...docker, 'start', container])
  if (platform && secondary) await json(platform, `/admin/tenants/${secondary.id}/deactivate`, 200, 'POST').catch(error => console.error(error.message))
  if (platform && grantBefore !== undefined) await grant(grantBefore).catch(error => console.error(error.message))
  await browser?.close()
}
