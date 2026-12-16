param(
    [Parameter(Mandatory)][ValidatePattern('^tms-pro-poc-01-p8-[a-z0-9-]+$')][string]$Project,
    [Parameter(Mandatory)][string]$DbEnvironment,
    [Parameter(Mandatory)][string]$SeedEnvironment,
    [Parameter(Mandatory)][string]$MigratorDirectory
)
$ErrorActionPreference='Stop'
$repo=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '../..'))
$net="${Project}_database"
$pg="$Project-postgres-1"
$runtime='mcr.microsoft.com/dotnet/aspnet:10.0.16@sha256:e4f02c02f087efd118ac2d279306df7ef2c686945dd9e42e53a5666564830cd7'
function D {
    & docker --context desktop-linux @args
    if ($LASTEXITCODE -ne 0) { throw "P8 Docker command failed: $($args[0])" }
}
if ((D context inspect desktop-linux --format '{{.Endpoints.docker.Host}}') -ne 'npipe:////./pipe/dockerDesktopLinuxEngine') {
    throw 'Unexpected Docker endpoint'
}
foreach ($file in $DbEnvironment,$SeedEnvironment,$MigratorDirectory) {
    if (!(Test-Path -LiteralPath $file) -or [IO.Path]::GetFullPath($file).StartsWith($repo,[StringComparison]::OrdinalIgnoreCase)) {
        throw 'Supply external environment files and a locked migrator build outside the repository'
    }
}
if ((@(D ps -a --format '{{.Names}}')+@(D volume ls --format '{{.Name}}')+@(D network ls --format '{{.Name}}')) |
    Where-Object { $_ -like "$Project-*" -or $_ -like "$Project`_*" }) { throw 'P8 resources already exist' }
if (Get-NetTCPConnection -LocalPort 5980 -State Listen -ErrorAction SilentlyContinue) { throw 'P8 API port is occupied' }
if (Get-ChildItem Env: | Where-Object Name -Match '^(POC_DB_|COMPOSE_)') { throw 'Conflicting inherited settings' }
$env:P8_PROJECT=$Project
$compose=@('compose','-p',$Project,'--env-file',$DbEnvironment,'-f',(Join-Path $repo 'docker-compose.yml'),
    '-f',(Join-Path $repo 'benchmarks/compose.p8.yml'))
$config=(D @compose config --format json) -join "`n" | ConvertFrom-Json
if ($config.name -ne $Project -or $config.networks.database.name -ne $net -or !$config.networks.database.internal -or
    $config.services.postgres.ports -or $config.volumes.'postgres-data'.name -ne "${Project}_postgres-data" -or
    @($config.services.api.ports).Count -ne 1 -or $config.services.api.ports[0].host_ip -ne '127.0.0.1' -or
    $config.services.api.ports[0].published -ne '5980' -or
    ($config.services.api.environment.PSObject.Properties.Name -match 'migration|bootstrap')) { throw 'Unsafe P8 Compose model' }
$config=$null
D @compose up --build -d --wait --wait-timeout 120
if ((D inspect $pg --format '{{index .Config.Labels "com.docker.compose.project"}}|{{len .HostConfig.PortBindings}}') -ne "$Project|0") {
    throw 'Mismatch after starting P8 database'
}
$line=@(Get-Content -LiteralPath $DbEnvironment | Where-Object { $_ -match '^POC_DB_MIGRATION_PASSWORD=[A-F0-9]{64}$' })
if ($line.Count -ne 1) { throw 'Missing isolated migration credential' }
$env:POC_DB_MIGRATION_PASSWORD=$line[0].Split('=',2)[1]
try {
    D run --rm --pull never --network $net --mount "type=bind,source=$MigratorDirectory,target=/app,readonly" `
       -e POC_DB_MIGRATION_PASSWORD --env-file $SeedEnvironment $runtime dotnet /app/TmsPro.Migrator.dll tmspro_poc01 seed
} finally { Remove-Item Env:POC_DB_MIGRATION_PASSWORD }
