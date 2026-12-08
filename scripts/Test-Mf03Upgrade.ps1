param([Parameter(Mandatory)][string]$BackendPath)
$ErrorActionPreference = 'Stop'
$frontend = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$backend = (Resolve-Path -LiteralPath $BackendPath).Path
$work = Join-Path $frontend ('.local/mf03-upgrade-' + [guid]::NewGuid().ToString('N'))

function Export-Baseline($repository, $revision, $destination, $paths) {
    New-Item -ItemType Directory -Path $destination | Out-Null
    $archive = Join-Path $destination 'source.tar'
    & git -c "safe.directory=$($repository.Replace('\', '/'))" -C $repository archive --format=tar "--output=$archive" $revision -- @paths
    if ($LASTEXITCODE) { throw "Unable to export $revision." }
    & tar -xf $archive -C $destination
    if ($LASTEXITCODE) { throw "Unable to extract $revision." }
}

$legacyWeb = Join-Path $work 'frontend'
$legacyApi = Join-Path $work 'backend'
Export-Baseline $frontend '3f29b01b' $legacyWeb @('package.json','index.html','vite.config.js','public','src')
Export-Baseline $backend '5473f66d' $legacyApi @('Directory.Build.props','global.json','src')
Push-Location $legacyApi
try {
    & dotnet build src/FarmMonitoring.Api -c Release -p:NuGetAudit=false
    if ($LASTEXITCODE) { throw 'The baseline API build failed.' }
} finally { Pop-Location }

$settings = @{ E2E_UPGRADE_BASELINE = $work; E2E_BROWSER = 'msedge' }
$previous = @{}
foreach ($key in $settings.Keys) {
    $previous[$key] = [Environment]::GetEnvironmentVariable($key)
    [Environment]::SetEnvironmentVariable($key, $settings[$key])
}
Push-Location $backend
try {
    & ./scripts/Test-Postgres.ps1 -PaidBrowserTests -Configuration Release -NoRestore -FrontendPath $frontend
} finally {
    Pop-Location
    foreach ($key in $settings.Keys) { [Environment]::SetEnvironmentVariable($key, $previous[$key]) }
}
