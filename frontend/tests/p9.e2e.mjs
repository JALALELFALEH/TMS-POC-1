import assert from 'node:assert/strict'
import { execFileSync } from 'node:child_process'
import { randomUUID } from 'node:crypto'
import { mkdir, readFile, writeFile } from 'node:fs/promises'
import { resolve } from 'node:path'
import { chromium } from 'playwright'

const origin = 'http://127.0.0.1:6090'
const project = 'tms-pro-poc-01-p9-6540712'
const pg = `${project}-postgres-1`
const a = '10000000-0000-4000-8000-000000000001', b = '10000000-0000-4000-8000-000000000002'
const feature = 'INVOICE_APPROVAL'
const stamp = '2026-12-16'
const suffix = randomUUID().slice(0, 8)
const evidence = process.env.POC_P9_ARTIFACTS
assert.ok(evidence && process.env.POC_P9_MIGRATION_PROOF)
await mkdir(evidence)
const rows = []
const secrets = []
function docker(...args) {
  return execFileSync('docker', ['--context', 'desktop-linux', ...args], { encoding: 'utf8', stdio: ['ignore','pipe','pipe'] }).trim()
}
assert.equal(docker('context', 'inspect', 'desktop-linux', '--format', '{{.Endpoints.docker.Host}}'), 'npipe:////./pipe/dockerDesktopLinuxEngine')
assert.equal(docker('inspect', pg, '--format', '{{index .Config.Labels "com.docker.compose.project"}}|{{len .HostConfig.PortBindings}}'), `${project}|0`)
assert.equal(docker('network','inspect',`${project}_database`,'--format','{{.Internal}}'),'true')
assert.equal(docker('port',`${project}-api-1`,'8080/tcp'),'127.0.0.1:6080')
const sql = query => docker('exec', pg, 'psql', '-XAtqw', '-v', 'ON_ERROR_STOP=1', '-U', 'tmspro_poc_bootstrap', '-d', 'tmspro_poc01', '-c', query)
const uuid = id => { assert.match(id, /^[0-9a-f-]{36}$/); return id }
const pass = alias => {
  const password = process.env[`POC_SEED_${alias.replaceAll('-', '_').toUpperCase()}_PASSWORD`]
  assert.ok(password, `Missing fixture ${alias}`); secrets.push(password); return password
}
const key = () => randomUUID()
async function step(id, run) {
  try { await run(); rows.push({ id, result:'PASS' }); console.log(`${id} PASS`) }
  catch (error) {
    const detail = secrets.reduce((text, secret) => text.replaceAll(secret, '[redacted]'), String(error.message))
    rows.push({id,result:'FAIL',detail}); throw new Error(`${id}: ${detail}`)
  } finally { await writeFile(resolve(evidence,'results.json'), JSON.stringify(rows,null,2)) }
}
const browser = await chromium.launch({ executablePath:process.env.POC_CHROME_PATH })
async function person(alias, password = pass(alias), tenant = a) {
  const ctx = await browser.newContext()
  let token
  const refresh = async () => {
    const response = await ctx.request.get(`${origin}/api/v1/auth/csrf`)
    assert.equal(response.status(),200); token = (await response.json()).token
  }
  async function raw(path,method='GET',data,idempotency) {
    return ctx.request.fetch(`${origin}/api/v1${path}`,{ method, data,
      headers: { ...(method === 'GET' ? {} : {'X-CSRF-TOKEN':token}),
        ...(idempotency ? {'Idempotency-Key':idempotency} : {})} })
  }
  async function req(expected,...args) {
    const response = await raw(...args)
    assert.equal(response.status(),expected,`${args[1] ?? 'GET'} ${args[0]}: ${response.status()}${response.status() !== expected ? ` ${await response.text()}` : ''}`)
    return expected === 204 || expected >= 400 ? undefined : response.json()
  }
  await refresh()
  await req(204,'/auth/login','POST',{email:`${alias}@example.test`,password})
  await refresh()
  if (tenant) { await req(204,'/auth/select-tenant','POST',{tenantId:tenant}); await refresh() }
  return { req, raw }
}
const path = (tenant, code=feature) => `/admin/tenants/${tenant}/features/${code}`
const grant = async (platform,tenant,code=feature) =>
  (await platform.req(200,`/admin/tenants/${tenant}/features`)).find(row=>row.definition.code===code)
