import assert from 'node:assert/strict'
import { chromium } from 'playwright'

const origin = 'http://127.0.0.1:5174'
const action = '/tenant/configurable-action'
const code = 'POC_CONFIGURABLE_ACTION'
const A = '10000000-0000-4000-8000-000000000001'
const B = '10000000-0000-4000-8000-000000000002'
const path = tenant => `/admin/tenants/${tenant}/features`
let browser
let stage = 'launch'

async function signIn(alias, key) {
  const context = await browser.newContext()
  const page = await context.newPage()
  page.setDefaultTimeout(9000)
  await page.goto(`${origin}/#/login`)
  await page.getByLabel('Email').fill(`${alias}@example.test`)
  const password = process.env[`POC_SEED_${key}_PASSWORD`]
  assert.ok(password)
  await page.getByLabel('Password').fill(password)
  await page.getByRole('button', { name: 'Sign in', exact: true }).click()
  await page.getByRole('heading', { name: 'Dashboard', exact: true }).waitFor()
  return { context, page }
}

async function mutation(context, route, method, data) {
  const token = await context.request.get(`${origin}/api/v1/auth/csrf`)
  assert.equal(token.status(), 200)
  return context.request.fetch(`${origin}/api/v1${route}`, {
    method, data, headers: { 'X-CSRF-TOKEN': (await token.json()).token },
  })
}

async function entitlement(context, tenant) {
  const response = await context.request.get(`${origin}/api/v1${path(tenant)}`)
  assert.equal(response.status(), 200)
  return (await response.json()).find(row => row.definition.code === code)
}

async function prepareDisabled(context, tenant) {
  const row = await entitlement(context, tenant)
  if (!row.configured) return
  const response = await mutation(context, `${path(tenant)}/${code}`, 'PUT', { enabled: false, version: row.version })
  assert.equal(response.status(), 200)
}

async function toggle(page, card, label, text) {
  page.once('dialog', dialog => dialog.accept())
  await card.getByRole('button', { name: label, exact: true }).click()
  await card.getByText(text, { exact: true }).waitFor()
}

async function setLimit(page, card, limit) {
  const form = card.getByRole('form', { name: 'Feature configuration' })
  await form.getByLabel('Quantity limit').fill(String(limit))
  page.once('dialog', dialog => dialog.accept())
  const saved = page.waitForResponse(response => response.url().endsWith('/configuration') && response.request().method() === 'PUT')
  await form.getByRole('button', { name: 'Save limit' }).click()
  assert.equal((await saved).status(), 200)
  await page.getByText('Changes saved.', { exact: true }).waitFor()
}

async function runAction(page, quantity, acceptedText) {
  await page.getByLabel('Quantity', { exact: true }).fill(String(quantity))
  await page.getByRole('button', { name: 'Execute test action' }).click()
  await page.getByText(acceptedText, { exact: true }).waitFor()
}

try {
  browser = await chromium.launch({ executablePath: process.env.POC_CHROME_PATH, headless: true })
  stage = 'platform sign-in, company navigation, dependency display'
  const platform = await signIn('platform', 'PLATFORM')
  await prepareDisabled(platform.context, A)
  await prepareDisabled(platform.context, B)
  await platform.page.getByRole('link', { name: 'Platform administration' }).click()
  await platform.page.getByRole('heading', { name: 'Platform overview' }).waitFor()
  await platform.page.getByText('Total companies').waitFor()
  await platform.page.getByRole('link', { name: 'Companies', exact: true }).click()
  await platform.page.getByLabel('Search companies').fill('Entreprise A')
  await platform.page.getByRole('button', { name: 'Search', exact: true }).click()
  await platform.page.getByRole('link', { name: 'Entreprise A', exact: true }).click()
  await platform.page.getByRole('heading', { name: 'Entreprise A', exact: true }).waitFor()
  await platform.page.getByRole('region', { name: 'Payments', exact: true }).getByText('Requires: INVOICING').waitFor()
  const card = platform.page.getByRole('region', { name: 'Configurable test action' })

  stage = 'grant and configure A; reject B and invalid configuration'
  await toggle(platform.page, card, 'Enable feature', 'Configured: Enabled · Effective: Available')
  const invalid = card.getByLabel('Quantity limit')
  await invalid.fill('0')
  assert.equal(await invalid.evaluate(input => input.checkValidity()), false)
  const current = await entitlement(platform.context, A)
  assert.equal((await mutation(platform.context, `${path(A)}/${code}/configuration`, 'PUT',
    { version: current.version, schemaVersion: 1, limit: 0 })).status(), 400)
  await setLimit(platform.page, card, 4)
  const clientA = await signIn('accountant-a', 'ACCOUNTANT_A')
  const clientB = await signIn('admin-b', 'ADMIN_B')
  await runAction(clientA.page, 4, 'Quantity 4 accepted (limit 4).')
  await clientB.page.getByText('The configurable test action is unavailable.').waitFor()
  assert.equal((await mutation(clientB.context, action, 'POST', { quantity: 1 })).status(), 403)
  await clientB.page.goto(`${origin}/#/platform`)
  await clientB.page.getByRole('heading', { name: 'Access denied' }).waitFor()
  assert.equal((await clientB.context.request.get(`${origin}/api/v1/admin/tenants`)).status(), 403)

  stage = 'revoke without logout and deny direct request'
  await toggle(platform.page, card, 'Revoke feature', 'Configured: Disabled · Effective: Unavailable')
  await runAction(clientA.page, 1, 'This feature is unavailable or you no longer have permission.')
  assert.equal((await mutation(clientA.context, action, 'POST', { quantity: 1 })).status(), 403)
  assert.equal((await clientA.context.request.get(`${origin}/api/v1/auth/me`)).status(), 200)

  stage = 'reactivate, lower the limit, and inspect history'
  await toggle(platform.page, card, 'Enable feature', 'Configured: Enabled · Effective: Available')
  await clientA.page.getByRole('button', { name: 'Refresh features' }).click()
  await runAction(clientA.page, 4, 'Quantity 4 accepted (limit 4).')
  await setLimit(platform.page, card, 2)
  await runAction(clientA.page, 3, 'The quantity is outside the permitted limit or the request failed.')
  await runAction(clientA.page, 2, 'Quantity 2 accepted (limit 2).')
  await platform.page.getByRole('heading', { name: 'Configuration history' }).waitFor()
  const history = platform.page.getByRole('table').getByRole('row')
  await history.filter({ hasText: 'commercial.feature.revoke' }).first().waitFor()
  await history.filter({ hasText: 'commercial.feature.configuration' }).filter({ hasText: '"limit": 2' }).first().waitFor()
  console.log('PASS: platform grant, configured limits, dependencies, both tenant contexts, live revoke/reactivate, direct denial, invalid input and commercial history.')
} catch (error) {
  const safe = error instanceof Error && error.name === 'AssertionError'
    ? ` (expected ${error.expected}, received ${error.actual})` : ''
  console.error(`Commercial Playwright verification failed at: ${stage}${safe}.`)
  process.exitCode = 1
} finally {
  await browser?.close()
}
