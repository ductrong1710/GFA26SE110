param(
    [string]$PostgresBin,
    [string]$Dotnet = 'dotnet',
    [string]$Configuration = 'Debug',
    [switch]$NoRestore,
    [string]$Filter,
    [ValidatePattern('^[a-zA-Z0-9_.-]+\.log$')][string]$LogName = 'test-latest.log',
    [switch]$BrowserTests,
    [switch]$PaidBrowserTests,
    [switch]$VerifyBackup,
    [ValidatePattern('^[a-z0-9-]+\.spec\.js$')][string]$BrowserSpec
)

$ErrorActionPreference = 'Stop'
if ($VerifyBackup -and -not $BrowserTests) { throw 'VerifyBackup requires BrowserTests to populate the disposable database.' }
if ($BrowserTests -and $PaidBrowserTests) { throw 'Select one browser runner.' }
if (-not $PostgresBin) { $PostgresBin = $env:POSTGRES_BIN }
if (-not $PostgresBin) {
    $initdbCommand = Get-Command initdb.exe -ErrorAction SilentlyContinue
    if ($initdbCommand) { $PostgresBin = Split-Path -Parent $initdbCommand.Source }
}
if (-not $PostgresBin) {
    $postgresRoots = @()
    if ($env:ProgramFiles) { $postgresRoots += Join-Path $env:ProgramFiles 'PostgreSQL' }
    if (${env:ProgramFiles(x86)}) { $postgresRoots += Join-Path ${env:ProgramFiles(x86)} 'PostgreSQL' }
    foreach ($root in $postgresRoots) {
        if (Test-Path -LiteralPath $root) {
            $PostgresBin = Get-ChildItem -LiteralPath $root -Directory |
                Sort-Object Name -Descending |
                ForEach-Object { Join-Path $_.FullName 'bin' } |
                Where-Object { Test-Path -LiteralPath (Join-Path $_ 'initdb.exe') } |
                Select-Object -First 1
            if ($PostgresBin) { break }
        }
    }
}
if (-not $PostgresBin) {
    throw 'Could not locate PostgreSQL binaries. Install PostgreSQL or set POSTGRES_BIN to the folder containing initdb.exe and pg_ctl.exe.'
}
foreach ($binary in @('initdb.exe', 'pg_ctl.exe')) {
    if (-not (Test-Path -LiteralPath (Join-Path $PostgresBin $binary))) {
        throw "PostgresBin '$PostgresBin' must contain $binary."
    }
}
$backendRoot = Split-Path -Parent $PSScriptRoot
$runPath = Join-Path $backendRoot ('.local/postgres-' + [Guid]::NewGuid().ToString('N'))
$dataPath = Join-Path $runPath 'data'
$passwordPath = Join-Path $runPath 'password.txt'
$previousConnection = $env:TEST_POSTGRES_CONNECTION
$previousTestPsql = $env:TEST_POSTGRES_PSQL
$started = $false
New-Item -ItemType Directory -Path $runPath -Force | Out-Null
# Restrict the ephemeral cluster and password file to the current Windows account.
if ($env:OS -eq 'Windows_NT') {
    $account = [System.Security.Principal.WindowsIdentity]::GetCurrent().Name
    & icacls.exe $runPath /inheritance:r /grant:r "${account}:(OI)(CI)F" | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'Could not restrict temporary PostgreSQL directory permissions.' }
}
$passwordBytes = New-Object byte[] 32
$randomGenerator = [System.Security.Cryptography.RandomNumberGenerator]::Create()
try {
    $randomGenerator.GetBytes($passwordBytes)
    $testPassword = [Convert]::ToBase64String($passwordBytes)
}
finally { $randomGenerator.Dispose() }
Set-Content -LiteralPath $passwordPath -Value $testPassword -NoNewline