async function configure(platform,tenant,amount,expected=200) {
  const row=await grant(platform,tenant)
  return platform.req(expected,`${path(tenant)}/configuration`,'PUT',
    {schemaVersion:1,approvalThresholdMad:amount,version:row.version})
}
async function toggle(platform,tenant,code,enabled) {
  const row=await grant(platform,tenant,code)
  if(row.configured !== enabled) await platform.req(200,path(tenant,code),'PUT',{enabled,version:row.version})
}
const invoicePath = i => `/invoices/${i.id}`
const state = (who,i) => who.req(200,`${invoicePath(i)}/approval`)
const line = amount => ({description:'Fictional approval service',quantity:'1',unitPriceExcludingTax:amount,taxRate:'0'})
const draft = (who,customer,amount) => who.req(201,'/invoices','POST',
  {customerId:customer.id,invoiceDate:stamp,currency:'MAD',lines:[line(amount)]},key())
const validate = (who,i,status=200,k=key()) =>
  who.req(status,`${invoicePath(i)}/validate`,'POST',{concurrencyVersion:i.concurrencyVersion},k)
const act = (who,i,view,op,status=200) => who.req(status,`${invoicePath(i)}/approval/${op}`,'POST',
  {concurrencyVersion:i.concurrencyVersion,policyVersion:view.policyVersion})
const actRaw = (who,i,view,op) => who.raw(`${invoicePath(i)}/approval/${op}`,'POST',
  {concurrencyVersion:i.concurrencyVersion,policyVersion:view.policyVersion})
const pay = (who,i,amount,status=201) => who.req(status,`${invoicePath(i)}/payments`,'POST',
  {amount,currency:'MAD',paymentDate:stamp,paymentMethod:'BankTransfer'},key())
const audit = i => sql(`SELECT count(*) FILTER(WHERE NOT "IsApproval"), count(*) FILTER(WHERE "IsApproval"),
 (SELECT count(*) FROM tmspro.audit_log WHERE "TargetId"='${uuid(i.id)}' AND "Action"='invoice.approval.submit' AND "Outcome"='success'),
 (SELECT count(*) FROM tmspro.audit_log WHERE "TargetId"='${uuid(i.id)}' AND "Action"='invoice.approval.approve' AND "Outcome"='success')
 FROM tmspro.invoice_approval_events WHERE "InvoiceId"='${uuid(i.id)}'`)
