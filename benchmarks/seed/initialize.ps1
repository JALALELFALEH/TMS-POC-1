param(
    [Parameter(Mandatory)][string]$Project,
    [Parameter(Mandatory)][string]$Output,
    [ValidatePattern('^[A-Za-z0-9-]{1,32}$')][string]$Seed='p8-20261215',
    [ValidateRange(2,100)][int]$Tenants=2,
    [ValidateRange(10000,1000000)][int]$Invoices=10000
)
$ErrorActionPreference='Stop'
if ($Project -notmatch '^tms-pro-poc-01-p8-[a-z0-9-]+$') { throw 'Not a P8 project' }
$pg="$Project-postgres-1"
function D {
    & docker --context desktop-linux @args
    if ($LASTEXITCODE -ne 0) { throw "Docker failed: $($args[0])" }
}
if ((D context inspect desktop-linux --format '{{.Endpoints.docker.Host}}') -ne 'npipe:////./pipe/dockerDesktopLinuxEngine') {
    throw 'Unexpected Docker endpoint'
}
$facts=D inspect $pg --format '{{index .Config.Labels "com.docker.compose.project"}}|{{len .HostConfig.PortBindings}}|{{range $k,$v := .NetworkSettings.Networks}}{{$k}}{{end}}|{{range .Mounts}}{{if eq .Destination "/var/lib/postgresql"}}{{.Name}}{{end}}{{end}}'
if ($facts -ne "$Project|0|${Project}_database|${Project}_postgres-data") { throw 'Wrong PostgreSQL scope' }
if ((D network inspect "${Project}_database" --format '{{.Internal}}') -ne 'true') { throw 'Database network is not private' }
$root=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$Output=[IO.Path]::GetFullPath($Output)
if ($Output.StartsWith($root,[StringComparison]::OrdinalIgnoreCase) -or (Test-Path $Output)) { throw 'Use a new evidence directory outside Git' }
New-Item $Output -ItemType Directory | Out-Null
$db='tmspro_poc01'
$psql=@('psql','-XAtqw','-v','ON_ERROR_STOP=1','-U','tmspro_poc_bootstrap')
if ((D exec $pg @psql -d $db -c 'SELECT count(*) FROM tmspro.invoices') -ne '0') { throw 'Not an empty finance fixture' }
D exec $pg pg_dump -U tmspro_poc_bootstrap -Fc -f /tmp/p8-source.dump $db
D cp "${pg}:/tmp/p8-source.dump" (Join-Path $Output 'source.dump')
$restored='p8_restore_'+[Guid]::NewGuid().ToString('N').Substring(0,8)
D exec $pg createdb -U tmspro_poc_bootstrap $restored
D exec $pg pg_restore -U tmspro_poc_bootstrap --exit-on-error -d $restored /tmp/p8-source.dump
$shape='SELECT (SELECT count(*) FROM tmspro.users),(SELECT count(*) FROM tmspro.features),(SELECT count(*) FROM tmspro.invoices)'
if ((D exec $pg @psql -d $db -c $shape) -ne (D exec $pg @psql -d $restored -c $shape)) { throw 'Source restore verification failed' }
$before=D exec $pg @psql -d $db -c "SELECT pg_database_size('$db')"
$timer=[Diagnostics.Stopwatch]::StartNew()
Get-Content -Raw (Join-Path $PSScriptRoot 'fixture.sql') |
    & docker --context desktop-linux exec -i $pg @psql -d $db -v "seed=$Seed" -v "tenants=$Tenants" -v "invoices=$Invoices"
if ($LASTEXITCODE -ne 0 -or (D exec $pg @psql -d $db -c 'SELECT count(*) FROM tmspro.invoices') -ne "$Invoices") {
    throw 'Fixture insertion did not produce requested invoice count'
}
$timer.Stop()
[ordered]@{ seed=$Seed; tenants=$Tenants; invoices=$Invoices; seconds=$timer.Elapsed.TotalSeconds;
  databaseBytesBefore=[long]$before; databaseBytesAfter=[long](D exec $pg @psql -d $db -c "SELECT pg_database_size('$db')");
  sourceBackupSha256=(Get-FileHash (Join-Path $Output 'source.dump')).Hash; restored=$true } |
  ConvertTo-Json | Set-Content (Join-Path $Output 'seed-result.json')
