import { readFile, readdir } from 'node:fs/promises'
import { join } from 'node:path'

const read = async file => JSON.parse(await readFile(file, 'utf8').then(x => x.replace(/^\uFEFF/, '')))
const rows = async file => (await readFile(file, 'utf8')).trim().split(/\r?\n/).filter(Boolean).map(x => JSON.parse(x))
const round = x => Number.isFinite(x) ? Number(x.toFixed(3)) : null
const quantile = (numbers, p) => {
  const vals = numbers.filter(Number.isFinite).sort((a,b) => a-b)
  return vals[Math.ceil(p * vals.length)-1] ?? null
}
function quantity(text) {
  const [,n,u] = text?.match(/^([\d.]+)\s*([a-zA-Z]+)/) ?? []
  return Number(n) * ({ B:1,kB:1e3,KB:1e3,MB:1e6,GB:1e9,KiB:1024,MiB:2**20,GiB:2**30 }[u] ?? NaN)
}
function cpuAndMem(xs, cpu, mem) {
  return { cpuMedian:round(quantile(xs.map(cpu),.5)), cpuPeak:round(quantile(xs.map(cpu),1)),
    memoryMiBMedian:round(quantile(xs.map(x=>mem(x)/2**20),.5)),
    memoryMiBPeak:round(quantile(xs.map(x=>mem(x)/2**20),1)) }
}
for (const root of process.argv.slice(2)) {
  for (const folder of (await readdir(root,{ withFileTypes:true })).filter(d => d.isDirectory())) {
    const dir=join(root,folder.name)
    const meta=await read(join(dir,'config.json')).catch(e=>e.code==='ENOENT' ? null : Promise.reject(e))
    if (!meta) continue
    const result=await read(join(dir,'run-result.json')).catch(e=>e.code==='ENOENT' ? null : Promise.reject(e))
    if (!result) continue
    const summary=await read(join(dir,'summary.json')).catch(e=>e.code==='ENOENT' ? null : Promise.reject(e))
    if (!summary) { console.log(JSON.stringify({folder:folder.name,result,invalid:'No k6 summary'})); continue }
    const samples=await rows(join(dir,'samples.jsonl'))
    const before=await read(join(dir,'integrity-before.json'))
    const after=await read(join(dir,'integrity-after.json'))
    const statements=await rows(join(dir,'statements.jsonl')).catch(e=>e.code==='ENOENT' ? [] : Promise.reject(e))
    const get=(metric,field,op,phase='measured')=>summary.metrics[`${metric}{phase:${phase}${op ? `,op:${op}` : ''}}`]?.values[field] ?? null
    const ops=Object.keys(summary.metrics).map(k=>k.match(/^endpoint_ms\{phase:measured,op:(.+)\}$/)?.[1]).filter(Boolean)
      .map(op=>({op,n:get('requests','count',op),p50:round(get('endpoint_ms','med',op)),
        p95:round(get('endpoint_ms','p(95)',op)),p99:round(get('endpoint_ms','p(99)',op)),
        conflicts:get('conflicts','count',op),unexpected:get('unexpected_count','count',op),
        meanBodyChars:round(get('bytes','count',op)/get('requests','count',op))})).filter(x=>x.n>0)
    const start=new Date(meta.startedAt).valueOf()
    const ms=samples.filter(x=>new Date(x.at).valueOf()-start >= meta.warmSeconds*1000)
    const sample=ms.length ? ms : samples
    const resource=(suffix)=>{
      const xs=sample.flatMap(x=>x.docker.filter(d=>d.Name.endsWith(suffix)))
      const block=sample.length ? [xs[0],xs.at(-1)].map(x=>x?.BlockIO?.split('/').map(y=>quantity(y.trim()))) : []
      return {...cpuAndMem(xs,x=>parseFloat(x.CPUPerc),x=>quantity(x.MemUsage)),
        diskReadDeltaBytes:block.length ? block[1]?.[0]-block[0]?.[0] : null,
        diskWriteDeltaBytes:block.length ? block[1]?.[1]-block[0]?.[1] : null }
    }
    const k6cpu=sample.map((x,i)=>(x.loadGenerator.cpuSeconds-sample[i-1]?.loadGenerator.cpuSeconds)/
      ((new Date(x.at)-new Date(sample[i-1]?.at))/1000)*100)
    const generatorRows=sample.flatMap(x=>x.docker.filter(d=>d.Name.includes('-k6-')))
    const generator=generatorRows.length ? cpuAndMem(generatorRows,x=>parseFloat(x.CPUPerc),x=>quantity(x.MemUsage)) :
      {cpuMedian:round(quantile(k6cpu,.5)),cpuPeak:round(quantile(k6cpu,1)),
        memoryMiBPeak:round(quantile(sample.map(x=>x.loadGenerator.workingSetBytes/2**20),1))}
    const delta=(s,key)=>sample.at(-1)?.pg[s][key]-sample[0]?.pg[s][key]
    const stageResults=meta.stages ? meta.stages.split(',').map((stage,i)=>{
      const [vus,duration]=stage.split(':').map(Number)
      const tag=`s${i+1}-${vus}vu`
      const m=(name,f)=>Object.entries(summary.metrics)
        .find(([k])=>k.startsWith(`${name}{`) && k.includes(`stage:${tag}`) && k.includes('phase:measured') && !k.includes('op:'))?.[1].values[f]
      return {vus,duration,rps:round(m('requests','count')/duration),p95:round(m('endpoint_ms','p(95)')),
        p99:round(m('endpoint_ms','p(99)')),unexpected:m('unexpected_count','count')}
    }) : undefined
    const validWindow=[0,99].includes(result.exitCode) && get('requests','count')>0
    console.log(JSON.stringify({
      run:folder.name,level:meta.level,mode:meta.mode,exitCode:result.exitCode,vus:meta.vus,seconds:meta.seconds,
      before:before.counts,after:after.counts,violations:after.violations,
      traffic:validWindow ? {rps:round(get('requests','count')/meta.seconds),ops:round(get('business_ok','count')/meta.seconds),
        financial:round(get('fin_ok','count')/meta.seconds),unexpectedRate:get('unexpected','rate'),
        p50:round(get('endpoint_ms','med')),p95:round(get('endpoint_ms','p(95)')),p99:round(get('endpoint_ms','p(99)')),
        dropped:summary.metrics.dropped_iterations?.values.count ?? null,
        loginP95:round(get('endpoint_ms','p(95)','login','setup')) } : null,
      ops,stageResults,
      runtime:{api:resource('-api-1'), postgres:resource('-postgres-1'),
        hostCpuPeak:quantile(sample.map(x=>x.host.cpu),1), hostFreeMiBMin:Math.min(...sample.map(x=>x.host.freeMiB)),
        generator},
      postgres:{maxConfigured:sample[0]?.pg.maxConnections,
        peakConnections:quantile(sample.map(x=>x.pg.runtime.total),1),peakActive:quantile(sample.map(x=>x.pg.runtime.active),1),
        idleTxnPeak:quantile(sample.map(x=>x.pg.runtime.idleInTransaction),1), lockWaitSamples:sample.filter(x=>x.pg.runtime.lockWait).length,
        longestTxnSampleMs:round(quantile(sample.map(x=>x.pg.runtime.longestTransactionMs),1)),
        deadlocks:delta('db','deadlocks'), committed:delta('db','xact_commit'), rolledBack:delta('db','xact_rollback'),
        tempBytes:delta('db','temp_bytes'), walBytes:delta('wal','wal_bytes'),
        hitRatio:round(delta('db','blks_hit')/(delta('db','blks_hit')+delta('db','blks_read'))),
        statements:statements.filter(x=>!x.query.includes('jsonb_build_object')&&!x.query.includes('pg_stat_')).slice(0,8)
          .map(x=>({calls:x.calls,totalMs:round(x.total_exec_time),meanMs:round(x.mean_exec_time),
            sql:x.query.replace(/\s+/g,' ').slice(0,145)})) }
    }))
  }
}
