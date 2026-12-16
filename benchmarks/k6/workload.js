import http from 'k6/http'
import crypto from 'k6/crypto'
import exec from 'k6/execution'
import { sleep } from 'k6'
import { Counter, Rate, Trend } from 'k6/metrics'

const base = (__ENV.API_BASE_URL || 'http://127.0.0.1:5980').replace(/\/$/, '')
const seed = __ENV.DATASET_SEED || 'p8-20261215'
const tenants = Number(__ENV.TENANTS || 2)
const invoiceCount = Number(__ENV.INVOICES || 10000)
const vus = Number(__ENV.VUS || 20)
const warm = Number(__ENV.WARM_SECONDS || 120)
const seconds = Number(__ENV.DURATION_SECONDS || 600)
const rate = Number(__ENV.ARRIVAL_RATE || 0)
const mode = __ENV.MODE || 'mixed'
const level = __ENV.LEVEL || 'L1'
const run = __ENV.RUN_ID
const output = __ENV.OUTPUT_DIR
const tenantPool = (__ENV.TENANT_POOL || Array.from({ length: tenants }, (_, i) => i + 1).join(','))
  .split(',').map(Number)
const operatorPassword = __ENV.P8_OPERATOR_PASSWORD ||
  (__ENV.P8_SEED_FILE ? open(__ENV.P8_SEED_FILE).match(/^POC_SEED_ADMIN_A_PASSWORD=([^\r\n]+)\r?$/m)?.[1] : null)
if (!/^https?:\/\/127\.0\.0\.1:\d+$/.test(base) || !run || !/^[A-Za-z0-9-]{1,18}$/.test(run) ||
    !output || !operatorPassword || !Number.isInteger(vus) || vus < 1 || vus > 100 ||
    !Number.isInteger(seconds) || seconds < 1 || seconds > 3600 ||
    !Number.isInteger(warm) || warm < 0 || warm > 300 ||
    !Number.isInteger(rate) || rate < 0 || rate > 100 ||
    tenantPool.some(t => !Number.isInteger(t) || t < 1 || t > tenants)) throw new Error('Invalid isolated fixture settings')

const kinds = ['customerList', 'invoiceList', 'invoiceDetail', 'paymentHistory', 'paymentSummary',
  'customerCreate', 'invoiceCreate', 'invoiceValidate', 'paymentPost']
