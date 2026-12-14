import assert from 'node:assert/strict'
import { chromium } from 'playwright'

const base = 'http://127.0.0.1:5174'
const password = process.env.POC_SEED_ACCOUNTANT_A_PASSWORD
let browser
let stage = 'launch'
try {
  assert.ok(password)
  browser = await chromium.launch({ executablePath: process.env.POC_CHROME_PATH, headless: true })
  const context = await browser.newContext()
  const page = await context.newPage()
  const authStatuses = []
  page.on('response', response => {
    const path = new URL(response.url()).pathname
    if (path.startsWith('/api/v1/auth/')) authStatuses.push(`${response.status()} ${path}`)
  })
  page.setDefaultTimeout(8000)
  stage = 'load login form'
  await page.goto(`${base}/#/login`)
  await page.getByLabel('Email').fill('accountant-a@example.test')
  await page.getByLabel('Password').fill(password)
  stage = 'login request'
  await page.getByRole('button', { name: 'Sign in', exact: true }).click()
  try {
    await page.getByRole('heading', { name: 'Dashboard' }).waitFor()
  } catch {
    console.error(`Auth HTTP results: ${authStatuses.join(', ')}`)
    throw new Error('Login did not render a dashboard.')
  }
  stage = 'tenant selector after multi-membership login'
  const selector = page.getByRole('combobox', { name: 'Enterprise', exact: true })
  await selector.waitFor()
  assert.equal(await selector.inputValue(), '')
  stage = 'development session cookie attributes'
  assert.equal((await context.cookies()).find(cookie => cookie.name === 'tms-poc-auth')?.httpOnly, true)
  assert.equal((await context.cookies()).find(cookie => cookie.name === 'tms-poc-auth')?.secure, false)

  stage = 'tenant selection'
  await selector.selectOption({ label: 'Entreprise B' })
  await page.getByText('Current enterprise:', { exact: false }).filter({ hasText: 'Entreprise B' }).waitFor()
  assert.equal((await context.request.get(`${base}/api/v1/isolation-records`)).status(), 403)
  await selector.selectOption({ label: 'Entreprise A' })
  await page.getByText('Current enterprise:', { exact: false }).filter({ hasText: 'Entreprise A' }).waitFor()
  assert.equal((await context.request.get(`${base}/api/v1/isolation-records`)).status(), 200)

  stage = 'denial and browser storage'
  await page.goto(`${base}/#/admin`)
  await page.getByRole('heading', { name: 'Access denied' }).waitFor()
  assert.equal((await context.request.get(`${base}/api/v1/users`)).status(), 403)
  assert.deepEqual(await page.evaluate(() => [window.localStorage.length, window.sessionStorage.length]), [0, 0])
  const old = (await context.cookies()).find(cookie => cookie.name === 'tms-poc-auth')
  assert.ok(old)

  stage = 'logout and replay'
  await page.getByRole('button', { name: 'Sign out', exact: true }).click()
  await page.getByRole('heading', { name: 'Sign in' }).waitFor()
  assert.equal((await context.request.get(`${base}/api/v1/auth/me`)).status(), 401)
  await context.addCookies([old])
  await page.evaluate(() => window.localStorage.setItem('platformRole', 'PlatformSuperAdmin'))
  await page.goto(`${base}/#/admin`)
  await page.getByRole('heading', { name: 'Sign in' }).waitFor()
  assert.equal((await context.request.get(`${base}/api/v1/users`)).status(), 401)
  console.log('PASS: browser login, tenant selection, authorization denial, storage, logout, and revoked-cookie replay.')
} catch {
  console.error(`Playwright verification failed at: ${stage}.`)
  process.exitCode = 1
} finally {
  await browser?.close()
}