const noNumber = i => assert.equal(sql(`SELECT "Status", "InvoiceNumber" IS NULL FROM tmspro.invoices WHERE "Id"='${uuid(i.id)}'`),'Draft|t')
const button = (pg, name) => pg.getByRole('button',{name,exact:true})
const heading = (pg, name) => pg.getByRole('heading',{name,exact:true})
async function signIn(page,alias,password) {
  await page.goto(`${origin}/#/login`)
  await page.getByLabel('Email',{exact:true}).fill(`${alias}@example.test`)
  await page.getByLabel('Mot de passe').fill(password)
  await button(page,'Se connecter').click()
  await heading(page,'Tableau de bord').waitFor()
}
async function select(page,tenant,name) {
  await page.getByLabel('Entreprise active').selectOption(tenant)
  await page.locator('.session-summary strong').filter({hasText:new RegExp(`^${name}$`)}).waitFor()
}
try {
  const platform = await person('platform',pass('platform'),null)
  const admin = await person('admin-a')
  const other = await person('admin-b',pass('admin-b'),b)
  await toggle(platform,a,feature,false)
  const operatorRole = await admin.req(201,'/roles','POST',{name:`P9 operator ${suffix}`})
  const approverRole = await admin.req(201,'/roles','POST',{name:`P9 approver ${suffix}`})
  const operatorPerms=['invoices.read','invoices.create','invoices.update','invoices.validate','clients.read','payments.read','payments.create']
  await step('EX01',async ()=>{
    const row=await grant(platform,a)
    assert.equal(row.definition.name,'Approbation des factures')
    assert.deepEqual(row.definition.dependencies,['INVOICING'])
    assert.deepEqual(row.definition.permissions,['invoices.approve'])
    await admin.req(403,`/roles/${approverRole.id}/permissions`,'PUT',{permissions:['invoices.read','invoices.approve']})
  })
  await step('EX02',async ()=>{
    for(const tenant of [a,b]) for(const code of ['INVOICING','PAYMENTS']) await toggle(platform,tenant,code,true)
    await configure(platform,a,'10000.00'); await configure(platform,b,'22222.22')
    await toggle(platform,a,feature,true)
    await toggle(platform,b,feature,false)
    assert.deepEqual(await Promise.all([a,b].map(async t=>{
      const x=await grant(platform,t); return [x.effective,x.configuration.approvalThresholdMad]
    })),[[true,'10000.00'],[false,'22222.22']])
  })
  await step('EX03',async ()=>{
    for(const value of ['0','-1','1.001','1e4','1,00',10000]) await configure(platform,a,value,400)
    assert.equal((await grant(platform,a)).configuration.approvalThresholdMad,'10000.00')
  })
  await admin.req(204,`/roles/${operatorRole.id}/permissions`,'PUT',{permissions:operatorPerms})
  await admin.req(204,`/roles/${approverRole.id}/permissions`,'PUT',{permissions:['invoices.read','invoices.approve']})
  async function newUser(name,role) {
    const alias=`p9-${name}-${suffix}`, password=`Fictional!1${key()}`
    secrets.push(password)
    const user=await admin.req(201,'/users','POST',{email:`${alias}@example.test`,displayName:alias,password})
    await admin.req(204,`/users/${user.id}/roles`,'PUT',{roleIds:[role.id]})
    return {alias,password,id:user.id,client:await person(alias,password)}
  }
  const user=await newUser('operator',operatorRole), signer=await newUser('signer',approverRole)
  const limitedRole=await admin.req(201,'/roles','POST',{name:`P9 revocable ${suffix}`})
  const signerPerms=['invoices.read','invoices.approve']
  await admin.req(204,`/roles/${limitedRole.id}/permissions`,'PUT',{permissions:signerPerms})
  const limited=await newUser('revocable',limitedRole)
  const op=user.client, approver=signer.client
  const customer=await admin.req(201,'/clients','POST',{reference:`P9-${suffix}`,companyName:'Fictional approval customer'})
  const customerB=await other.req(201,'/clients','POST',{reference:`P9-${suffix}`,companyName:'Fictional isolated customer'})
  const prepare = async (amount='10000') => {
    const i=await draft(op,customer,amount)
    const view=await state(op,i)
    if(view.canSubmit) await act(op,i,view,'submit')
    return [i,view]
  }
  let below, equal, above, pending, approved, originalPayment
  await step('EX04',async ()=>{
    below=await draft(op,customer,'9999.99')
    assert.equal((await state(op,below)).required,false)
    below=await validate(op,below)
    assert.equal(below.status,'Validated')
  })
  await step('EX05',async ()=>{ equal=await draft(op,customer,'10000.00'); assert.equal((await state(op,equal)).state,'Required') })
  await step('EX06',async ()=>{ above=await draft(op,customer,'10000.01'); assert.equal((await state(op,above)).required,true) })
  await step('EX07',async ()=>{
    await validate(op,equal,409); noNumber(equal)
    assert.equal(sql(`SELECT count(*) FROM tmspro.invoice_idempotency WHERE "InvoiceId"='${uuid(equal.id)}' AND "Operation"='invoices.validate'`),'0')
  })
  await step('EX08',async ()=>{
    const kv=await state(op,equal)
    assert.equal((await act(op,equal,kv,'submit')).state,'Pending')
    assert.equal((await act(approver,equal,kv,'approve')).state,'Approved')
    assert.equal(audit(equal),'1|1|1|1'); noNumber(equal)
    approved=equal
  })
  await step('EX09',async ()=>{
    const pv=await state(op,above); await act(op,above,pv,'submit')
    await act(op,above,pv,'approve',403); assert.equal(audit(above),'1|0|1|0'); pending=above
  })
  await step('EX10',async ()=>{
    const i=await draft(admin,customer,'10000'); const v=await state(admin,i)
    await act(admin,i,v,'submit'); await act(admin,i,v,'approve',403)
    assert.equal(audit(i),'1|0|1|0')
  })
  await step('EX11',async ()=>{
    await other.req(404,`${invoicePath(pending)}/approval`)
    await toggle(platform,b,feature,true)
    assert.equal((await grant(platform,b)).effective,true)
    await act(other,pending,await state(op,pending),'approve',404)
    await toggle(platform,b,feature,false)
    assert.equal(audit(pending),'1|0|1|0')
  })
  await step('EX12',async ()=>{
    await platform.req(403,`${invoicePath(pending)}/approval`)
    await act(platform,pending,await state(op,pending),'approve',403)
  })
  await step('EX13',async ()=>{
    const k=key(), invoice=await validate(op,approved,200,k)
    assert.equal(invoice.status,'Validated')
    assert.ok(invoice.invoiceNumber)
    assert.deepEqual(await validate(op,approved,200,k),invoice)
    assert.equal(audit(approved),'1|1|1|1')
  })
  await step('EX14',async ()=>{
    const [i,v]=await prepare(); await act(approver,i,v,'approve')
    const changed=(await op.req(200,invoicePath(i),'PATCH',{concurrencyVersion:i.concurrencyVersion,lines:[{...line('10000'),description:'Revised content with same TTC'}]})).invoice
    assert.equal((await state(op,changed)).state,'Required')
    await validate(op,changed,409); assert.equal(audit(i),'1|1|1|1')
  })
  await step('EX15',async ()=>{
    const [i,v]=await prepare()
    const [approval,edit]=await Promise.all([actRaw(approver,i,v,'approve'),op.req(200,invoicePath(i),'PATCH',
      {concurrencyVersion:i.concurrencyVersion,invoiceDate:'2026-12-17'})])
    assert.ok([200,409].includes(approval.status()))
    assert.equal(audit(i),approval.status()===200?'1|1|1|1':'1|0|1|0')
    await validate(op,edit.invoice,409); noNumber(i)
  })
  await step('EX16',async ()=>{
    const [i,v]=await prepare()
    const [x,y]=await Promise.all([act(approver,i,v,'approve'),act(approver,i,v,'approve')])
    assert.deepEqual(x,y); assert.equal(audit(i),'1|1|1|1')
  })
  await step('EX17',async ()=>{
    const [i,v]=await prepare()
    const [approval,validation]=await Promise.all([actRaw(approver,i,v,'approve'),op.raw(`${invoicePath(i)}/validate`,'POST',{concurrencyVersion:i.concurrencyVersion},key())])
    assert.equal(approval.status(),200)
    assert.ok([200,409].includes(validation.status()))
    if(validation.status()===409) await validate(op,i)
    assert.equal(sql(`SELECT (SELECT count(*) FROM tmspro.invoice_idempotency WHERE "InvoiceId"='${uuid(i.id)}' AND "Operation"='invoices.validate'),
      (SELECT count(*) FROM tmspro.audit_log WHERE "TargetId"='${uuid(i.id)}' AND "Action"='invoice.validate' AND "Outcome"='success')`),'1|1')
    assert.equal(audit(i),'1|1|1|1')
  })
  await step('EX18',async ()=>{
    const [i,v]=await prepare(); await act(approver,i,v,'approve')
    await configure(platform,a,'9000')
    await validate(op,i,409); await act(approver,i,v,'approve',409)
    await configure(platform,a,'10000.01')
    await validate(op,i)
    await configure(platform,a,'10000')
  })
  await step('EX19',async ()=>{
    const [i,v]=await prepare(); await toggle(platform,a,feature,false)
    const offline=await state(op,i)
    assert.equal(offline.required,false); assert.equal(offline.latest.revision,i.concurrencyVersion)
    await act(approver,i,v,'approve',403)
    await validate(op,i)
    assert.equal(audit(i),'1|0|1|0')
    await toggle(platform,a,feature,true)
  })
  await step('EX20',async ()=>{
    const [i,v]=await prepare(); await toggle(platform,a,'INVOICING',false)
    await act(approver,i,v,'approve',403); await validate(op,i,403)
    assert.equal((await grant(platform,a)).effective,false); noNumber(i)
    await toggle(platform,a,'INVOICING',true)
    await act(approver,i,v,'approve',409)
    assert.equal((await state(op,i)).state,'Required')
  })
  await step('EX21',async ()=>{
    const [i,v]=await prepare()
    assert.equal((await state(limited.client,i)).canApprove,true)
    await admin.req(204,`/roles/${limitedRole.id}/permissions`,'PUT',{permissions:['invoices.read']})
    await act(limited.client,i,v,'approve',403)
    await admin.req(204,`/roles/${limitedRole.id}/permissions`,'PUT',{permissions:signerPerms})
    await admin.req(204,`/users/${limited.id}/disable`,'POST')
    await act(limited.client,i,v,'approve',403)
    assert.equal(audit(i),'1|0|1|0')
  })
  await step('EX22',async ()=>{
    const [i,v]=await prepare()
    await pay(op,i,'10000',409); await act(approver,i,v,'approve'); await pay(op,i,'10000',409)
    assert.equal(sql(`SELECT count(*) FROM tmspro.payments WHERE "InvoiceId"='${uuid(i.id)}'`),'0')
    noNumber(i)
  })
  await step('EX23',async ()=>{
    originalPayment=await pay(op,below,'9999.99')
    await op.req(409,invoicePath(below),'PATCH',{concurrencyVersion:below.concurrencyVersion,lines:[line('1')]})
    for(const statement of [
      `UPDATE tmspro.invoices SET "TotalIncludingTax"=1 WHERE "Id"='${uuid(below.id)}'`,
      `UPDATE tmspro.payments SET "Amount"=1 WHERE "Id"='${uuid(originalPayment.id)}'`,
    ]) assert.throws(()=>sql(`BEGIN; ${statement}; ROLLBACK;`))
    assert.equal((await op.req(200,`/payments/${originalPayment.id}`)).amount,'9999.99')
  })
  await step('EX24',async ()=>{
    const i=await draft(other,customerB,'15000')
    assert.equal((await state(other,i)).required,false)
    await validate(other,i); assert.equal(audit(i),'0|0|0|0')
  })
  await step('EX25',async ()=>{
    const proof=JSON.parse(await readFile(process.env.POC_P9_MIGRATION_PROOF,'utf8'))
    assert.equal(proof.result,'PASS'); assert.equal(proof.comparisons.length,8)
    assert.equal(proof.configuredTenants,0); assert.equal(proof.forcedRls,true); assert.equal(proof.runtime,'INSERT,SELECT')
  })
  await step('EX26',async ()=>{
    assert.equal(sql(`SELECT count(*) FROM tmspro.invoice_approval_events e
      WHERE NOT EXISTS (SELECT FROM tmspro.audit_log a WHERE a."TenantId"=e."TenantId" AND a."TargetId"=e."InvoiceId"
       AND a."ActorId"=e."ActorId" AND a."Outcome"='success'
       AND a."Action"=CASE WHEN e."IsApproval" THEN 'invoice.approval.approve' ELSE 'invoice.approval.submit' END
       AND a."NewValue"->>'revision'=e."Revision"::text AND a."NewValue"->>'policyVersion'=e."PolicyVersion")`),'0')
    assert.equal(sql(`SELECT count(*) FROM (SELECT "TenantId","TargetId","ActorId","Action","NewValue" FROM tmspro.audit_log
      WHERE "Action" IN ('invoice.approval.approve','invoice.approval.submit') AND "Outcome"='success'
      GROUP BY 1,2,3,4,5 HAVING count(*)>1) d`),'0')
  })
  let ui
  await step('EX27',async ()=>{
    const i=await draft(op,customer,'10000')
    const operator=await browser.newPage(), reviewer=await browser.newPage()
    await signIn(operator,user.alias,user.password); await signIn(reviewer,signer.alias,signer.password)
    await operator.goto(`${origin}/#/invoices/${i.id}`)
    await operator.getByText('Approbation requise',{exact:true}).waitFor()
    assert.equal(await button(operator,'Valider la facture').count(),0)
    await button(operator,'Soumettre pour approbation').click()
    await operator.getByText('En attente d’approbation',{exact:true}).waitFor()
    await reviewer.goto(`${origin}/#/invoices/${i.id}`)
    await button(reviewer,'Approuver la facture').click()
    await reviewer.getByText('Approbation accordée',{exact:true}).waitFor()
    await reviewer.screenshot({path:resolve(evidence,'EX27-approved.png')})
    await operator.reload()
    await button(operator,'Valider la facture').click()
    await button(operator,'Confirmer la validation').click()
    const settle=operator.getByRole('link',{name:'Enregistrer un règlement',exact:true})
    await settle.click()
    await button(operator,'Régler le solde total').click()
    await button(operator,'Vérifier et confirmer').click()
    await button(operator,'Enregistrer définitivement').click()
    await operator.getByText('Règlement confirmé par le serveur :',{exact:false}).waitFor()
    assert.equal((await op.req(200,`${invoicePath(i)}/payment-summary`)).outstandingBalance,'0.00')
    assert.equal(audit(i),'1|1|1|1'); ui=i
  })
  await step('EX28',async ()=>{
    const page=await browser.newPage()
    await signIn(page,'admin-a',pass('admin-a')); await select(page,a,'Entreprise A')
    await page.goto(`${origin}/#/invoices/${ui.id}`)
    await page.getByRole('region',{name:'Approbation de la facture'}).waitFor()
    await select(page,b,'Entreprise B')
    await page.getByText('Enregistrement introuvable ou inaccessible.',{exact:true}).waitFor()
    assert.equal(await page.getByRole('region',{name:'Approbation de la facture'}).count(),0)
    assert.equal(await button(page,'Approuver la facture').count(),0)
    await select(page,a,'Entreprise A')
    await page.getByRole('region',{name:'Approbation de la facture'}).waitFor()
  })
} catch(error) {
  console.error(secrets.reduce((text,secret)=>text.replaceAll(secret,'[redacted]'),String(error.message)))
  process.exitCode=1
} finally { await browser.close() }