Push-Location $backendRoot
try {
    # Ask the OS for an available local port. pg_ctl fails safely if it is taken meanwhile.
    $listener = [System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::Loopback, 0)
    $listener.Start()
    $port = $listener.LocalEndpoint.Port
    $listener.Stop()
    & (Join-Path $PostgresBin 'initdb.exe') -D $dataPath -U auth_test --auth=scram-sha-256 --pwfile=$passwordPath --encoding=UTF8 --locale=C
    if ($LASTEXITCODE -ne 0) { throw 'initdb failed.' }
    # Wait for pg_ctl only, not its long-lived postgres child. Separate file handles
    # avoid a redirected PowerShell pipeline waiting forever for child output streams.
    $serverLog = Join-Path $runPath 'server.log'
    $postgresOptions = "-h 127.0.0.1 -p $port"
    if ($PaidBrowserTests) { $postgresOptions += ' -c shared_buffers=32MB -c max_connections=30' }
    $startArguments = @('-D', ('"' + $dataPath + '"'), '-l', ('"' + $serverLog + '"'),
        '-o', ('"' + $postgresOptions + '"'), '-w', '-t', '30', 'start')
    $startProcess = Start-Process -FilePath (Join-Path $PostgresBin 'pg_ctl.exe') -ArgumentList $startArguments -WindowStyle Hidden -PassThru `
        -RedirectStandardOutput (Join-Path $runPath 'start.out') -RedirectStandardError (Join-Path $runPath 'start.err')
    if (-not $startProcess.WaitForExit(45000)) {
        throw "PostgreSQL start failed. See $serverLog"
    }
    $serverStatus = & (Join-Path $PostgresBin 'pg_ctl.exe') -D $dataPath status 2>&1
    if ($LASTEXITCODE -ne 0) { throw "PostgreSQL start failed: $serverStatus. See $serverLog" }
    $started = $true
    $env:TEST_POSTGRES_CONNECTION = "Host=127.0.0.1;Port=$port;Database=postgres;Username=auth_test;Password=$testPassword;Include Error Detail=false"
    $env:TEST_POSTGRES_PSQL = Join-Path $PostgresBin 'psql.exe'
    if (-not $NoRestore) {
        & $Dotnet restore
        if ($LASTEXITCODE -ne 0) { throw 'dotnet restore failed.' }
    }
    & $Dotnet build --no-restore --configuration $Configuration
    if ($LASTEXITCODE -ne 0) { throw 'dotnet build failed.' }
    if ($PaidBrowserTests) {
        $frontend = (Resolve-Path '../../FE').Path
        $paidEnvironment = @{
            E2E_API_URL = 'http://127.0.0.1:5191'
            VITE_API_PROXY_TARGET = 'http://127.0.0.1:5191'
            CONSULTATION_TEST_PSQL = $env:TEST_POSTGRES_PSQL
            ASPNETCORE_TEST_CONTENTROOT_FARMMONITORING_API = Join-Path $backendRoot 'src/FarmMonitoring.Api'
            Email__Enabled = 'false'
            Email__WorkerEnabled = 'false'
        }
        $previousPaidEnvironment = @{}
        foreach ($key in $paidEnvironment.Keys) {
            $previousPaidEnvironment[$key] = [Environment]::GetEnvironmentVariable($key)
            [Environment]::SetEnvironmentVariable($key, $paidEnvironment[$key])
        }
        $paidArgs = @('run', '--project', 'tests/FarmMonitoring.PaidBrowser', '--configuration', $Configuration, '-p:NuGetAudit=false')
        if ($NoRestore) { $paidArgs += '--no-restore' }
        try {
            Push-Location $frontend
            try {
                npm run build
                if ($LASTEXITCODE -ne 0) { throw 'Browser fixture FE build failed.' }
            } finally { Pop-Location }
            & $Dotnet @paidArgs -- "$frontend" (Join-Path $frontend playwright.config.js)
            if ($LASTEXITCODE -ne 0) { throw 'Isolated PayOS-mock browser tests failed.' }
        } finally {
            foreach ($key in $previousPaidEnvironment.Keys) {
                [Environment]::SetEnvironmentVariable($key, $previousPaidEnvironment[$key])
            }
        }
        return
    }
    if ($BrowserTests) {
        $browserArgs = @{ Configuration = $Configuration }
        if ($BrowserSpec) { $browserArgs.Spec = $BrowserSpec }
        $browserScript = Join-Path $backendRoot '../../FE/scripts/Test-Browser.ps1'
        if (!(Test-Path $browserScript)) { $browserScript = Join-Path $backendRoot '../frontend/scripts/Test-Browser.ps1' }
        & $browserScript @browserArgs
        if ($VerifyBackup) {
            $previousPgPassword = $env:PGPASSWORD
            try {
                $env:PGPASSWORD = $testPassword
                $pgArgs = @('-h', '127.0.0.1', '-p', "$port", '-U', 'auth_test')
                $archive = Join-Path $runPath 'browser.backup'
                & (Join-Path $PostgresBin 'pg_dump.exe') @pgArgs -d postgres -Fc -f $archive
                if ($LASTEXITCODE -ne 0) { throw 'Backup failed.' }
                & (Join-Path $PostgresBin 'createdb.exe') @pgArgs restored_browser
                if ($LASTEXITCODE -ne 0) { throw 'Creating restore target failed.' }
                & (Join-Path $PostgresBin 'pg_restore.exe') @pgArgs -d restored_browser --exit-on-error $archive
                if ($LASTEXITCODE -ne 0) { throw 'Restore failed.' }
                # Compare all application rows, including history and image bytes, without printing their contents.
                $fingerprint = Join-Path $runPath 'fingerprint.sql'
                @'
SELECT format('SELECT %L, count(*), md5(coalesce(string_agg(to_jsonb(t)::text, E''\n'' ORDER BY to_jsonb(t)::text), '''')) FROM %I.%I t;', table_name, table_schema, table_name)
FROM information_schema.tables WHERE table_schema = 'public' AND table_type = 'BASE TABLE' ORDER BY table_name
\gexec
SELECT sequencename, last_value FROM pg_sequences WHERE schemaname = 'public' ORDER BY sequencename;
'@ | Set-Content -LiteralPath $fingerprint
                $source = & (Join-Path $PostgresBin 'psql.exe') @pgArgs -d postgres -X -A -t -v ON_ERROR_STOP=1 -f $fingerprint
                if ($LASTEXITCODE -ne 0) { throw 'Source verification failed.' }
                $restored = & (Join-Path $PostgresBin 'psql.exe') @pgArgs -d restored_browser -X -A -t -v ON_ERROR_STOP=1 -f $fingerprint
                if ($LASTEXITCODE -ne 0) { throw 'Restored verification failed.' }
                if (!$source -or ($source -join "`n") -cne ($restored -join "`n")) { throw 'Restored rows or sequences differ from the source.' }
                Write-Output 'Backup/restore passed: all public table row fingerprints and sequence values match.'
            } finally { $env:PGPASSWORD = $previousPgPassword }
        }
        return
    }
    $filterArguments = if ($Filter) { @('--filter', $Filter) } else { @() }
    & $Dotnet test --no-build --configuration $Configuration --logger 'console;verbosity=normal' --logger trx @filterArguments *> (Join-Path $backendRoot ('.local/' + $LogName))
    $testResult = $LASTEXITCODE
    Get-Content (Join-Path $backendRoot ('.local/' + $LogName)) -Tail 90
    if ($testResult -ne 0) { throw "dotnet test failed. See .local/$LogName and TestResults." }
}
finally {
    if ($started) {
        & (Join-Path $PostgresBin 'pg_ctl.exe') -D $dataPath -m fast -w -t 30 stop
    }
    $env:TEST_POSTGRES_CONNECTION = $previousConnection
    $env:TEST_POSTGRES_PSQL = $previousTestPsql
    # Verify the only file being removed belongs to this generated test workspace.
    $resolvedPassword = [System.IO.Path]::GetFullPath($passwordPath)
    $allowedRun = [System.IO.Path]::GetFullPath($runPath) + [System.IO.Path]::DirectorySeparatorChar
    if (-not $resolvedPassword.StartsWith($allowedRun, [System.StringComparison]::OrdinalIgnoreCase)) {
        throw 'Refusing cleanup outside the temporary PostgreSQL directory.'
    }
    Remove-Item -LiteralPath $resolvedPassword -ErrorAction SilentlyContinue
    Pop-Location
}