const [read, write, financial, errors] = level === 'L2' ? [350, 800, 1200, .005] : [200, 500, 750, .001]
const thresholds = {
  'unexpected{phase:measured}': [`rate<${errors}`],
  ...(rate ? { dropped_iterations: [`count<=${Math.floor(seconds * rate * .01)}`],
    'business_ok{phase:measured}': [`count>=${Math.ceil(seconds * rate * .98)}`] } : {}),
}
for (const name of (mode === 'mixed' ? kinds : [mode])) {
  if (!kinds.includes(name)) throw new Error('Unknown endpoint')
  const limit = name === 'invoiceValidate' || name === 'paymentPost' ? financial :
    name.endsWith('Create') ? write : read
  thresholds[`endpoint_ms{phase:measured,op:${name}}`] = [`p(95)<${limit}`, `p(99)<${limit * 2}`]
  thresholds[`business_ok{phase:measured,op:${name}}`] = ['count>0']
}
for (const name of [...kinds, 'login', 'selectTenant', 'csrf', 'authTenant']) {
  for (const phase of ['measured', 'setup']) {
    for (const metric of ['requests', 'bytes', 'business_ok', 'unexpected_count', 'conflicts', 'rate_limited', 'network']) {
      const key = `${metric}{phase:${phase},op:${name}}`
      thresholds[key] ??= ['count>=0']
    }
    thresholds[`endpoint_ms{phase:${phase},op:${name}}`] ??= ['p(95)>=0']
  }
}
for (const metric of ['requests', 'business_ok', 'unexpected_count', 'conflicts', 'rate_limited', 'network', 'fin_ok']) {
  thresholds[`${metric}{phase:measured}`] ??= ['count>=0']
}
thresholds['endpoint_ms{phase:measured}'] = ['p(95)>=0']
thresholds['workload_state_miss{phase:measured}'] = ['count==0']
export const options = {
  noCookiesReset: true,
  discardResponseBodies: true,
  summaryTrendStats: ['min', 'med', 'p(95)', 'p(99)', 'max', 'avg', 'count'],
  systemTags: ['status', 'method', 'name', 'scenario', 'error_code'],
  thresholds,
  scenarios: {
    workload: rate
      ? { executor: 'constant-arrival-rate', rate, timeUnit: '1s', preAllocatedVUs: vus, maxVUs: vus, duration: `${warm + seconds}s`, gracefulStop: '8s' }
      : { executor: 'constant-vus', vus, duration: `${warm + seconds}s`, gracefulStop: '8s' },
  },
}
const reqs = new Counter('requests')
const bytes = new Counter('bytes')
const endpoint = new Trend('endpoint_ms', true)
const ok = new Counter('business_ok')
const fin = new Counter('fin_ok')
const unexpected = new Rate('unexpected')
const unexpectedCount = new Counter('unexpected_count')
const conflicts = new Counter('conflicts')
const limited = new Counter('rate_limited')
const network = new Counter('network')
const isolation = new Counter('isolation_violations')
const stateMiss = new Counter('workload_state_miss')
let session
let n = 0
let randomState
const draft = [], payable = []
const date = '2026-12-15'
const key = name => `p8-${run}-${exec.vu.idInTest}-${n}-${name}`
const yearSize = (t) => {
  const large = Math.floor(invoiceCount * .6)
  return t === 1 ? large : Math.floor((invoiceCount - large) / (tenants - 1)) +
    Number(t <= 1 + (invoiceCount - large) % (tenants - 1))
}
function id(kind, t, i) {
  return crypto.md5(`${seed}:${kind}:${t}:${i}`, 'hex').replace(
    /^(.{8})(.{4})(.{4})(.{4})(.{12})$/, '$1-$2-$3-$4-$5')
}
function draw() {
  randomState = (Math.imul(1664525, randomState) + 1013904223) >>> 0
  return randomState / 4294967296
}
function request(op, path, status, phase, method = 'GET', value, csrf, receipt) {
  const tags = { phase, op, name: op }
  const headers = method === 'GET' ? {} : {
    'Content-Type': 'application/json', 'X-CSRF-TOKEN': csrf,
    ...(receipt ? { 'Idempotency-Key': receipt } : {}),
  }
  const response = http.request(method, `${base}/api/v1${path}`, value === undefined ? undefined : JSON.stringify(value),
    { tags, headers, redirects: 0, timeout: '7s', responseType: 'text' })
  const passed = response.status === status
  reqs.add(1, tags)
  bytes.add(response.body ? response.body.length : 0, tags)
  endpoint.add(response.timings.duration, tags)
  unexpected.add(!passed, tags)
  unexpectedCount.add(+!passed, tags)
  conflicts.add(+(response.status === 409), tags)
  limited.add(+(response.status === 429), tags)
  network.add(+(response.status === 0), tags)
  ok.add(+passed, tags)
  fin.add(+(passed && (op === 'invoiceValidate' || op === 'paymentPost')), tags)
  if (!passed) {
    if (n < 3) console.warn(`${op}: expected ${status}, obtained ${response.status}; network code ${response.error_code || '-'}`)
    return null
  }
  return status === 204 ? true : response.json()
}
function login() {
  const vu = exec.vu.idInTest
  randomState = (vu * 691 + 8027) >>> 0
  // Warm-up authentication uses distinct fictional accounts; stagger the password hash work.
  if (!rate) sleep((vu - 1) * 3.35)
  const t = tenantPool.length > 1 && (vu - 1) % 10 < 6 ? tenantPool[0] :
    tenantPool[tenantPool.length === 1 ? 0 : 1 + ((vu - 1) % 10 + Math.floor((vu - 1) / 10) * 4 - 6) % (tenantPool.length - 1)]
  const email = `p8-${vu}@example.test`
  let token = request('csrf', '/auth/csrf', 200, 'setup')?.token
  if (!token || !request('login', '/auth/login', 204, 'setup', 'POST', { email, password: operatorPassword }, token))
    exec.test.abort('P8 authentication failed before business load')
  token = request('csrf', '/auth/csrf', 200, 'setup')?.token
  const tenant = id('tenant', t, 0)
  if (!token || !request('selectTenant', '/auth/select-tenant', 204, 'setup', 'POST', { tenantId: tenant }, token))
    exec.test.abort('P8 tenant selection failed')
  token = request('csrf', '/auth/csrf', 200, 'setup')?.token
  const who = request('authTenant', '/auth/me', 200, 'setup')
  if (!token || who?.tenant?.id !== tenant || who?.platformRole)
    exec.test.abort('P8 session scope mismatch')
  session = { t, token }
}
// Per-VU state makes financial writes independent; this sequence is exactly 20/25/15/15/5/10/5/5.
const cycle = ['customerList','invoiceList','invoiceCreate','invoiceDetail','invoiceList','paymentHistory',
  'customerList','invoiceValidate','invoiceList','invoiceDetail','paymentPost','customerList','paymentSummary',
  'invoiceList','customerCreate','invoiceCreate','invoiceDetail','paymentHistory','customerList','invoiceList']
