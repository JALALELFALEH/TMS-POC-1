import assert from 'node:assert/strict'
import { execFileSync } from 'node:child_process'
import { randomUUID } from 'node:crypto'
import { mkdir, writeFile } from 'node:fs/promises'
import { resolve } from 'node:path'
import { chromium } from 'playwright'

const origin = 'http://127.0.0.1:5790'
const direct = 'http://127.0.0.1:5780'
const project = 'tms-pro-poc-01-p6-56a5fdf'
const database = 'tmspro_poc01'
const pg = `${project}-postgres-1`
const apiContainer = `${project}-api-1`
const A = '10000000-0000-4000-8000-000000000001'
const B = '10000000-0000-4000-8000-000000000002'
const run = randomUUID().slice(0, 8)
const stamp = '2026-04-15'
const scenarios = []
const foreignRequests = new Set()
const secretValues = []
let browser

assert.ok(process.env.POC_P6_ARTIFACTS, 'Supply a fresh local evidence directory outside the repository.')
const results = resolve(process.env.POC_P6_ARTIFACTS)
await mkdir(results)

function dock(...args) {
  return execFileSync('docker', ['--context', 'desktop-linux', ...args], { encoding: 'utf8' }).trim()
}

function verifyTarget() {
  assert.equal(dock('context', 'inspect', 'desktop-linux', '--format', '{{.Endpoints.docker.Host}}'),
    'npipe:////./pipe/dockerDesktopLinuxEngine')
  const ownership = name => dock('container', 'inspect', name, '--format', '{{index .Config.Labels "com.docker.compose.project"}}')
  assert.equal(ownership(pg), project)
  assert.equal(ownership(apiContainer), project)
  assert.equal(dock('container', 'inspect', pg,
    '--format', '{{len .HostConfig.PortBindings}}|{{len .NetworkSettings.Networks}}|{{range $k,$v := .NetworkSettings.Networks}}{{$k}}{{end}}'),
  `0|1|${project}_database`)
  assert.equal(dock('network', 'inspect', `${project}_database`, '--format', '{{.Internal}}'), 'true')
  assert.equal(dock('port', apiContainer, '8080/tcp'), '127.0.0.1:5780')
}

function sql(text) {
  assert.equal(dock('container', 'inspect', pg, '--format', '{{index .Config.Labels "com.docker.compose.project"}}'), project)
  return dock('exec', pg, 'psql', '-XAtqw', '-v', 'ON_ERROR_STOP=1', '-U', 'tmspro_poc_bootstrap', '-d', database, '-c', text)
}

const uuid = id => {
  assert.match(id, /^[0-9a-f]{8}-(?:[0-9a-f]{4}-){3}[0-9a-f]{12}$/i)
  return id
}

function fixture(name) {
  const value = process.env[`POC_SEED_${name.replaceAll('-', '_').toUpperCase()}_PASSWORD`]
  assert.ok(value, `Missing fictional fixture ${name}`)
  secretValues.push(value)
  return value
}

async function request(page, path, expected = 200, method = 'GET', data, key) {
  const headers = {}
  if (method !== 'GET') {
    const csrf = await page.context().request.get(`${origin}/api/v1/auth/csrf`)
    assert.equal(csrf.status(), 200)
    headers['X-CSRF-TOKEN'] = (await csrf.json()).token
  }
  if (key) headers['Idempotency-Key'] = key
  const response = await page.context().request.fetch(`${origin}/api/v1${path}`, { method, data, headers })
  assert.equal(response.status(), expected, `${method} ${path}`)
  return expected === 204 || expected >= 400 ? undefined : response.json()
}

async function pageFor(viewport = { width: 1440, height: 900 }) {
  const context = await browser.newContext({ viewport })
  context.on('request', item => {
    const url = new URL(item.url())
    if (/^https?:$/.test(url.protocol) && url.origin !== origin) foreignRequests.add(url.origin)
  })
  const page = await context.newPage()
  page.setDefaultTimeout(12000)
  return page
}

const goto = async (page, route) => {
  const url = `${origin}/#${route}`
  if (page.url() === url) await page.reload()
  else await page.goto(url)
}
const button = (page, name) => page.getByRole('button', { name, exact: true })
const heading = (page, name) => page.getByRole('heading', { name, exact: true })
const nav = page => page.getByRole('navigation', { name: 'Application' })
const link = (page, name) => nav(page).getByRole('link', { name, exact: true })
const shot = async (page, label) => {
  await page.screenshot({ path: resolve(results, `${label}.png`), fullPage: true })
}

