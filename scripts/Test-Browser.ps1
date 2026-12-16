param(
    [string]$Configuration = 'Release',
    [ValidatePattern('^[a-z0-9-]+\.spec\.js$')][string[]]$Spec,
    [switch]$Manual,
    [Parameter(Mandatory)][string]$RunPath
)
$ErrorActionPreference = 'Stop'
foreach ($port in @(5179, 5189, 5190)) {
    $listener = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback, $port)
    try { $listener.Start() } finally { $listener.Stop() }
}
if ($env:SMARTFARM_AUTOMATED_TEST -ne '1' -or
    $env:TEST_POSTGRES_CONNECTION -notmatch '^Host=127\.0\.0\.1;Port=\d+;Database=postgres;Username=auth_test;' -or
    $RunPath -notmatch '[\\/]postgres-[0-9a-f]{32}$' -or !(Test-Path (Join-Path $RunPath 'data/postmaster.pid'))) {
    throw 'Run through backend/scripts/Test-Postgres.ps1 -BrowserTests to use its disposable database.'
}
$frontend = Split-Path -Parent $PSScriptRoot
$backend = Split-Path -Parent (Split-Path -Parent (Resolve-Path -LiteralPath $RunPath).Path)
if (!(Test-Path -LiteralPath (Join-Path $backend 'FarmMonitoring.slnx'))) { throw 'Expected the disposable cluster under the backend worktree.' }
$log = Join-Path $backend '.local/browser-api'
$mailbox = Join-Path $RunPath 'mail'
$jwtKeyBytes = New-Object byte[] 48
$randomGenerator = [Security.Cryptography.RandomNumberGenerator]::Create()
try { $randomGenerator.GetBytes($jwtKeyBytes) } finally { $randomGenerator.Dispose() }
$settings = @{
    ConnectionStrings__DefaultConnection = $env:TEST_POSTGRES_CONNECTION
    ASPNETCORE_ENVIRONMENT = 'Development'
    DOTNET_ENVIRONMENT = 'Development'
    Jwt__SecretKey = [Convert]::ToBase64String($jwtKeyBytes)
    Jwt__Issuer = 'BrowserTests'
    Jwt__Audience = 'BrowserTests'
    SEED_ADMIN_EMAIL = 'browser-admin@example.test'
    SEED_ADMIN_PASSWORD = 'Browser-' + [Guid]::NewGuid().ToString('N') + '-1!'
    Monitoring__Enabled = 'false'
    SMARTFARM_AUTOMATED_TEST = '1'
    SMARTFARM_TEST_RUN_ID = [Guid]::NewGuid().ToString('N')
    SMARTFARM_TEST_SMTP_PORT = '5190'
    E2E_MAILBOX = $mailbox
    E2E_PAID_FIXTURE = '0'
    CONSULTATION_DEV_URL = ''
    MaintenanceScheduler__Enabled = 'true'
    MaintenanceScheduler__IntervalSeconds = '1'
    Cors__AllowedOrigins__0 = 'http://127.0.0.1:5179'
    VITE_API_BASE_URL = ''
    VITE_API_PROXY_TARGET = 'http://127.0.0.1:5189'
    VITE_LOCAL_HTTPS = 'false'
    E2E_API_URL = 'http://127.0.0.1:5189'
    PayOS__ReturnUrl = 'http://127.0.0.1:5179'
    PayOS__CancelUrl = 'http://127.0.0.1:5179'
    E2E_PSQL = $env:TEST_POSTGRES_PSQL
    RentalExpiration__Enabled = 'true'
    RentalExpiration__IntervalSeconds = '1'
}
$previous = @{}
if ($Spec -contains 'online-consultation-postgres.spec.js') {
    $settings.SiteVisitLeadTime__Enabled = 'false'
    $settings.SiteVisitPricing__Version = 'BROWSER-TEST'
    $settings.SiteVisitPricing__T1Km = '20'
    $settings.SiteVisitPricing__T2Km = '80'
    $settings.SiteVisitPricing__Offices__OFFICE_1 = 'Trụ sở kiểm thử'
}
$apiProcess = $null
$mailProcess = $null
$webProcess = $null
foreach ($key in $settings.Keys) { $previous[$key] = [Environment]::GetEnvironmentVariable($key); [Environment]::SetEnvironmentVariable($key, $settings[$key]) }
Push-Location $backend
try {
    New-Item -ItemType Directory -Path $mailbox | Out-Null
    $mailProcess = Start-Process node -ArgumentList 'e2e/test-mailbox.js' -WorkingDirectory $frontend -WindowStyle Hidden -PassThru
    for ($attempt = 0; $attempt -lt 40 -and !(Test-Path (Join-Path $mailbox 'ready')); $attempt++) {
        if ($mailProcess.HasExited) { throw 'Local SMTP mailbox exited before becoming ready.' }
        Start-Sleep -Milliseconds 250
    }
    if ($mailProcess.HasExited -or !(Test-Path (Join-Path $mailbox 'ready'))) { throw 'Local SMTP mailbox did not become ready.' }
    dotnet ef database update --project src/FarmMonitoring.Infrastructure --startup-project src/FarmMonitoring.Api --configuration $Configuration --no-build
    if ($LASTEXITCODE -ne 0) { throw 'Disposable browser database migration failed.' }
    $dll = Join-Path $backend "src/FarmMonitoring.Api/bin/$Configuration/net10.0/FarmMonitoring.Api.dll"
    $apiProcess = Start-Process dotnet -ArgumentList @(('"' + $dll + '"'), '--urls', $env:E2E_API_URL,
        '--PayOS:ClientId=', '--PayOS:ApiKey=', '--PayOS:ChecksumKey=',
        '--HttpsRedirection:Enabled=false', '--ForwardedHeaders:Enabled=false') -WorkingDirectory (Join-Path $backend 'src/FarmMonitoring.Api') -WindowStyle Hidden -PassThru -RedirectStandardOutput "$log.out" -RedirectStandardError "$log.err"
    $ready = $false
    for ($attempt = 0; $attempt -lt 40; $attempt++) {
        if ($apiProcess.HasExited) { throw "Browser API exited. Inspect $log.err and $log.out" }
        try {
            $response = Invoke-WebRequest "$env:E2E_API_URL/swagger/v1/swagger.json" -UseBasicParsing -TimeoutSec 2
            if ($response.Headers['X-SmartFarm-Test-Run'] -eq $env:SMARTFARM_TEST_RUN_ID) { $ready = $true; break }
        } catch {}
        Start-Sleep -Milliseconds 500
    }
    if (!$ready) { throw 'Browser API did not become ready.' }
    Set-Location $frontend
    if ($Manual) {
        $webProcess = Start-Process node -ArgumentList @('node_modules/vite/bin/vite.js','--host','127.0.0.1','--port','5179','--strictPort') -WorkingDirectory $frontend -WindowStyle Hidden -PassThru
        $ready = $false
        for ($attempt = 0; $attempt -lt 40; $attempt++) {
            if ($webProcess.HasExited -or $apiProcess.HasExited -or $mailProcess.HasExited) { throw 'An isolated browser service exited.' }
            try {
                $response = Invoke-WebRequest 'http://127.0.0.1:5179/api/public-contacts' -UseBasicParsing -TimeoutSec 2
                if ($response.Headers['X-SmartFarm-Test-Run'] -eq $env:SMARTFARM_TEST_RUN_ID) { $ready = $true; break }
            } catch {}
            Start-Sleep -Milliseconds 500
        }
        if (!$ready) { throw 'Vite could not reach this isolated API.' }
        $adminFixture = Join-Path $RunPath 'manual-admin.json'
        @{ email = $env:SEED_ADMIN_EMAIL; password = $env:SEED_ADMIN_PASSWORD } |
            ConvertTo-Json -Compress | Set-Content -LiteralPath $adminFixture
        Write-Output "Manual test ready at http://127.0.0.1:5179. Local mailbox: $mailbox"
        Write-Output "Temporary admin account file: $adminFixture"
        Read-Host 'Press Enter to stop the isolated services' | Out-Null
        return
    }
    $specArgs = @(foreach ($file in $Spec) { "e2e/$file" })
    node node_modules/@playwright/test/cli.js test @specArgs
    if ($LASTEXITCODE -ne 0) { throw 'Browser tests failed. Inspect frontend/test-results.' }
}
finally {
    foreach ($process in @($webProcess, $apiProcess, $mailProcess)) {
        if ($process -and !$process.HasExited) { Stop-Process -Id $process.Id; $process.WaitForExit() }
    }
    # PowerShell can coerce $null to an empty string, which overrides Boolean appsettings in later specs.
    foreach ($key in $settings.Keys) {
        if ($null -eq $previous[$key]) {
            [Environment]::SetEnvironmentVariable($key, [NullString]::Value)
        } else {
            [Environment]::SetEnvironmentVariable($key, $previous[$key])
        }
    }
    Pop-Location
}
