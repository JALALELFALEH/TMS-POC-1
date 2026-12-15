param(
    [Parameter(Mandatory)][string]$SeedFile,
    [Parameter(Mandatory)][string]$AssemblyDirectory,
    [Parameter(Mandatory)][string]$ResultsDirectory,
    [string]$ApiContainer = 'tms-pro-poc-01-p5a-engine-post'
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$docker = @('--context', 'desktop-linux')
$project = 'tms-pro-poc-01-p5a'
$pg = "$project-postgres-1"
$db = 'tmspro_poc01_p5a_test'
$base = 'http://127.0.0.1:5581'
$network = "${project}_database"
$seed = (Resolve-Path $SeedFile).Path
$app = (Resolve-Path $AssemblyDirectory).Path
$results = (New-Item -ItemType Directory $ResultsDirectory).FullName
if ($ApiContainer -notmatch '^tms-pro-poc-01-p5a-engine-[a-z0-9]+$' -or
    (docker @docker port $ApiContainer 8080/tcp) -ne '127.0.0.1:5581' -or
    (docker @docker inspect $pg --format '{{index .Config.Labels "com.docker.compose.project"}}') -ne $project) {
    throw 'Unexpected fixture. Stop before any outage.'
}
$env:PGPASSWORD = $env:POC_DB_MIGRATION_PASSWORD
function Observe($sql) {
    $sql | docker @docker exec -i $pg psql -XAt -v ON_ERROR_STOP=1 -U tmspro_poc_bootstrap -d $db
}
function Fixture($sql) {
    $sql | docker @docker exec -i -e PGPASSWORD $pg psql -XAt -v ON_ERROR_STOP=1 -h 127.0.0.1 -U tmspro_poc_migration -d $db
}
function Ready {
    foreach ($attempt in 1..30) {
        try {
            if ((Invoke-WebRequest "$base/health/ready" -NoProxy -TimeoutSec 5).StatusCode -eq 200) { return }
        } catch { Start-Sleep -Milliseconds 300 }
    }
    throw 'Payment fixture not ready.'
}
function Token($jar) {
    (Invoke-RestMethod "$base/api/v1/auth/csrf" -NoProxy -WebSession $jar).token
}
function WriteApi($jar, $path, $body, $key, $method='POST') {
    $headers = @{'X-CSRF-TOKEN'=(Token $jar)}
    if ($key) { $headers['Idempotency-Key'] = $key }
    Invoke-RestMethod "$base/api/v1/$path" -WebSession $jar -NoProxy -Method $method -Headers $headers `
        -ContentType application/json -Body ($body | ConvertTo-Json -Depth 5)
}
function Login($alias) {
    $name = 'POC_SEED_' + $alias.ToUpperInvariant().Replace('-','_') + '_PASSWORD='
    $password = (Get-Content $seed | Where-Object { $_.StartsWith($name) }).Split('=',2)[1]
    $jar = [Microsoft.PowerShell.Commands.WebRequestSession]::new()
    $null = WriteApi $jar 'auth/login' @{email="$alias@example.test";password=$password}
    $jar
}
function Key { [guid]::NewGuid().ToString('N') }
function NewInvoice {
    $draft = WriteApi $admin 'invoices' @{customerId=$customer.id;currency='MAD';invoiceDate='2026-04-15'
        lines=@(@{quantity='1';description='Service';unitPriceExcludingTax='10000';taxRate='0'})} (Key)
    (WriteApi $admin "invoices/$($draft.id)/validate" @{concurrencyVersion=1} (Key)).id
}
Ready
$platform = Login 'platform'
$path = 'admin/tenants/10000000-0000-4000-8000-000000000001/features'
foreach ($code in 'INVOICING','PAYMENTS','PARTIAL_PAYMENTS') {
    $rows = Invoke-RestMethod "$base/api/v1/$path" -NoProxy -WebSession $platform
    $row = $rows | Where-Object { $_.definition.code -eq $code }
    if (!$row.configured) {
        $null = WriteApi $platform "$path/$code" @{enabled=$true;version=[long]$row.version} $null 'PUT'
    }
}
$admin = Login 'admin-a'
$customer = WriteApi $admin 'clients' @{reference=(Key);companyName='Fictional payment recovery'}
$body = @{amount='10';currency='MAD';paymentDate='2026-04-15';paymentMethod='BankTransfer'}
$env:PY_RESTART_INVOICE = NewInvoice
$env:PY_RESTART_KEY = Key
$env:PY_RESTART_PAYMENT = (WriteApi $admin "invoices/$env:PY_RESTART_INVOICE/payments" $body $env:PY_RESTART_KEY).id
docker @docker restart $ApiContainer
Ready
$env:PY47_INVOICE = NewInvoice
$env:PY48_INVOICE = NewInvoice
$env:PY47_KEY = Key
$env:PY48_KEY = Key
$identity = Observe 'SELECT system_identifier FROM pg_control_system()'
$volume = docker @docker inspect $pg --format '{{range .Mounts}}{{.Name}}{{end}}'
$trigger = @'
CREATE FUNCTION tmspro.py_interrupt() RETURNS trigger LANGUAGE plpgsql SET search_path = pg_catalog AS $$
BEGIN
    IF NEW."InvoiceId" IN ('FIRST_ID','SECOND_ID') THEN PERFORM pg_sleep(60); END IF;
    RETURN NULL;
END $$;
CREATE TRIGGER py_interrupt AFTER INSERT ON tmspro.payments FOR EACH ROW EXECUTE FUNCTION tmspro.py_interrupt();
'@
Fixture $trigger.Replace('FIRST_ID',([guid]$env:PY47_INVOICE).ToString()).Replace('SECOND_ID',([guid]$env:PY48_INVOICE).ToString())
$client = [Net.Http.HttpClient]::new()
$pending = @{}
try {
    $token = Token $admin
    foreach ($number in 47,48) {
        $id = (Get-Item "Env:PY${number}_INVOICE").Value
        $key = (Get-Item "Env:PY${number}_KEY").Value
        $req = [Net.Http.HttpRequestMessage]::new('POST', "$base/api/v1/invoices/$id/payments")
        $req.Headers.Add('Cookie', $admin.Cookies.GetCookieHeader([uri]$base))
        $req.Headers.Add('X-CSRF-TOKEN', $token)
        $req.Headers.Add('Idempotency-Key', $key)
        $req.Content = [Net.Http.StringContent]::new(($body | ConvertTo-Json), [Text.Encoding]::UTF8, 'application/json')
        $pending[$number] = $client.SendAsync($req)
    }
    foreach ($attempt in 1..20) {
        $inside = Observe "SELECT count(*) FROM pg_stat_activity WHERE datname='$db' AND usename='tmspro_poc_runtime' AND wait_event='PgSleep' AND query LIKE '%post_payment%'"
        if ($inside -eq '2') { break }
        if ($pending[47].IsCompleted -or $pending[48].IsCompleted) { break }
        Start-Sleep -Milliseconds 100
    }
    if ($inside -ne '2') { throw 'Both postings must reach their post-insert trigger before the outage.' }
    'Observed both concurrent post-insert waits.'
    docker @docker stop $pg
    foreach ($number in 47,48) {
        $status = [int]$pending[$number].GetAwaiter().GetResult().StatusCode
        "PY$number interrupted HTTP $status"
        Set-Item "Env:PY${number}_STATUS" "$status"
    }
    foreach ($path in 'health/live','health/ready','api/v1/system/status') {
        $response = Invoke-WebRequest "$base/$path" -NoProxy -SkipHttpErrorCheck -TimeoutSec 8
        "Outage $path HTTP $($response.StatusCode)"
        if ($path -eq 'health/ready') {
            if ($response.StatusCode -ne 503 -or $response.Content -ne '{"status":"unhealthy"}') { throw 'Invalid readiness' }
        } elseif ($response.StatusCode -ne 200) { throw "Unexpected outage at $path" }
    }
} finally {
    $client.Dispose()
    if ((docker @docker inspect $pg --format '{{.State.Running}}') -ne 'true') { docker @docker start $pg }
    Ready
    Fixture 'DROP TRIGGER py_interrupt ON tmspro.payments; DROP FUNCTION tmspro.py_interrupt();'
}
if ($identity -ne (Observe 'SELECT system_identifier FROM pg_control_system()') -or
    $volume -ne (docker @docker inspect $pg --format '{{range .Mounts}}{{.Name}}{{end}}')) { throw 'Database replaced' }
foreach ($path in 'health/live','health/ready','api/v1/system/status','api/v1/payments?pageSize=1') {
    $response = Invoke-WebRequest "$base/$path" -NoProxy -WebSession $admin -SkipHttpErrorCheck -TimeoutSec 8
    "Recovery $path HTTP $($response.StatusCode)"
    if ($response.StatusCode -ne 200) {
        if ($path -notlike 'api/v1/payments*') { throw 'Failed P0 recovery' }
        'Restarting isolated API to retire stale pool.'
        docker @docker restart $ApiContainer
        Ready
        $null = Invoke-WebRequest "$base/$path" -NoProxy -WebSession $admin -TimeoutSec 8
    }
}
docker @docker run --rm --pull never --network $network --env-file $seed `
    --mount "type=bind,source=$app,target=/app,readonly" --mount "type=bind,source=$results,target=/results" `
    -e POC_DB_RUNTIME_PASSWORD -e POC_DB_MIGRATION_PASSWORD `
    -e PY_RESTART_INVOICE -e PY_RESTART_KEY -e PY_RESTART_PAYMENT `
    -e PY47_INVOICE -e PY47_KEY -e PY47_STATUS -e PY48_INVOICE -e PY48_KEY -e PY48_STATUS `
    mcr.microsoft.com/dotnet/sdk:10.0.405 dotnet vstest /app/TmsPro.Payments.IntegrationTests.dll `
    /TestAdapterPath:/app /ResultsDirectory:/results '/Logger:trx;LogFileName=py.trx'
