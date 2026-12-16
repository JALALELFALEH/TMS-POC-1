import assert from 'node:assert/strict'
import { execFileSync } from 'node:child_process'
import { createHash, randomUUID } from 'node:crypto'

const base='http://127.0.0.1:5980'
const project=process.env.P8_PROJECT
const secret=process.env.P8_OPERATOR_PASSWORD
const seed=process.env.DATASET_SEED || 'p8-20261215'
assert.match(project ?? '',/^tms-pro-poc-01-p8-[a-z0-9-]+$/)
assert.ok(secret)
const api=`${project}-api-1`
const pg=`${project}-postgres-1`
const d=(...args)=>execFileSync('docker',['--context','desktop-linux',...args],{encoding:'utf8'}).trim()
assert.equal(d('context','inspect','desktop-linux','--format','{{.Endpoints.docker.Host}}'),'npipe:////./pipe/dockerDesktopLinuxEngine')
for(const container of [api,pg])
  assert.equal(d('inspect',container,'--format','{{index .Config.Labels "com.docker.compose.project"}}'),project)
assert.equal(d('port',api,'8080/tcp'),'127.0.0.1:5980')
const dbIdentity=()=>d('exec',pg,'psql','-XAtqw','-U','tmspro_poc_bootstrap','-d','tmspro_poc01',
  '-c','SELECT system_identifier FROM pg_control_system()')
const dbVolume=()=>d('inspect',pg,'--format','{{range .Mounts}}{{if eq .Destination "/var/lib/postgresql"}}{{.Name}}{{end}}{{end}}')
const initialId=dbIdentity()
const initialVolume=dbVolume()
assert.equal(initialVolume,`${project}_postgres-data`)
const id=(kind,t,i)=>createHash('md5').update(`${seed}:${kind}:${t}:${i}`).digest('hex')
  .replace(/^(.{8})(.{4})(.{4})(.{4})(.{12})$/, '$1-$2-$3-$4-$5')
const sleep=ms=>new Promise(resolve=>setTimeout(resolve,ms))

async function session(index, tenant=1) {
  const jar=new Map()
  let csrf
  async function raw(path,method='GET',value,key) {
    const headers={Cookie:[...jar].map(([k,v])=>`${k}=${v}`).join('; ')}
    if(method!=='GET')Object.assign(headers,{'Content-Type':'application/json','X-CSRF-TOKEN':csrf})
    if(key)headers['Idempotency-Key']=key
    const r=await fetch(`${base}/api/v1${path}`,{method,headers,body:JSON.stringify(value),signal:AbortSignal.timeout(3500)})
    for(const cookie of r.headers.getSetCookie()){
      const field=cookie.split(';')[0], equal=field.indexOf('=')
      jar.set(field.slice(0,equal),field.slice(equal+1))
    }
    return r
  }
  async function result(status,...args) {
    const r=await raw(...args)
    assert.equal(r.status,status,args[0])
    return status===204 ? undefined : r.json()
  }
  csrf=(await result(200,'/auth/csrf')).token
  await result(204,'/auth/login','POST',{email:`p8-${index}@example.test`,password:secret})
  csrf=(await result(200,'/auth/csrf')).token
  await result(204,'/auth/select-tenant','POST',{tenantId:id('tenant',tenant,0)})
  csrf=(await result(200,'/auth/csrf')).token
  assert.equal((await result(200,'/auth/me')).tenant.id,id('tenant',tenant,0))
  return {raw,result}
}
const workers=await Promise.all(Array.from({length:5},(_,i)=>session(110+i)))
const otherTenant=await session(115,2)
const op=workers[0]
const date='2026-12-15'
const draft=await op.result(201,'/invoices','POST',{
  customerId:id('customer',1,1),currency:'MAD',invoiceDate:date,
  lines:[{description:'Fictional P8 recovery',quantity:'1',unitPriceExcludingTax:'100',taxRate:'0'}],
},randomUUID())
await op.result(200,`/invoices/${draft.id}/validate`,'POST',{concurrencyVersion:draft.concurrencyVersion},randomUUID())
const path=`/invoices/${draft.id}/payments`
const key=randomUUID()
const payload={currency:'MAD',amount:'100.00',paymentMethod:'BankTransfer',paymentDate:date}
// Deliberately discard the response body after the commit response; the operator retains only the original key.
const lost=await op.raw(path,'POST',payload,key)
assert.equal(lost.status,201)
await lost.body.cancel()
let running=true
const samples={before:{ok:0,fail:0},outage:{ok:0,fail:0},recovery:{ok:0,fail:0}}
let phase='before'
const readers=workers.map(async w=>{
  const end=Date.now()+45_000
  while(running && Date.now()<end){
    const current=phase
    try {
      const r=await w.raw('/invoices?pageSize=25')
      if(r.status===200){await r.json();samples[current].ok++}
      else {await r.body?.cancel();samples[current].fail++}
    } catch {samples[current].fail++}
    await sleep(450)
  }
})
let stopped=false
try {
  await otherTenant.result(404,`/invoices/${draft.id}`)
  await otherTenant.result(404,`/invoices/${draft.id}/payment-summary`)
  await sleep(2500)
  phase='outage'
  execFileSync('docker',['--context','desktop-linux','stop','--time','5',api],{stdio:'ignore'})
  stopped=true
  await assert.rejects(fetch(`${base}/health/ready`,{signal:AbortSignal.timeout(1500)}))
  await sleep(2500)
  phase='recovery'
  const begin=performance.now()
  d('start',api)
  stopped=false
  let ready=false
  for(let i=0;i<35;i++){
    try {
      ready=(await fetch(`${base}/health/ready`,{signal:AbortSignal.timeout(1200)})).status===200
    } catch { /* Expected until the same P8 API has started. */ }
    if(ready)break
    await sleep(300)
  }
  assert.ok(ready)
  const recoveryMs=performance.now()-begin
  const committed=await op.result(201,path,'POST',payload,key)
  const history=await op.result(200,path)
  assert.deepEqual(history.items.map(p=>p.id),[committed.id])
  assert.equal((await op.result(200,`/invoices/${draft.id}/payment-summary`)).outstandingBalance,'0.00')
  await sleep(1000)
  assert.ok(samples.before.ok>0 && samples.outage.fail>0 && samples.recovery.ok>0)
  assert.equal(dbIdentity(),initialId)
  assert.equal(dbVolume(),initialVolume)
  console.log(JSON.stringify({recoveryMs,reads:samples,otherTenantReads:'denied while P8 readers were active',
     replay:'one committed posting after explicit same-key recovery',
     postgresRestarted:false,apiRestart:'intentional API interruption; database-outage recovery not measured'}))
} finally {
  if(stopped)d('start',api)
  running=false
  await Promise.all(readers)
}