async function signIn(page, email, password) {
  await goto(page, '/login')
  await page.getByLabel('Email', { exact: true }).fill(email)
  await page.getByLabel('Mot de passe').fill(password)
  await button(page, 'Se connecter').click()
  await heading(page, 'Tableau de bord').waitFor()
}

async function select(page, id, name) {
  await page.getByLabel('Entreprise active').selectOption(id)
  await page.locator('.session-summary strong').filter({ hasText: new RegExp(`^${name}$`) }).waitFor()
  assert.equal((await request(page, '/auth/me')).tenant.id, id)
}

async function feature(page, name, enabled) {
  const region = page.getByRole('region', { name, exact: true })
  await region.waitFor()
  const change = button(region, enabled ? 'Enable feature' : 'Revoke feature')
  await change.waitFor()
  page.once('dialog', dialog => { void dialog.accept() })
  await change.click()
  await region.getByText(enabled ? 'Configured: Enabled · Effective: Available' : 'Configured: Disabled · Effective: Unavailable', { exact: true }).waitFor()
}

async function step(id, work) {
  try {
    await work()
    scenarios.push({ id, result: 'PASS' })
    console.log(`${id} PASS`)
  } catch (error) {
    const safe = secretValues.reduce((text, value) => text.replaceAll(value, '[redacted]'), String(error.message))
    scenarios.push({ id, result: 'FAIL', detail: safe })
    throw new Error(`${id}: ${safe}`)
  } finally {
    await writeFile(resolve(results, 'results.json'), JSON.stringify(scenarios, null, 2))
  }
}

const amountBody = amount => ({ amount, paymentMethod: 'BankTransfer', currency: 'MAD', paymentDate: stamp })
const summary = (page, inv) => request(page, `/invoices/${inv.id}/payment-summary`)
const paymentTotals = page => page.getByLabel('Solde confirmé par le serveur')

async function pay(page, invoice, amount) {
  await page.getByRole('link', { name: 'Enregistrer un règlement', exact: true }).click()
  await heading(page, 'Enregistrer un règlement').waitFor()
  await paymentTotals(page).waitFor()
  await page.getByLabel('Montant (MAD) *', { exact: true }).fill(amount)
  await button(page, 'Vérifier et confirmer').click()
  const group = page.getByRole('group', { name: 'Confirmer le règlement' })
  await group.getByText(invoice.invoiceNumber, { exact: false }).waitFor()
  const committed = page.waitForResponse(r => r.url().endsWith(`/invoices/${invoice.id}/payments`) && r.request().method() === 'POST')
  await button(group, 'Enregistrer définitivement').click()
  const response = await committed
  assert.equal(response.status(), 201)
  await page.getByText('Règlement confirmé par le serveur :', { exact: false }).waitFor()
  return response.json()
}

async function waitApi() {
  for (let attempt = 0; attempt < 30; attempt++) {
    try {
      if ((await fetch(`${direct}/health/ready`, { signal: AbortSignal.timeout(2000) })).status === 200) return
    } catch { /* A starting or stopped fixture does not accept connections. */ }
    await new Promise(resolve => setTimeout(resolve, 250))
  }
  throw new Error('Isolated P6 API did not become ready')
}

