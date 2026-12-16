import assert from 'node:assert/strict'
import { createHash, randomUUID } from 'node:crypto'

const origin = 'http://127.0.0.1:5980'
const password = process.env.P8_OPERATOR_PASSWORD
assert.ok(password)
const seed = process.env.DATASET_SEED || 'p8-20261215'
const date = '2026-12-15'
const id = (kind, t, i) => createHash('md5').update(`${seed}:${kind}:${t}:${i}`).digest('hex')
  .replace(/^(.{8})(.{4})(.{4})(.{4})(.{12})$/, '$1-$2-$3-$4-$5')
function session() {
  const jar = new Map()
  let csrf
  async function req(path, method = 'GET', data, key) {
    const headers = { cookie: [...jar].map(([k,v]) => `${k}=${v}`).join('; ') }
    if (method !== 'GET') Object.assign(headers, { 'Content-Type': 'application/json', 'X-CSRF-TOKEN': csrf })
    if (key) headers['Idempotency-Key'] = key
    const r = await fetch(`${origin}/api/v1${path}`, { method, headers, body: JSON.stringify(data), redirect: 'manual',
      signal: AbortSignal.timeout(8000) })
    for (const entry of r.headers.getSetCookie()) {
      const pair = entry.split(';')[0]
      const eq = pair.indexOf('=')
      jar.set(pair.slice(0,eq), pair.slice(eq+1))
    }
    return { status:r.status, body:r.status === 204 ? undefined : await r.json() }
  }
  const expect = async (status, ...args) => {
    const r = await req(...args)
    assert.equal(r.status, status, `${args[1] ?? 'GET'} ${args[0]}`)
    return r.body
  }
  return { req, expect, async login(index, tenant) {
    csrf = (await expect(200, '/auth/csrf')).token
    await expect(204, '/auth/login', 'POST', { email:`p8-${index}@example.test`,password })
    csrf = (await expect(200, '/auth/csrf')).token
    await expect(204, '/auth/select-tenant', 'POST', { tenantId:id('tenant', tenant, 0) })
    csrf = (await expect(200, '/auth/csrf')).token
    const who = await expect(200, '/auth/me')
    assert.equal(who.tenant.id, id('tenant',tenant,0))
    assert.equal(who.platformRole, null)
  } }
}
const a = session(), b = session(), c = session()
await Promise.all([a.login(102,1),b.login(103,1),c.login(104,2)])
const create = () => a.expect(201,'/invoices','POST',{
  customerId:id('customer',1,1),currency:'MAD',invoiceDate:date,
  lines:[{ description:'Fictional P8 financial race',quantity:'1',unitPriceExcludingTax:'10000',taxRate:'0' }],
},randomUUID())
const validate = (actor, invoice, key = randomUUID()) => actor.req(`/invoices/${invoice.id}/validate`,'POST',
  { concurrencyVersion:invoice.concurrencyVersion },key)
const draft = await Promise.all([create(),create(),create()])
const validated = await Promise.all([validate(a,draft[0]),validate(b,draft[1])])
assert.deepEqual(validated.map(x=>x.status),[200,200])
const seq = validated.map(x=>Number(x.body.invoiceNumber.slice(-6))).sort((x,y)=>x-y)
assert.equal(seq[1]-seq[0],1,'Run serially outside other financial writers')
const race = await Promise.all([validate(a,draft[2]),validate(b,draft[2])])
assert.deepEqual(race.map(x=>x.status).sort(),[200,409])
const pay = (actor, invoice, amount, key = randomUUID()) => actor.req(`/invoices/${invoice.id}/payments`,'POST',{
  amount,paymentMethod:'BankTransfer',currency:'MAD',paymentDate:date,
},key)
assert.equal((await pay(a,draft[0],'8000.00')).status,201)
const posts = await Promise.all([pay(a,draft[0],'1500.00'),pay(b,draft[0],'1500.00')])
assert.deepEqual(posts.map(x=>x.status).sort(),[201,409])
const summary = await a.expect(200,`/invoices/${draft[0].id}/payment-summary`)
assert.deepEqual([summary.totalPaid,summary.outstandingBalance],['9500.00','500.00'])
const key = randomUUID()
const duplicate = await Promise.all([pay(a,draft[1],'10000.00',key),pay(a,draft[1],'10000.00',key)])
assert.deepEqual(duplicate.map(x=>x.status),[201,201])
assert.equal(duplicate[0].body.id,duplicate[1].body.id)
const history = await a.expect(200,`/invoices/${draft[1].id}/payments`)
assert.deepEqual(history.items.map(x=>x.id),[duplicate[0].body.id])
await c.expect(404,`/invoices/${draft[1].id}`)
await c.expect(404,`/invoices/${draft[1].id}/payment-summary`)
await c.expect(404,`/payments/${duplicate[0].body.id}`)
console.log('PASS: consecutive invoice numbering; single validation; 1500/1500 race on 2000 balance; same-key payment; tenant read isolation')