function doOp(op, phase, sampled, index, payableIndex) {
  const { t, token } = session
  const selected = id('invoice', t, sampled)
  const payableId = id('invoice', t, payableIndex)
  const q = draw()
  if (op === 'customerList') return request(op, `/clients?page=${1 + index % 4}&pageSize=25${q < .35 ? '&search=Atlas' : q < .65 ? '&search=P8-C-17&active=true' : ''}`, 200, phase)
  if (op === 'invoiceList') return request(op, `/invoices?page=${1 + index % 4}&pageSize=25${q < .35 ? '&status=Validated&fromDate=2025-01-01&throughDate=2025-12-31' : q < .65 ? '&status=Draft' : ''}`, 200, phase)
  if (op === 'invoiceDetail') {
    const result = request(op, `/invoices/${selected}`, 200, phase)
    if (result && result.invoice?.id !== selected) {
      isolation.add(1)
      exec.test.abort('Invoice identity invariant failed')
    }
    return result
  }
  if (op === 'paymentHistory') return request(op, `/invoices/${payableId}/payments?pageSize=25`, 200, phase)
  if (op === 'paymentSummary') return request(op, `/invoices/${payableId}/payment-summary`, 200, phase)
  if (op === 'customerCreate') return request(op, '/clients', 201, phase, 'POST',
    { reference: key('c').toUpperCase(), companyName: `Fictional workload client ${n}` }, token)
  if (op === 'invoiceCreate') {
    let c = 1 + index % Math.max(100, Math.floor(yearSize(t) / 10))
    if (c % 10 === 0) c--
    const created = request(op, '/invoices', 201, phase, 'POST',
      { customerId: id('customer', t, c), currency: 'MAD', invoiceDate: date,
        lines: [{ description: 'Fictional load service', quantity: '1', unitPriceExcludingTax: '100.00', taxRate: '20' }] },
      token, key('draft'))
    if (created && draft.length < 4) draft.push(created)
    return created
  }
  if (op === 'invoiceValidate') {
    const picked = draft.shift()
    if (!picked) { stateMiss.add(1, { phase, op }); return null }
    const validated = request(op, `/invoices/${picked.id}/validate`, 200, phase, 'POST',
      { concurrencyVersion: picked.concurrencyVersion }, token, key('validate'))
    if (validated && payable.length < 4) payable.push(validated.id)
    return validated
  }
  if (op === 'paymentPost') {
    const invoice = payable.shift()
    if (!invoice) { stateMiss.add(1, { phase, op }); return null }
    return request(op, `/invoices/${invoice}/payments`, 201, phase, 'POST',
      { currency: 'MAD', amount: q < .5 ? '30.00' : '120.00', paymentDate: date, paymentMethod: 'BankTransfer' },
      token, key('payment'))
  }
}
export default function () {
  if (!session) login()
  n++
  const count = yearSize(session.t)
  const sampled = 1 + Math.floor(draw() * count)
  const index = 1 + Math.floor(draw() * count)
  const p = index % 20 >= 3 ? index : index + 3 <= count ? index + 3 : 3
  const phase = Date.now() - exec.scenario.startTime >= warm * 1000 ? 'measured' : 'warm'
  const op = mode === 'mixed' ? cycle[(n - 1) % cycle.length] : mode
  if (mode === 'invoiceValidate' || mode === 'paymentPost') {
    doOp('invoiceCreate', 'setup', sampled, index, p)
    if (mode === 'paymentPost') doOp('invoiceValidate', 'setup', sampled, index, p)
  }
  doOp(op, phase, sampled, index, p)
  if (!rate) sleep(.5 + draw())
}
export function handleSummary(data) {
  return { [`${output}/summary.json`]: JSON.stringify(data, null, 2),
    stdout: `${level} ${mode}: ${JSON.stringify(Object.fromEntries(Object.entries(data.metrics)
      .filter(([k]) => ['requests{phase:measured}', 'business_ok{phase:measured}', 'unexpected{phase:measured}', 'dropped_iterations'].includes(k))
      .map(([k, v]) => [k, v.values]))) }\n` }
}
