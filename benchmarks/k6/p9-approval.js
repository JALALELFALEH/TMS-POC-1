import http from 'k6/http'
import exec from 'k6/execution'
import { sleep } from 'k6'
import { Counter, Trend } from 'k6/metrics'

// Short, serial extension of the P8 HTTP runner. Never use accepted fixtures.
const base = __ENV.API_BASE_URL || 'http://127.0.0.1:6080'
const a = '10000000-0000-4000-8000-000000000001'
const warm = Number(__ENV.WARM_SECONDS || 6)
const measured = Number(__ENV.DURATION_SECONDS || 30)
const run = __ENV.RUN_ID
const output = __ENV.OUTPUT_DIR
const adminPassword = __ENV.POC_SEED_ADMIN_A_PASSWORD
const reviewerPassword = __ENV.POC_SEED_ACCOUNTANT_A_PASSWORD
if (base !== 'http://127.0.0.1:6080' || !/^[a-zA-Z0-9-]{1,18}$/.test(run || '') ||
    !output || !adminPassword || !reviewerPassword || !Number.isInteger(warm) || warm < 0 || warm > 30 ||
    !Number.isInteger(measured) || measured < 10 || measured > 120)
  throw new Error('Unexpected P9 benchmark settings')
const commands = ['submit', 'approve', 'validate-approved']
export const options = {
  vus:1, duration:`${warm + measured}s`, noCookiesReset:true,
  summaryTrendStats:['med','p(95)','p(99)','max','count'],
  thresholds:{
    http_req_failed:['rate==0'],
    ...Object.fromEntries(commands.flatMap(op=>[
      [`approval_ms{phase:measured,op:${op}}`,['p(95)<750','p(99)<1500']],
      [`approval_count{phase:measured,op:${op}}`,['count>0']],
    ])),
  },
}
const latency=new Trend('approval_ms',true)
const count=new Counter('approval_count')

function user(email,password) {
  const jar = new http.CookieJar()
  let csrf
  function req(expected,path,method='GET',body,key) {
    const headers = method === 'GET' ? {} : { 'X-CSRF-TOKEN':csrf, 'Content-Type':'application/json' }
    if(key) headers['Idempotency-Key']=key
    const result=http.request(method,`${base}/api/v1${path}`,body === undefined ? undefined : JSON.stringify(body),
      { jar, headers, timeout:'8s', redirects:0 })
    if(result.status!==expected) exec.test.abort(`${method} ${path}: expected ${expected}, received ${result.status}`)
    return result
  }
  const readCsrf=()=>req(200,'/auth/csrf').json().token
  csrf=readCsrf()
  req(204,'/auth/login','POST',{email,password})
  csrf=readCsrf()
  req(204,'/auth/select-tenant','POST',{tenantId:a})
  csrf=readCsrf()
  return req
}
export function setup() {
  const admin=user('admin-a@example.test',adminPassword)
  const member=admin(200,'/users').json().find(u=>u.email==='accountant-a@example.test')
  if(!member) exec.test.abort('Missing P9 fictional reviewer')
  const role=admin(201,'/roles','POST',{name:`P9 performance ${run}`}).json()
  admin(204,`/roles/${role.id}/permissions`,'PUT',{permissions:['invoices.read','invoices.approve']})
  admin(204,`/users/${member.id}/roles`,'PUT',{roleIds:[role.id]})
  return {customer:admin(201,'/clients','POST',{reference:`P9-PERF-${run}`,companyName:'Fictional performance customer'}).json().id}
}
let submit, reviewer
export default function ({customer}) {
  submit ??= user('admin-a@example.test',adminPassword)
  reviewer ??= user('accountant-a@example.test',reviewerPassword)
  const key = op=>`p9-${run}-${exec.scenario.iterationInTest}-${op}`
  const invoice=submit(201,'/invoices','POST',{customerId:customer,currency:'MAD',invoiceDate:'2026-12-16',
    lines:[{description:'Fictional approval benchmark',quantity:'1',unitPriceExcludingTax:'10000',taxRate:'0'}]},key('draft')).json()
  const path=`/invoices/${invoice.id}`
  const before=submit(200,`${path}/approval`).json()
  if(!before.required) exec.test.abort('The P9 approval benchmark invoice must require approval')
  const command={concurrencyVersion:invoice.concurrencyVersion,policyVersion:before.policyVersion}
  function record(op,response) {
    const phase = Date.now() - exec.scenario.startTime >= warm * 1000 ? 'measured' : 'warm'
    latency.add(response.timings.duration,{op,phase})
    count.add(1,{op,phase})
    return response.json()
  }
  if(record('submit',submit(200,`${path}/approval/submit`,'POST',command)).state!=='Pending')
    exec.test.abort('Submission did not produce Pending')
  if(record('approve',reviewer(200,`${path}/approval/approve`,'POST',command)).state!=='Approved')
    exec.test.abort('Approval did not produce Approved')
  const validated=record('validate-approved',submit(200,`${path}/validate`,'POST',
    {concurrencyVersion:command.concurrencyVersion},key('validate')))
  if(validated.status!=='Validated') exec.test.abort('Validation did not produce Validated')
  sleep(1)
}
export function handleSummary(data) {
  return {[`${output}/summary.json`]:JSON.stringify(data,null,2)}
}
