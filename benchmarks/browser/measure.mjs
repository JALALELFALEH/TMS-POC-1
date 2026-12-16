import assert from 'node:assert/strict'
import { createHash } from 'node:crypto'
import { mkdir, writeFile } from 'node:fs/promises'
import { join } from 'node:path'
import { chromium } from 'playwright'

const url = 'http://127.0.0.1:5990'
const { OUTPUT_DIR, P8_OPERATOR_PASSWORD, POC_CHROME_PATH, DATASET_SEED='p8-20261215' } = process.env
assert.ok(OUTPUT_DIR && P8_OPERATOR_PASSWORD)
await mkdir(OUTPUT_DIR)
const rows = []
const calls = []
const captureErrors = []
const inFlight = new Map()
const tid = n => createHash('md5').update(`${DATASET_SEED}:tenant:${n}:0`).digest('hex')
  .replace(/^(.{8})(.{4})(.{4})(.{4})(.{12})$/, '$1-$2-$3-$4-$5')
const browser = await chromium.launch({ executablePath: POC_CHROME_PATH })
let page
try {
  page = await browser.newPage({ viewport: { width: 1440, height: 900 } })
  await page.addInitScript(() => {
    window.p8Long = []
    new PerformanceObserver(list => window.p8Long.push(...list.getEntries().map(x => x.duration)))
      .observe({ type: 'longtask', buffered: true })
  })
  page.on('request', req => {
    const path = new URL(req.url()).pathname
    if (!path.startsWith('/api/v1/')) return
    let done
    const settled = new Promise(resolve => { done = resolve })
    inFlight.set(req, { started: performance.now(), path, done, settled })
  })
  page.on('requestfinished', req => {
    const timing = inFlight.get(req)
    if (!timing) return
    const ms = performance.now() - timing.started
    void (async () => {
      const response = await req.response()
      assert.ok(response, 'Finished API request is missing its response')
      calls.push({ method: req.method(), path: timing.path, ms, status: response.status(),
        bodyBytes: (await req.sizes()).responseBodySize })
    })().catch(error => {
      captureErrors.push({ path: timing.path, message: error.message })
    }).finally(() => {
      inFlight.delete(req)
      timing.done()
    })
  })
  page.on('requestfailed', req => {
    const timing = inFlight.get(req)
    if (!timing) return
    calls.push({ method: req.method(), path: timing.path, ms: performance.now() - timing.started,
      status: null, bodyBytes: null, failure: req.failure()?.errorText })
    inFlight.delete(req)
    timing.done()
  })
  async function measure(name, operation) {
    const start = performance.now()
    await operation()
    rows.push({ name, ms: performance.now() - start, ...await page.evaluate(() => ({
      domNodes: document.getElementsByTagName('*').length,
      longTasksCumulative: window.p8Long,
      heapBytes: performance.memory?.usedJSHeapSize ?? null,
    })) })
  }
  const heading = name => page.getByRole('heading', { name, exact: true }).waitFor()
  await measure('cold document and login view', async () => { await page.goto(`${url}/#/login`); await heading('Connexion') })
  await page.getByLabel('Email', { exact: true }).fill('p8-101@example.test')
  await page.getByLabel('Mot de passe').fill(P8_OPERATOR_PASSWORD)
  await measure('sign in and dashboard', async () => {
    await page.getByRole('button', { name: 'Se connecter', exact: true }).click()
    await heading('Tableau de bord')
  })
  await measure('select first tenant', async () => {
    await page.getByLabel('Entreprise active').selectOption(tid(1))
    await page.locator('.session-summary strong').filter({hasText: 'Fictional P8 Company 1'}).waitFor()
  })
  async function list(path, responsePath, title) {
    const response = page.waitForResponse(r => new URL(r.url()).pathname === `/api/v1/${responsePath}` && r.status() === 200)
    await page.goto(`${url}/#/${path}`)
    await heading(title)
    const result = await (await response).json()
    assert.ok(result.items.length > 0 && result.items.length <= 25 && result.hasMore)
    return result.items
  }
  await measure('customer list', () => list('clients', 'clients', 'Portefeuille clients'))
  let invoices
  await measure('invoice list', async () => { invoices = await list('invoices','invoices','Factures') })
  const validated = invoices.find(x => x.status === 'Validated')
  assert.ok(validated)
  await measure('invoice detail and balance', async () => {
    await page.goto(`${url}/#/invoices/${validated.id}`)
    await heading(validated.invoiceNumber)
    await page.getByLabel('Solde confirmé par le serveur').waitFor()
  })
  await measure('payment history', () => list('payments','payments','Règlements'))
  await measure('tenant switch and invoice list', async () => {
    await page.getByLabel('Entreprise active').selectOption(tid(2))
    await page.locator('.session-summary strong').filter({hasText: 'Fictional P8 Company 2'}).waitFor()
    await list('invoices','invoices','Factures')
  })
  // Drain request and size capture after the measured milestones, while the page is still open.
  await page.waitForLoadState('networkidle', { timeout: 10000 })
  const deadline = AbortSignal.timeout(10000)
  while (inFlight.size && !deadline.aborted) {
    let abort
    const timeout = new Promise(resolve => {
      abort = resolve
      deadline.addEventListener('abort', abort, { once: true })
      if (deadline.aborted) resolve()
    })
    try {
      await Promise.race([Promise.all([...inFlight.values()].map(x => x.settled)), timeout])
    } finally {
      deadline.removeEventListener('abort', abort)
    }
  }
  assert.equal(inFlight.size, 0, 'Pending API timing captures')
  assert.deepEqual(captureErrors, [])
  console.log(`Browser ${browser.version()}: ${rows.length} production asset measurements, ${calls.length} API captures`)
} finally {
  await browser.close()
  await writeFile(join(OUTPUT_DIR,'browser.json'), JSON.stringify({rows,calls,captureErrors},null,2))
}
