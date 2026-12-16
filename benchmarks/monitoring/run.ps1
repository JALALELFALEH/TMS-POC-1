param(
    [Parameter(Mandatory)][string]$Project,
    [Parameter(Mandatory)][string]$K6,
    [string]$SeedEnvironment,
    [Parameter(Mandatory)][string]$Output,
    [ValidateSet('L1','L2')][string]$Level='L1',
    [ValidatePattern('^[a-zA-Z0-9-]{1,18}$')][string]$RunId='r1',
    [ValidateRange(1,100)][int]$VUs=20,
    [ValidateRange(0,300)][int]$Warm=120,
    [ValidateRange(1,3600)][int]$Seconds=600,
    [ValidateRange(0,100)][int]$ArrivalRate=0,
    [string]$TenantPool,
    [string]$Mode='mixed',
    [string]$Stages
)
$ErrorActionPreference='Stop'
$dockerK6=$K6 -match '^grafana/k6@sha256:[a-f0-9]{64}$'
if ($Project -notmatch '^tms-pro-poc-01-p8-[a-z0-9-]+$' -or (!$dockerK6 -and !$env:P8_OPERATOR_PASSWORD) -or
    ($dockerK6 -and (!(Test-Path -LiteralPath $SeedEnvironment -PathType Leaf)))) {
    throw 'Expected a P8 project, pinned generator and local fixture credential source'
}
$root=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$Output=[IO.Path]::GetFullPath($Output)
if ($Output.StartsWith($root,[StringComparison]::OrdinalIgnoreCase) -or (Test-Path $Output)) { throw 'Use a new evidence directory outside Git' }
$api="$Project-api-1"; $pg="$Project-postgres-1"
function D {
    & docker --context desktop-linux @args
    if ($LASTEXITCODE -ne 0) { throw "Docker failed: $($args[0])" }
}
if ((D context inspect desktop-linux --format '{{.Endpoints.docker.Host}}') -ne 'npipe:////./pipe/dockerDesktopLinuxEngine') {
    throw 'Unexpected Docker endpoint'
}
if ((D inspect $api --format '{{index .Config.Labels "com.docker.compose.project"}}') -ne $Project -or
    (D port $api '8080/tcp') -ne '127.0.0.1:5980' -or
    (D inspect $pg --format '{{index .Config.Labels "com.docker.compose.project"}}|{{len .HostConfig.PortBindings}}') -ne "$Project|0" -or
    (D network inspect "${Project}_database" --format '{{.Internal}}') -ne 'true') { throw 'Unexpected fixture scope' }
New-Item $Output -ItemType Directory | Out-Null
function Read-Sql([string]$Script) {
    $json = Get-Content -Raw (Join-Path $PSScriptRoot $Script) |
      & docker --context desktop-linux exec -i $pg psql -XAtqw -v ON_ERROR_STOP=1 -U tmspro_poc_bootstrap -d tmspro_poc01
    if ($LASTEXITCODE -ne 0 -or !$json) { throw "Monitoring query failed: $Script" }
    $json
}
function Integrity([string]$Stage) {
    $raw=Read-Sql 'integrity.sql'
    $raw | Set-Content (Join-Path $Output "integrity-$Stage.json")
    $c=$raw | ConvertFrom-Json -AsHashtable
    if ($c.violations.Values | Where-Object {$_ -ne 0}) { throw 'Financial or security invariant failed' }
    $c.counts
}
function HostSample {
    $os=Get-CimInstance Win32_OperatingSystem
    $cpu=Get-CimInstance Win32_PerfFormattedData_PerfOS_Processor -Filter "Name='_Total'"
    $drive=Get-PSDrive -Name ([IO.Path]::GetPathRoot($Output).Substring(0,1))
    @{freeMiB=[math]::Round($os.FreePhysicalMemory/1024); cpu=[int]$cpu.PercentProcessorTime; diskFreeGiB=[math]::Round($drive.Free/1GB,2)}
}
$before=Integrity 'before'
$expected=if ($Level -eq 'L1') {10000} else {100000}
$expectedTenants=if ($Level -eq 'L1') {2} else {10}
if ($before.seedInvoices -ne $expected -or $before.benchmarkTenants -ne $expectedTenants) { throw 'Fixture does not match level' }
$hostBefore=HostSample
if ($hostBefore.freeMiB -lt 1536 -or $hostBefore.diskFreeGiB -lt 20) { throw 'Hardware safety gate before starting' }
$env:API_BASE_URL='http://127.0.0.1:5980'
$env:LEVEL=$Level
$env:RUN_ID=$RunId
$env:TENANTS="$expectedTenants"
$env:INVOICES="$expected"
$env:VUS="$VUs"
$env:WARM_SECONDS="$Warm"
$env:DURATION_SECONDS="$Seconds"
$env:ARRIVAL_RATE="$ArrivalRate"
$env:TENANT_POOL=$TenantPool
$env:MODE=$Mode
$env:OUTPUT_DIR=$Output
if(!$env:DATASET_SEED){$env:DATASET_SEED='p8-20261215'}
$scriptPath=Join-Path $root 'benchmarks/k6/workload.js'
if ($Stages) {
    if ($Mode -ne 'mixed' -or $ArrivalRate) { throw 'Stages require the interactive mixed workload' }
    $scriptPath=Join-Path $root 'benchmarks/k6/stages.js'
    $env:P8_VU_STAGES=$Stages
}
$start=[DateTimeOffset]::UtcNow
$version=if($dockerK6){$K6}else{& $K6 version}
$meta=[ordered]@{project=$Project; level=$Level; mode=$Mode; vus=$VUs; stages=$Stages; warmSeconds=$Warm; seconds=$Seconds; arrivalRate=$ArrivalRate;
    startedAt=$start; checkpoint=(git -C $root rev-parse HEAD); workloadHash=(Get-FileHash (Join-Path $root 'benchmarks/k6/workload.js')).Hash;
    scenarioScriptHash=(Get-FileHash $scriptPath).Hash;
    image=(D inspect $api --format '{{.Image}}'); databaseImage=(D inspect $pg --format '{{.Image}}');
    limits=(D inspect $api $pg --format '{{.Name}} {{.HostConfig.NanoCpus}} {{.HostConfig.Memory}}'); k6=$version}
