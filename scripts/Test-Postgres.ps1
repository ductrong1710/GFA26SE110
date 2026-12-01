param(
    [Parameter(Mandatory = $true)][string]$PostgresBin,
    [string]$Dotnet = 'dotnet',
    [string]$Configuration = 'Debug',
    [switch]$NoRestore,
    [string]$Filter,
    [ValidatePattern('^[a-zA-Z0-9_.-]+\.log$')][string]$LogName = 'test-latest.log',
    [switch]$BrowserTests,
    [switch]$VerifyBackup,
    [ValidatePattern('^[a-z0-9-]+\.spec\.js$')][string]$BrowserSpec
)

$ErrorActionPreference = 'Stop'
if ($VerifyBackup -and -not $BrowserTests) { throw 'VerifyBackup requires BrowserTests to populate the disposable database.' }
$backendRoot = Split-Path -Parent $PSScriptRoot
$runPath = Join-Path $backendRoot ('.local/postgres-' + [Guid]::NewGuid().ToString('N'))
$dataPath = Join-Path $runPath 'data'
$passwordPath = Join-Path $runPath 'password.txt'
$previousConnection = $env:TEST_POSTGRES_CONNECTION
$previousPostgresBin = $env:TEST_POSTGRES_BIN
$started = $false
New-Item -ItemType Directory -Path $runPath -Force | Out-Null
# Restrict the ephemeral cluster and password file to the current Windows account.
if ($env:OS -eq 'Windows_NT') {
    $account = [System.Security.Principal.WindowsIdentity]::GetCurrent().Name
    & icacls.exe $runPath /inheritance:r /grant:r "${account}:(OI)(CI)F" | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'Could not restrict temporary PostgreSQL directory permissions.' }
}
$passwordBytes = New-Object byte[] 32
$random = [System.Security.Cryptography.RandomNumberGenerator]::Create()
try { $random.GetBytes($passwordBytes) } finally { $random.Dispose() }
$testPassword = [Convert]::ToBase64String($passwordBytes)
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
    $startArguments = @('-D', ('"' + $dataPath + '"'), '-l', ('"' + $serverLog + '"'),
        '-o', ('"-h 127.0.0.1 -p ' + $port + '"'), '-w', '-t', '30', 'start')
    $startProcess = Start-Process -FilePath (Join-Path $PostgresBin 'pg_ctl.exe') -ArgumentList $startArguments -WindowStyle Hidden -PassThru `
        -RedirectStandardOutput (Join-Path $runPath 'start.out') -RedirectStandardError (Join-Path $runPath 'start.err')
    $exited = $startProcess.WaitForExit(45000)
    # Windows PowerShell can leave ExitCode unset on Start-Process handles.
    # pg_ctl status checks the cluster that this run actually started.
    & (Join-Path $PostgresBin 'pg_ctl.exe') -D $dataPath status | Out-Null
    $started = $LASTEXITCODE -eq 0
    if (-not $exited -or -not $started) {
        throw "PostgreSQL start failed. See $serverLog"
    }
    $started = $true
    $env:TEST_POSTGRES_CONNECTION = "Host=127.0.0.1;Port=$port;Database=postgres;Username=auth_test;Password=$testPassword;Include Error Detail=false"
    $env:TEST_POSTGRES_BIN = $PostgresBin
    if (-not $NoRestore) {
        & $Dotnet restore
        if ($LASTEXITCODE -ne 0) { throw 'dotnet restore failed.' }
    }
    & $Dotnet build --no-restore --configuration $Configuration
    if ($LASTEXITCODE -ne 0) { throw 'dotnet build failed.' }
    if ($BrowserTests) {
        $browserArgs = @{ Configuration = $Configuration }
        if ($BrowserSpec) { $browserArgs.Spec = $BrowserSpec }
        $frontendRoot = [IO.Path]::GetFullPath((Join-Path $backendRoot '../GFA26SE110'))
        if ($BrowserSpec -eq 'mf03.spec.js') {
            & $Dotnet run --project (Join-Path $backendRoot 'tools/Mf03BrowserRunner') --configuration $Configuration -- $frontendRoot $Configuration
            if ($LASTEXITCODE -ne 0) { throw 'MF03 browser runner failed.' }
        } else {
            & (Join-Path $frontendRoot 'scripts/Test-Browser.ps1') @browserArgs
        }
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
    # In Windows PowerShell native stderr otherwise aborts on the first failed
    # test; collect the complete baseline and use the process exit code instead.
    $previousErrorAction = $ErrorActionPreference
    try {
        $ErrorActionPreference = 'Continue'
        & $Dotnet test --no-build --configuration $Configuration --logger 'console;verbosity=normal' --logger trx @filterArguments *> (Join-Path $backendRoot ('.local/' + $LogName))
        $testResult = $LASTEXITCODE
    } finally { $ErrorActionPreference = $previousErrorAction }
    Get-Content (Join-Path $backendRoot ('.local/' + $LogName)) -Tail 90
    if ($testResult -ne 0) { throw "dotnet test failed. See .local/$LogName and TestResults." }
}
finally {
    if ($started) {
        & (Join-Path $PostgresBin 'pg_ctl.exe') -D $dataPath -m fast -w -t 30 stop
    }
    $env:TEST_POSTGRES_CONNECTION = $previousConnection
    $env:TEST_POSTGRES_BIN = $previousPostgresBin
    # Verify the only file being removed belongs to this generated test workspace.
    $resolvedPassword = [System.IO.Path]::GetFullPath($passwordPath)
    $allowedRun = [System.IO.Path]::GetFullPath($runPath) + [System.IO.Path]::DirectorySeparatorChar
    if (-not $resolvedPassword.StartsWith($allowedRun, [System.StringComparison]::OrdinalIgnoreCase)) {
        throw 'Refusing cleanup outside the temporary PostgreSQL directory.'
    }
    Remove-Item -LiteralPath $resolvedPassword -ErrorAction SilentlyContinue
    Pop-Location
}
