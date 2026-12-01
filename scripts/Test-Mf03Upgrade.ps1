param(
    [Parameter(Mandatory = $true)][string]$PostgresBin,
    [switch]$Rehearse,
    [string]$Database,
    [string]$Username,
    [string]$Server = '127.0.0.1',
    [ValidateRange(1,65535)][int]$Port = 5432
)
$ErrorActionPreference = 'Stop'
$backendRoot = Split-Path -Parent $PSScriptRoot
if ($Rehearse) {
    & (Join-Path $PSScriptRoot 'Test-Postgres.ps1') -PostgresBin $PostgresBin -Configuration Release `
        -Filter 'FullyQualifiedName~Mf03MigrationTests|FullyQualifiedName~ServiceJobMigrationTests' -LogName 'mf03-006-upgrade.log'
    return
}
if ([string]::IsNullOrWhiteSpace($Database) -or [string]::IsNullOrWhiteSpace($Username)) {
    throw 'Read-only preflight requires explicit Database and Username; use PGPASSFILE/PGPASSWORD for credentials.'
}
$psql = Join-Path $PostgresBin 'psql.exe'
$pgArgs = @('-X','-w','-q','-A','-t','-h',$Server,'-p',"$Port",'-U',$Username,'-d',$Database,'-v','ON_ERROR_STOP=1')
$schema = 'SELECT "MigrationId" FROM "__EFMigrationsHistory" ORDER BY "MigrationId" DESC LIMIT 1;' | & $psql @pgArgs
if ($LASTEXITCODE -ne 0) { throw 'Cannot inspect migration history. No schema changes were attempted.' }
if ([string]$schema -ne '20261115100000_SiteVisitOffices') {
    throw "Preflight expects the last pre-MF03 migration (SiteVisitOffices). Use a restored baseline copy for rehearsal. No changes were made."
}
# Use exactly the same blocker query as the migration, with no secret interpolation.
$source = Get-Content -Raw -LiteralPath (Join-Path $backendRoot 'src/FarmMonitoring.Infrastructure/Persistence/Migrations/Mf03UpgradeSql.cs')
$match = [regex]::Match($source, '(?s)public const string Blockers = """\s*(.*?)\s*""";')
if (-not $match.Success) { throw 'Cannot load the shared MF03 blocker query.' }
$query = 'BEGIN TRANSACTION READ ONLY; SELECT COALESCE(json_agg(blockers), ''[]''::json) FROM (' + $match.Groups[1].Value + ') blockers; ROLLBACK;'
$result = $query | & $psql @pgArgs
if ($LASTEXITCODE -ne 0) { throw 'Preflight failed; no schema changes were attempted.' }
$blockers = @((($result -join "`n") | ConvertFrom-Json))
if ($blockers.Count -gt 0) {
    $blockers | Format-Table code,resource,id
    throw 'MF03_UPGRADE_BLOCKED: finish/correct the listed legacy work, then repeat preflight.'
}
Write-Output 'MF03 preflight passed. Read-only check only; no migration was applied. Stop writers and back up before rollout.'