try {
  verifyTarget()
  assert.equal(sql('SELECT current_database()'), database)
  await waitApi()
  browser = await chromium.launch({ executablePath: process.env.POC_CHROME_PATH })
  const admin = await pageFor()
  const platform = await pageFor()
  const member = await pageFor()
  const clientName = `Client P6 ${run}`
  const revisedName = `${clientName} révisé`
  const ref = `GI-${run.toUpperCase()}`
  const memberName = `Lecteur ${run}`
  const memberEmail = `p6-${run}@example.test`
  const memberPassword = `Fixture!1${randomUUID().replaceAll('-', '')}`
  const roleName = `Rôle P6 ${run}`
  secretValues.push(memberPassword)
  let client, invoice, first, second, unpaid

  await step('GI01', async () => {
    await signIn(admin, 'admin-a@example.test', fixture('admin-a'))
    assert.equal((await request(admin, '/auth/me')).tenant, null)
    assert.equal(await link(admin, 'Clients').count(), 0)
    await select(admin, A, 'Entreprise A')
    await link(admin, 'Clients').waitFor()
    await shot(admin, 'GI01-entreprise')
  })
  await step('GI02', async () => {
    await signIn(platform, 'platform@example.test', fixture('platform'))
    await link(platform, 'Administration plateforme').click()
    await heading(platform, 'Platform overview').waitFor()
    await platform.getByRole('link', { name: 'Companies', exact: true }).click()
    await platform.getByRole('link', { name: 'Entreprise A', exact: true }).click()
    await heading(platform, 'Entreprise A').waitFor()
    const prior = await request(platform, `/admin/tenants/${A}/features`)
    for (const name of ['Partial payments', 'Payments', 'Invoicing']) {
      if (prior.find(row => row.definition.name === name)?.configured) await feature(platform, name, false)
    }
    for (const name of ['Invoicing', 'Payments', 'Partial payments']) await feature(platform, name, true)
    const granted = await request(admin, '/tenant/features')
    for (const code of ['INVOICING', 'PAYMENTS', 'PARTIAL_PAYMENTS'])
      assert.equal(granted.find(row => row.code === code)?.effective, true)
    await shot(platform, 'GI02-fonctionnalites')
  })
  await step('GI03', async () => {
    await link(admin, 'Administration de l’entreprise').click()
    await heading(admin, 'Tenant administration').waitFor()
    await admin.getByLabel('Display name').fill(memberName)
    await admin.getByLabel('Email', { exact: true }).fill(memberEmail)
    await admin.getByLabel('Initial password').fill(memberPassword)
    await button(admin, 'Create user').click()
    await admin.getByText(memberName, { exact: true }).waitFor()
    await admin.getByLabel('Role name').fill(roleName)
    await button(admin, 'Create role').click()
    const permissions = admin.getByRole('form', { name: `Permissions for ${roleName}` })
    await permissions.getByLabel('clients.read', { exact: true }).check()
    const grant = admin.waitForResponse(r => /\/roles\/[^/]+\/permissions$/.test(r.url()) && r.request().method() === 'PUT')
    await button(permissions, 'Save permissions').click()
    assert.equal((await grant).status(), 204)
    const roles = admin.getByRole('form', { name: `Roles for ${memberName}` })
    await roles.getByLabel('Assigned roles').selectOption({ label: roleName })
    const assignment = admin.waitForResponse(r => /\/users\/[^/]+\/roles$/.test(r.url()) && r.request().method() === 'PUT')
    await button(roles, 'Save roles').click()
    assert.equal((await assignment).status(), 204)
    const stored = (await request(admin, '/users')).find(row => row.email === memberEmail)
    const role = (await request(admin, '/roles')).find(row => row.name === roleName)
    assert.ok(stored.roleIds.includes(role.id))
    assert.deepEqual(role.permissions, ['clients.read'])
  })
  await step('GI04', async () => {
    await signIn(member, memberEmail, memberPassword)
    await link(member, 'Clients').click()
    await heading(member, 'Portefeuille clients').waitFor()
    for (const denied of ['Factures', 'Règlements', 'Administration de l’entreprise', 'Administration plateforme'])
      assert.equal(await link(member, denied).count(), 0)
    await goto(member, '/payments')
    await heading(member, 'Accès refusé').waitFor()
    await request(member, '/payments', 403)
  })
  await step('GI05', async () => {
    await link(admin, 'Clients').click()
    await admin.getByRole('link', { name: 'Nouveau client', exact: true }).click()
    await admin.getByLabel('Référence *', { exact: true }).fill(ref)
    await admin.getByLabel('Raison sociale *', { exact: true }).fill(clientName)
    await button(admin, 'Créer le client').click()
    await heading(admin, clientName).waitFor()
    const id = uuid(new URL(admin.url()).hash.split('/').at(-1))
    await button(admin, 'Modifier le client').click()
    await admin.getByLabel('Raison sociale *', { exact: true }).fill(revisedName)
    await button(admin, 'Enregistrer le client').click()
    await heading(admin, revisedName).waitFor()
    await button(admin, 'Désactiver le client').click()
    await button(admin, 'Confirmer la désactivation').click()
    await button(admin, 'Réactiver le client').waitFor()
    assert.equal((await request(admin, `/clients/${id}`)).isActive, false)
    await button(admin, 'Réactiver le client').click()
    await admin.getByRole('link', { name: 'Nouvelle facture', exact: true }).waitFor()
    client = await request(admin, `/clients/${id}`)
    assert.deepEqual([client.reference, client.companyName, client.isActive], [ref, revisedName, true])
  })
  await step('GI06', async () => {
    await admin.getByRole('link', { name: 'Nouvelle facture', exact: true }).click()
    await heading(admin, 'Nouvelle facture').waitFor()
    await admin.getByLabel('Date de facture').fill(stamp)
    await admin.getByLabel('Description', { exact: true }).fill('Prestation indépendante P6')
    await admin.getByLabel('Prix unitaire HT', { exact: true }).fill('100,00')
    await button(admin, 'Créer le brouillon').click()
    await heading(admin, 'Facture brouillon').waitFor()
    const id = uuid(new URL(admin.url()).hash.split('/').at(-1))
    await button(admin, 'Valider la facture').click()
    await button(admin, 'Confirmer la validation').click()
    await admin.getByRole('heading', { name: /^FAC-2026-/ }).waitFor()
    const detail = await request(admin, `/invoices/${id}`)
    invoice = detail.invoice
    assert.deepEqual([invoice.status, invoice.totalIncludingTax, invoice.customerId], ['Validated', '100.00', client.id])
    assert.equal(detail.customerBillingSnapshot.companyName, revisedName)
    await shot(admin, 'GI06-facture-validee')
  })
  await step('GI07', async () => {
    first = await pay(admin, invoice, '37,25')
    assert.equal(first.amount, '37.25')
    const value = await summary(admin, invoice)
    assert.deepEqual([value.totalPaid, value.outstandingBalance, value.paymentStatus], ['37.25', '62.75', 'PartiallyPaid'])
    await shot(admin, 'GI07-acompte-confirme')
  })
  await step('GI08', async () => {
    await admin.getByRole('link', { name: /Revoir le solde et l’historique/ }).click()
    second = await pay(admin, invoice, '62,75')
    assert.equal(second.amount, '62.75')
    const value = await summary(admin, invoice)
    assert.deepEqual([value.totalPaid, value.outstandingBalance, value.paymentStatus], ['100.00', '0.00', 'Paid'])
  })
  await step('GI09', async () => {
    await goto(admin, `/clients/${client.id}`)
    await admin.getByRole('link', { name: invoice.invoiceNumber, exact: true }).click()
    await heading(admin, invoice.invoiceNumber).waitFor()
    await paymentTotals(admin).waitFor()
    await admin.getByText('Réglée', { exact: true }).waitFor()
    assert.equal(await admin.getByRole('link', { name: 'Enregistrer un règlement', exact: true }).count(), 0)
    const history = await request(admin, `/invoices/${invoice.id}/payments`)
    assert.deepEqual(history.items.map(row => row.id).sort(), [first.id, second.id].sort())
    const ids = [uuid(first.id), uuid(second.id)].map(id => `'${id}'`).join(',')
    assert.equal(sql(`SELECT (SELECT count(*) FROM tmspro.payments WHERE "Id" IN (${ids})),
      (SELECT count(*) FROM tmspro.payment_idempotency WHERE "PaymentId" IN (${ids})),
      (SELECT count(*) FROM tmspro.audit_log WHERE "TargetId" IN (${ids}) AND "Action"='payment.create' AND "Outcome"='success')`), '2|2|2')
    assert.equal(sql(`SELECT count(*) FROM (SELECT i."Id" FROM tmspro.invoices i JOIN tmspro.payments p
      ON (i."TenantId",i."Id")=(p."TenantId",p."InvoiceId")
      GROUP BY i."TenantId",i."Id",i."TotalIncludingTax",i."Status"
      HAVING sum(p."Amount")>i."TotalIncludingTax" OR i."Status"<>'Validated') overpaid`), '0')
    await shot(admin, 'GI09-parcours-solde')
  })
  await step('GI10', async () => {
    const draft = await request(admin, '/invoices', 201, 'POST', {
      customerId: client.id, currency: 'MAD', invoiceDate: stamp,
      lines: [{ description: 'Facture de contrôle', quantity: '1', unitPriceExcludingTax: '100', taxRate: '0' }],
    }, randomUUID())
    unpaid = await request(admin, `/invoices/${draft.id}/validate`, 200, 'POST', { concurrencyVersion: draft.concurrencyVersion }, randomUUID())
    await goto(admin, `/payments/new?invoiceId=${unpaid.id}`)
    await paymentTotals(admin).waitFor()
    await feature(platform, 'Partial payments', false)
    const updatedFeatures = admin.waitForResponse(r => r.url().endsWith('/tenant/features') && r.status() === 200)
    await button(admin, 'Actualiser mes accès').click()
    const features = await (await updatedFeatures).json()
    assert.equal(features.find(row => row.code === 'PARTIAL_PAYMENTS')?.effective, false)
    await admin.getByLabel('Montant (MAD) *', { exact: true }).fill('1,00')
    await button(admin, 'Vérifier et confirmer').click()
    await admin.getByText('Seul le règlement du solde total est autorisé.', { exact: true }).waitFor()
    await request(admin, `/invoices/${unpaid.id}/payments`, 403, 'POST', amountBody('1.00'), randomUUID())
    assert.equal((await summary(admin, unpaid)).outstandingBalance, '100.00')
  })
  await step('GI11', async () => {
    await feature(platform, 'Payments', false)
    await button(admin, 'Actualiser mes accès').click()
    await heading(admin, 'Accès refusé').waitFor()
    await request(admin, `/invoices/${unpaid.id}/payments`, 403, 'POST', amountBody('100.00'), randomUUID())
    assert.equal((await summary(admin, unpaid)).totalPaid, '0.00')
  })
  await step('GI12', async () => {
    await feature(platform, 'Payments', true)
    await feature(platform, 'Invoicing', false)
    await goto(admin, `/clients/${client.id}`)
    await heading(admin, revisedName).waitFor()
    assert.equal(await admin.getByRole('link', { name: 'Nouvelle facture', exact: true }).count(), 0)
    await request(admin, '/invoices', 403, 'POST', {
      customerId: client.id, currency: 'MAD', invoiceDate: stamp,
      lines: [{ description: 'Interdit', quantity: '1', unitPriceExcludingTax: '1', taxRate: '0' }],
    }, randomUUID())
    await request(admin, `/invoices/${unpaid.id}/payments`, 403, 'POST', amountBody('100.00'), randomUUID())
    assert.equal((await request(admin, '/auth/me')).tenant.id, A)
  })
  await step('GI13', async () => {
    await goto(admin, `/invoices/${invoice.id}`)
    await heading(admin, invoice.invoiceNumber).waitFor()
    await paymentTotals(admin).waitFor()
    await admin.getByText('Réglée', { exact: true }).waitFor()
    assert.equal((await request(admin, `/payments/${first.id}`)).amount, '37.25')
    assert.equal((await request(admin, `/invoices/${invoice.id}/payments`)).items.length, 2)
    await goto(admin, `/payments/${first.id}`)
    await heading(admin, 'Règlement enregistré').waitFor()
  })
  await step('GI14', async () => {
    await goto(admin, `/invoices/${invoice.id}`)
    await heading(admin, invoice.invoiceNumber).waitFor()
    await select(admin, B, 'Entreprise B')
    await admin.getByText('Enregistrement introuvable ou inaccessible.', { exact: true }).waitFor()
    assert.equal(await heading(admin, invoice.invoiceNumber).count(), 0)
    await request(admin, `/clients/${client.id}`, 404)
    await request(admin, `/invoices/${invoice.id}`, 404)
    await request(admin, `/payments/${first.id}`, 404)
    await select(admin, A, 'Entreprise A')
    await heading(admin, invoice.invoiceNumber).waitFor()
  })
  await step('GI15', async () => {
    await goto(member, `/clients/${client.id}`)
    await heading(member, revisedName).waitFor()
    await link(admin, 'Administration de l’entreprise').click()
    const permissions = admin.getByRole('form', { name: `Permissions for ${roleName}` })
    await permissions.getByLabel('clients.read', { exact: true }).uncheck()
    const revoked = admin.waitForResponse(r => /\/roles\/[^/]+\/permissions$/.test(r.url()) && r.request().method() === 'PUT')
    await button(permissions, 'Save permissions').click()
    assert.equal((await revoked).status(), 204)
    await button(member, 'Actualiser mes accès').click()
    await heading(member, 'Accès refusé').waitFor()
    assert.equal(await link(member, 'Clients').count(), 0)
    await request(member, `/clients/${client.id}`, 403)
  })
  await step('GI16', async () => {
    const actor = uuid((await request(member, '/auth/me')).id)
    const old = (await member.context().cookies()).find(c => c.name === 'tms-p6-auth')
    assert.ok(old?.httpOnly)
    assert.equal(old.sameSite, 'Lax')
    assert.ok((await member.context().cookies()).every(c => !/^tms-(?:poc|p5b|p4c)-/.test(c.name)))
    sql(`UPDATE tmspro.sessions SET "ExpiresAt"=statement_timestamp()-interval '1 second' WHERE "UserId"='${actor}'`)
    await button(member, 'Actualiser mes accès').click()
    await heading(member, 'Connexion').waitFor()
    await member.getByText('Votre session a expiré. Reconnectez-vous pour continuer.', { exact: true }).waitFor()
    const replay = await fetch(`${origin}/api/v1/auth/me`, { headers: { Cookie: `${old.name}=${old.value}` } })
    assert.equal(replay.status, 401)
    await signIn(member, memberEmail, memberPassword)
    assert.equal((await request(member, '/auth/me')).id, actor)
    assert.equal(await link(member, 'Clients').count(), 0)
  })
  await step('GI17', async () => {
    const who = await request(platform, '/auth/me')
    assert.equal(who.platformRole, 'PlatformSuperAdmin')
    assert.equal(who.tenant, null)
    for (const name of ['Clients', 'Factures', 'Règlements']) assert.equal(await link(platform, name).count(), 0)
    await goto(platform, '/payments')
    await heading(platform, 'Accès aux données de l’entreprise').waitFor()
    for (const path of ['/clients', '/invoices', '/payments']) await request(platform, path, 403)
  })
  await step('GI18', async () => {
    verifyTarget()
    const before = await summary(admin, invoice)
    const sys = sql('SELECT system_identifier FROM pg_control_system()')
    dock('stop', '--timeout', '10', apiContainer)
    try {
      await goto(admin, `/invoices/${invoice.id}`)
      await heading(admin, 'Service indisponible').waitFor()
      assert.equal(await heading(admin, invoice.invoiceNumber).count(), 0)
      assert.equal(await link(admin, 'Règlements').count(), 0)
      await shot(admin, 'GI18-indisponibilite')
    } finally {
      dock('start', apiContainer)
      await waitApi()
    }
    await button(admin, 'Vérifier la connexion').click()
    await heading(admin, invoice.invoiceNumber).waitFor()
    assert.deepEqual(await summary(admin, invoice), before)
    assert.equal(sql('SELECT system_identifier FROM pg_control_system()'), sys)
  })
  await step('GI19', async () => {
    await goto(admin, `/payments/${second.id}`)
    await heading(admin, 'Règlement enregistré').waitFor()
    await admin.reload()
    await heading(admin, 'Règlement enregistré').waitFor()
    assert.equal(await link(admin, 'Règlements').getAttribute('aria-current'), 'page')
    assert.match(admin.url(), new RegExp(`${second.id}$`))
    assert.equal((await request(admin, `/payments/${second.id}`)).amount, '62.75')
  })
  await step('GI20', async () => {
    await admin.setViewportSize({ width: 360, height: 740 })
    await admin.goto(origin)
    await admin.keyboard.press('Tab')
    assert.equal(await admin.locator(':focus').innerText(), 'Aller au contenu')
    await admin.keyboard.press('Enter')
    assert.equal(await admin.locator(':focus').getAttribute('id'), 'app-content')
    await goto(admin, `/invoices/${invoice.id}`)
    await heading(admin, invoice.invoiceNumber).waitFor()
    await paymentTotals(admin).waitFor()
    assert.ok(await admin.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth))
    assert.equal(await link(admin, 'Factures').getAttribute('aria-current'), 'page')
    assert.deepEqual([...foreignRequests], [], 'All browser module requests must use the one frontend origin')
    await shot(admin, 'GI20-mobile')
  })
} catch (error) {
  const safe = secretValues.reduce((text, value) => text.replaceAll(value, '[redacted]'), String(error.message))
  console.error(safe)
  process.exitCode = 1
} finally {
  await browser?.close()
}
