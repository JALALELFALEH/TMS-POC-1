# Migrate and verify P1 locally

The P1 migration adds the tenancy schema and policies. It does not run during API startup. Use the existing local Compose project and keep PostgreSQL on its internal network. The P0 bootstrap scripts already provision the migration role and its `tmspro` schema. They do not rerun on an initialized volume.

## Back up the database

1. From the repository root, create a recoverable Git baseline. Confirm `.env` is ignored and absent from the index:

   ```powershell
   git.exe check-ignore -- .env
   git.exe ls-files -- .env
   ```

2. Use PowerShell 7.4 or later for binary-safe output redirection. Create a custom-format backup of the dedicated POC database:

   ```powershell
   $compose = @('--context','desktop-linux','compose','--env-file','.env')
   New-Item -ItemType Directory -Path .git/p1-backups -Force | Out-Null
   $backup = '.git/p1-backups/p0-tmspro_poc01.dump'
   if (Test-Path $backup) { throw 'Choose a new backup path; do not overwrite the existing backup.' }
   docker.exe @compose exec -T postgres pg_dump -Fc `
     -U tmspro_poc_bootstrap -d tmspro_poc01 > $backup
   if ($LASTEXITCODE -ne 0) { throw 'Backup failed.' }
   Get-FileHash $backup
   ```

3. Verify the archive by restoring it to a **new**, isolated test database, `tmspro_poc01_p1_test`, before applying the migration. Use the bootstrap role to create that database with `TEMPLATE template0`, revoke database privileges from `PUBLIC`, and grant `CONNECT` to the migration and runtime users. Copy the archive into the PostgreSQL container with `docker cp`, then run `pg_restore --exit-on-error --single-transaction` against the test database. Check the restored schema owner and grants. If the test database name already exists, stop rather than overwriting it.

## Apply the migration

Run this from the project root with the pinned .NET SDK and the existing local packages. `--source` points to the local NuGet cache, so this command does not acquire packages from a remote server:

```powershell
$cache = Join-Path $HOME '.nuget/packages'
$project = 'backend/tools/TmsPro.Migrator/TmsPro.Migrator.csproj'
$output = Join-Path $PWD.Path '.git/p1-backups/migrator'
dotnet.exe restore $project --locked-mode --source $cache -p:NuGetAudit=false
if ($LASTEXITCODE -ne 0) { throw 'Offline restore failed.' }
dotnet.exe publish $project --no-restore -c Release -o $output
if ($LASTEXITCODE -ne 0) { throw 'Migrator publish failed.' }

$key = 'POC_DB_MIGRATION_PASSWORD'
if (Test-Path "Env:$key") { throw "Unset the inherited $key first." }
$line = Get-Content .env | Where-Object { $_.StartsWith("$key=") }
if ($line -notmatch '^POC_DB_MIGRATION_PASSWORD=[A-Fa-f0-9]{64}$') {
    throw 'Use the generated local migration credential.'
}
Set-Item -LiteralPath "Env:$key" -Value $line.Split('=',2)[1]
try {
    docker.exe --context desktop-linux run --rm --pull never `
      --network tms-pro-poc-01_database `
      --mount "type=bind,source=$output,target=/app,readonly" -e $key `
      mcr.microsoft.com/dotnet/aspnet:10.0.16 `
      dotnet /app/TmsPro.Migrator.dll tmspro_poc01_p1_test
    if ($LASTEXITCODE -ne 0) { throw 'Migration failed.' }
} finally {
    Remove-Item -LiteralPath "Env:$key"
}
```

The test database must be migrated and verified first. The same command accepts `tmspro_poc01` for an explicit migration of the primary POC database. The process inherits the password by environment variable name, and the API receives no migration credential. Expect `Applied: 20261214132100_InitialTenancy`. Repeating the command reports the already-applied migration.

The migration has no destructive downgrade. To check recovery, restore the verified archive to a separate database rather than resetting the existing volume.

## Run the xUnit integration tests

Use the standalone `backend/tests/TmsPro.Tenancy.IntegrationTests` project. Its lock file pins xUnit `2.9.3`, the Visual Studio adapter `2.8.2`, Microsoft.NET.Test.Sdk `17.14.1`, and their transitive dependencies. The normal solution and Docker API build do not require these packages. Supply them through an approved local NuGet feed or cache, then restore and build the test project. For example, with the packages already in the local cache:

```powershell
$project = 'backend/tests/TmsPro.Tenancy.IntegrationTests/TmsPro.Tenancy.IntegrationTests.csproj'
$output = Join-Path $PWD.Path '.git/p1-backups/xunit'
dotnet.exe restore $project --locked-mode --source (Join-Path $HOME '.nuget/packages') -p:NuGetAudit=false
if ($LASTEXITCODE -ne 0) { throw 'Local xUnit packages are unavailable.' }
dotnet.exe build $project --no-restore -c Release -o $output
if ($LASTEXITCODE -ne 0) { throw 'Test build failed.' }

$key = 'POC_DB_RUNTIME_PASSWORD'
if (Test-Path "Env:$key") { throw "Unset the inherited $key first." }
$line = Get-Content .env | Where-Object { $_.StartsWith("$key=") }
if ($line -notmatch '^POC_DB_RUNTIME_PASSWORD=[A-Fa-f0-9]{64}$') {
    throw 'Use the generated local runtime credential.'
}
Set-Item -LiteralPath "Env:$key" -Value $line.Split('=',2)[1]
try {
    docker.exe --context desktop-linux run --rm --pull never `
      --network tms-pro-poc-01_database `
      --mount "type=bind,source=$output,target=/app,readonly" -e $key `
      mcr.microsoft.com/dotnet/sdk:10.0.405 dotnet vstest `
      /app/TmsPro.Tenancy.IntegrationTests.dll /TestAdapterPath:/app
    if ($LASTEXITCODE -ne 0) { throw 'xUnit tests failed.' }
} finally {
    Remove-Item -LiteralPath "Env:$key"
}
```

The test fixture targets only `tmspro_poc01_p1_test`. It uses unique fictional rows for each run and never resets either database. MT20 uses the existing API on the same private network; the frontend runs independently on port `5173`.
