import exec from 'k6/execution'
import { sleep } from 'k6'
import workload, { options as baseOptions } from './workload.js'

const warm = Number(__ENV.WARM_SECONDS || 180)
const vus = Number(__ENV.VUS || 50)
const stages = (__ENV.P8_VU_STAGES || '10:60,20:60,50:60,10:60').split(',').map((x,i) => {
  const [active, seconds] = x.split(':').map(Number)
  if (!Number.isInteger(active) || active < 1 || active > vus || !Number.isInteger(seconds) || seconds < 30)
    throw new Error('Invalid active-VU stage')
  return { name:`s${i+1}-${active}vu`, active, seconds }
})
const seconds = stages.reduce((sum,s)=>sum+s.seconds,0)
if (warm < Math.ceil((vus - 1) * 3.35 + 5) || seconds !== Number(__ENV.DURATION_SECONDS) || Number(__ENV.ARRIVAL_RATE || 0))
  throw new Error('Stage durations must equal the measurement duration and warm-up must accommodate all isolated sessions')

const thresholds={...baseOptions.thresholds}
for(const stage of stages) {
  for(const m of ['requests','business_ok','unexpected_count','network','fin_ok'])
    thresholds[`${m}{stage:${stage.name},phase:measured}`]=['count>=0']
  thresholds[`endpoint_ms{stage:${stage.name},phase:measured}`]=['p(95)>=0']
  for(const op of ['customerList','invoiceList','invoiceDetail','paymentSummary','paymentHistory','customerCreate',
                   'invoiceCreate','invoiceValidate','paymentPost'])
    thresholds[`endpoint_ms{stage:${stage.name},phase:measured,op:${op}}`]=['p(95)>=0']
}
export const options={ ...baseOptions, thresholds, scenarios:{
  workload:{executor:'constant-vus',vus,duration:`${warm+seconds}s`,gracefulStop:'8s'},
} }
export { handleSummary } from './workload.js'
export default function () {
  let elapsed=Date.now()/1000-exec.scenario.startTime/1000-warm
  if(elapsed<0){exec.vu.metrics.tags.stage='warm';return workload()}
  for(const stage of stages) {
    if(elapsed<stage.seconds) {
      exec.vu.metrics.tags.stage=stage.name
      if(exec.vu.idInTest<=stage.active)return workload()
      return sleep(.25)
    }
    elapsed-=stage.seconds
  }
}