$meta | ConvertTo-Json | Set-Content (Join-Path $Output 'config.json')
$p=$null; $gen=$null; $exitCode=$null
if ($dockerK6) {
    $seedPath=[IO.Path]::GetFullPath($SeedEnvironment)
    if ($seedPath.StartsWith($root,[StringComparison]::OrdinalIgnoreCase)) { throw 'Seed file must be outside Git' }
    $envArgs=foreach($v in 'LEVEL','RUN_ID','TENANTS','INVOICES','VUS','WARM_SECONDS','DURATION_SECONDS',
      'ARRIVAL_RATE','TENANT_POOL','MODE','DATASET_SEED','P8_VU_STAGES'){ '--env'; "$v=$([Environment]::GetEnvironmentVariable($v))" }
    $dockerScript='/work/'+[IO.Path]::GetFileName($scriptPath)
    $gen=D run -d --pull never --name "$Project-k6-$RunId" --label "p8.benchmark=$Project" --network "container:$api" `
      --cap-drop ALL --security-opt no-new-privileges --user 0:0 `
      --mount "type=bind,source=$root/benchmarks/k6,target=/work,readonly" `
      --mount "type=bind,source=$Output,target=/results" --mount "type=bind,source=$seedPath,target=/seed.env,readonly" `
      --env API_BASE_URL=http://127.0.0.1:8080 --env OUTPUT_DIR=/results --env P8_SEED_FILE=/seed.env `
      @envArgs $K6 run --quiet $dockerScript
} else {
    $psi=@{ FilePath=$K6; ArgumentList=@('run','--quiet',"`"$scriptPath`"");
      RedirectStandardOutput=(Join-Path $Output 'k6.stdout'); RedirectStandardError=(Join-Path $Output 'k6.stderr'); PassThru=$true }
    $p=Start-Process @psi
}
$high=0
try {
    do {
        $h=HostSample
        $high=if ($h.cpu -ge 90) {$high+1} else {0}
        if ($h.freeMiB -lt 1536 -or $h.diskFreeGiB -lt 20 -or $high -ge 3) { throw 'Host safety limit reached' }
        $targets=@($api,$pg)
        if($gen){$targets+=$gen}
        $container=@(D stats --no-stream --format '{{json .}}' @targets | ForEach-Object {$_ | ConvertFrom-Json -AsHashtable})
        $db=Read-Sql 'sample.sql' | ConvertFrom-Json -AsHashtable
        $load=@{}
        if($p){$p.Refresh();$load=@{cpuSeconds=$p.TotalProcessorTime.TotalSeconds; workingSetBytes=$p.WorkingSet64}}
        $sample=@{at=[DateTimeOffset]::UtcNow; host=$h; docker=$container; pg=$db;
          loadGenerator=$load}
        $sample | ConvertTo-Json -Depth 10 -Compress | Add-Content (Join-Path $Output 'samples.jsonl')
        if($p){$null=$p.WaitForExit(15000);$finished=$p.HasExited}
        else {
            Start-Sleep -Seconds 15
            $finished=(D inspect $gen --format '{{.State.Running}}') -ne 'true'
        }
    } until ($finished)
} finally {
    if ($p) {
        if (!$p.HasExited) { $p.Kill(); $p.WaitForExit() }
        $exitCode=$p.ExitCode
    } elseif($gen) {
        if ((D inspect $gen --format '{{index .Config.Labels "p8.benchmark"}}') -ne $Project) { throw 'Wrong k6 fixture' }
        if ((D inspect $gen --format '{{.State.Running}}') -eq 'true') { D stop --time 3 $gen | Out-Null }
        $exitCode=[int](D inspect $gen --format '{{.State.ExitCode}}')
        & docker --context desktop-linux logs $gen > (Join-Path $Output 'k6.stdout') 2> (Join-Path $Output 'k6.stderr')
        if($LASTEXITCODE){throw 'Unable to capture k6 fixture logs'}
    }
    D inspect $api $pg --format '{{.Name}} restart={{.RestartCount}} oom={{.State.OOMKilled}} state={{.State.Status}}' |
      Set-Content (Join-Path $Output 'container-final.txt')
    $after=Integrity 'after'
    @{exitCode=$exitCode; invoiceDelta=$after.invoices-$before.invoices; paymentDelta=$after.payments-$before.payments;
      validatedDelta=$after.validated-$before.validated; startedAt=$start; endedAt=[DateTimeOffset]::UtcNow} |
      ConvertTo-Json | Set-Content (Join-Path $Output 'run-result.json')
}
Write-Output "$Level/$RunId exit=$exitCode evidence=$Output"
exit $exitCode
