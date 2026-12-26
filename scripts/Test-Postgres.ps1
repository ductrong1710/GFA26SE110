param(
    [string]$PostgresBin,
    [string]$Dotnet = 'dotnet',
    [string]$Configuration = 'Debug',
    [switch]$NoRestore,
    [switch]$NoBuild,
    [string]$Filter,
    [ValidateSet('FarmMonitoring.UnitTests', 'FarmMonitoring.IntegrationTests')][string]$TestProject,
    [ValidateRange(0, 64)]
    [int]$MaxParallelThreads,
    [ValidatePattern('^[a-zA-Z0-9_.-]+\.log$')][string]$LogName = 'test-latest.log',
    [switch]$BrowserTests,
    [switch]$ManualBrowser,
    [switch]$PaidBrowserTests,
    [switch]$InstallationSandbox,
    [switch]$VerifyBackup,
    [ValidatePattern('^[a-z0-9-]+\.spec\.js$')][string[]]$BrowserSpec,
    [string]$FrontendPath = '../../FE'
)

$ErrorActionPreference = 'Stop'
# pg_ctl status uses exit code 3 for a stopped server. Check native exit codes explicitly.
$PSNativeCommandUseErrorActionPreference = $false
if ($InstallationSandbox) {
    if ($BrowserTests -or $PaidBrowserTests -or $ManualBrowser -or $BrowserSpec -or $TestProject -or $Filter -or $VerifyBackup) {
        throw 'Run the interactive MF01 sandbox separately from automated tests.'
    }
    if (5191 -in [Net.NetworkInformation.IPGlobalProperties]::GetIPGlobalProperties().GetActiveTcpListeners().Port) {
        throw 'Port 5191 is busy. Stop the previous sandbox or PaidBrowser run first.'
    }
    $PaidBrowserTests = $true
    if (!$PSBoundParameters.ContainsKey('FrontendPath')) { $FrontendPath = '../FrontEnd' }
}
if ($ManualBrowser -and ($BrowserTests -or $PaidBrowserTests -or $BrowserSpec -or $VerifyBackup)) {
    throw 'Select manual browser mode without another browser runner, spec or backup verification.'
}
if ($VerifyBackup -and -not $BrowserTests) { throw 'VerifyBackup requires BrowserTests to populate the disposable database.' }
if ($BrowserTests -and $PaidBrowserTests) { throw 'Select one browser runner.' }
if ($TestProject -and ($BrowserTests -or $PaidBrowserTests -or $ManualBrowser)) { throw 'TestProject selects a .NET test project only.' }
$testTarget = @(if ($TestProject) { "tests/$TestProject/$TestProject.csproj" })
if ($InstallationSandbox) { $testTarget = @('tests/FarmMonitoring.PaidBrowser/FarmMonitoring.PaidBrowser.csproj') }
if (-not $PostgresBin) { $PostgresBin = $env:POSTGRES_BIN }
if ($InstallationSandbox -and !$PostgresBin) {
    $localBin = Join-Path $PSScriptRoot '../.local/pg18-tools/node_modules/@embedded-postgres/windows-x64/native/bin'
    if (Test-Path -LiteralPath (Join-Path $localBin 'pg_ctl.exe')) { $PostgresBin = (Resolve-Path -LiteralPath $localBin).Path }
}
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
$backendRoot = [IO.Path]::GetFullPath((Split-Path -Parent $PSScriptRoot))
$localRoot = Join-Path $backendRoot '.local'
$runPath = Join-Path $localRoot ('postgres-' + [Guid]::NewGuid().ToString('N'))
$dataPath = Join-Path $runPath 'data'
$passwordPath = Join-Path $runPath 'password.txt'
$PostgresBin = (Resolve-Path -LiteralPath $PostgresBin).Path
$pgCtl = Join-Path $PostgresBin 'pg_ctl.exe'
$previousTestMarker = $env:SMARTFARM_AUTOMATED_TEST
$previousDisposableCluster = $env:SMARTFARM_DISPOSABLE_POSTGRES_RUN
$previousConnection = $env:TEST_POSTGRES_CONNECTION
$previousTestPsql = $env:TEST_POSTGRES_PSQL
$workspaceCreated = $false
$locationPushed = $false
$startAttempted = $false
$startProcess = $null
$runFailed = $false

function Assert-WorkspacePath {
    if ([IO.Path]::GetFullPath($runPath) -ne $runPath -or
        [IO.Path]::GetDirectoryName($runPath) -ne $localRoot -or
        [IO.Path]::GetFileName($runPath) -cnotmatch '^postgres-[0-9a-f]{32}$') {
        throw 'Refusing to use a path outside this run''s PostgreSQL workspace.'
    }
    for ($path = $runPath; $path; $path = [IO.Path]::GetDirectoryName($path)) {
        try { $attributes = [IO.File]::GetAttributes($path) }
        catch [IO.FileNotFoundException] { continue }
        catch [IO.DirectoryNotFoundException] { continue }
        if ($attributes -band [IO.FileAttributes]::ReparsePoint) {
            throw "Refusing to use a linked PostgreSQL workspace: $path"
        }
    }
}

function Confirm-WorkspaceHasNoLinks {
    $directories = [Collections.Generic.Stack[IO.DirectoryInfo]]::new()
    $directories.Push([IO.DirectoryInfo]::new($runPath))
    while ($directories.Count) {
        foreach ($item in $directories.Pop().EnumerateFileSystemInfos()) {
            if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) {
                throw "Refusing recursive cleanup because the workspace contains a link: $($item.FullName)"
            }
            if ($item -is [IO.DirectoryInfo]) { $directories.Push($item) }
        }
    }
}

function Stop-TestPostgres {
    # Startup can time out after spawning postgres. Wait for the launcher before checking status.
    if ($null -eq $startProcess -or -not $startProcess.WaitForExit(15000)) {
        throw 'Could not confirm that the PostgreSQL startup process finished.'
    }
    if ([IO.File]::GetAttributes($dataPath) -band [IO.FileAttributes]::ReparsePoint) {
        throw 'Refusing to stop PostgreSQL through a linked data directory.'
    }
    $status = & $pgCtl -D $dataPath status 2>&1
    $statusCode = $LASTEXITCODE
    if ($statusCode -eq 0) {
        $stop = & $pgCtl -D $dataPath -m fast -w -t 30 stop 2>&1
        $stopCode = $LASTEXITCODE
        $status = & $pgCtl -D $dataPath status 2>&1
        $statusCode = $LASTEXITCODE
        if ($stopCode -ne 0 -and $statusCode -eq 0) {
            # A test cluster waiting on a Windows shutdown checkpoint can be discarded.
            $stop = & $pgCtl -D $dataPath -m immediate -w -t 15 stop 2>&1
            $stopCode = $LASTEXITCODE
            $status = & $pgCtl -D $dataPath status 2>&1
            $statusCode = $LASTEXITCODE
        }
        if ($stopCode -ne 0 -and $statusCode -ne 3) {
            throw "pg_ctl stop failed (exit $stopCode): $stop"
        }
    }
    if ($statusCode -ne 3 -or (Test-Path -LiteralPath (Join-Path $dataPath 'postmaster.pid'))) {
        throw "Could not confirm PostgreSQL is stopped (pg_ctl status exit $statusCode): $status"
    }
}

# A forced process termination may prevent finally from running.
try {
    Assert-WorkspacePath
    New-Item -ItemType Directory -Path $localRoot -Force | Out-Null
    New-Item -ItemType Directory -Path $runPath | Out-Null
    $workspaceCreated = $true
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
    $locationPushed = $true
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
    $startAttempted = $true
    $startProcess = Start-Process -FilePath $pgCtl -ArgumentList $startArguments -WindowStyle Hidden -PassThru `
        -RedirectStandardOutput (Join-Path $runPath 'start.out') -RedirectStandardError (Join-Path $runPath 'start.err')
    # Windows PowerShell 5.1 needs the handle before a redirected process exits to read its exit code.
    $null = $startProcess.Handle
    if (-not $startProcess.WaitForExit(45000)) {
        throw 'PostgreSQL startup did not finish within 45 seconds.'
    }
    if ($startProcess.ExitCode -ne 0) {
        $startError = Get-Content -LiteralPath $serverLog -Tail 8 -ErrorAction SilentlyContinue
        if (-not $startError) { $startError = Get-Content -LiteralPath (Join-Path $runPath 'start.err') -Tail 8 }
        throw "PostgreSQL start failed (exit $($startProcess.ExitCode)): $($startError -join ' ')"
    }
    $serverStatus = & $pgCtl -D $dataPath status 2>&1
    if ($LASTEXITCODE -ne 0) { throw "PostgreSQL start failed: $serverStatus" }
    $env:SMARTFARM_AUTOMATED_TEST = "1"
    $env:SMARTFARM_DISPOSABLE_POSTGRES_RUN = "1"
    $env:TEST_POSTGRES_CONNECTION = "Host=127.0.0.1;Port=$port;Database=postgres;Username=auth_test;Password=$testPassword;Include Error Detail=false"
    $env:TEST_POSTGRES_PSQL = Join-Path $PostgresBin 'psql.exe'
    if (-not $NoRestore) {
        & $Dotnet restore @testTarget
        if ($LASTEXITCODE -ne 0) { throw 'dotnet restore failed.' }
    }
    if (!$NoBuild) {
        $buildTarget = @(if ($BrowserTests -or $ManualBrowser) { 'src/FarmMonitoring.Api' } else { $testTarget })
        & $Dotnet build @buildTarget --no-restore --configuration $Configuration
        if ($LASTEXITCODE -ne 0) { throw 'dotnet build failed.' }
    }
    if ($PaidBrowserTests) {
        $frontend = (Resolve-Path -LiteralPath $FrontendPath).Path
        $paidMailbox = Join-Path $runPath 'mail'
        New-Item -ItemType Directory -Path $paidMailbox | Out-Null
        $paidEnvironment = @{
            E2E_API_URL = 'http://127.0.0.1:5191'
            E2E_MAILBOX = $paidMailbox
            CONSULTATION_TEST_PSQL = $env:TEST_POSTGRES_PSQL
            ASPNETCORE_TEST_CONTENTROOT_FARMMONITORING_API = Join-Path $backendRoot 'src/FarmMonitoring.Api'
            Email__Enabled = 'false'
            Email__WorkerEnabled = 'false'
        }
        if ($InstallationSandbox) {
            $paidEnvironment['VITE_API_PROXY_TARGET'] = $paidEnvironment.E2E_API_URL
            $paidEnvironment['VITE_API_BASE_URL'] = $null
            $tools = Join-Path $backendRoot '.local/ffmpeg'
            if (Test-Path -LiteralPath (Join-Path $tools 'ffmpeg.exe')) { $paidEnvironment['Path'] = "$tools;$env:Path" }
        }
        $previousPaidEnvironment = @{}
        foreach ($key in $paidEnvironment.Keys) {
            $previousPaidEnvironment[$key] = [Environment]::GetEnvironmentVariable($key)
            [Environment]::SetEnvironmentVariable($key, $paidEnvironment[$key])
        }
        $paidArgs = @('run', '--project', 'tests/FarmMonitoring.PaidBrowser', '--configuration', $Configuration, '-p:NuGetAudit=false')
        if ($NoRestore) { $paidArgs += '--no-restore' }
        if ($NoBuild) { $paidArgs += '--no-build' }
        try {
            if ($InstallationSandbox) {
                $webRoot = Join-Path $runPath 'web'
                Push-Location -LiteralPath $frontend
                try {
                    & node node_modules/vite/bin/vite.js build --mode installation-sandbox --outDir $webRoot
                    if ($LASTEXITCODE -ne 0) { throw 'Sandbox UI build failed.' }
                } finally { Pop-Location }
                & $Dotnet run --project tests/FarmMonitoring.PaidBrowser --no-build --no-restore --configuration $Configuration -- --installation-sandbox $webRoot
            } else {
                & $Dotnet @paidArgs -- "$frontend" (Join-Path $frontend playwright.config.js)
            }
            if ($LASTEXITCODE -ne 0) { throw 'Isolated PayOS-mock browser tests failed.' }
        } finally {
            foreach ($key in $previousPaidEnvironment.Keys) {
                [Environment]::SetEnvironmentVariable($key, $previousPaidEnvironment[$key])
            }
        }
        return
    }
    if ($BrowserTests -or $ManualBrowser) {
        $browserArgs = @{ Configuration = $Configuration; Manual = $ManualBrowser; RunPath = $runPath }
        if ($BrowserSpec) { $browserArgs.Spec = $BrowserSpec }
        $browserScript = Join-Path $FrontendPath 'scripts/Test-Browser.ps1'
        if (!(Test-Path $browserScript) -and !$PSBoundParameters.ContainsKey('FrontendPath')) {
            $browserScript = Join-Path $backendRoot '../frontend/scripts/Test-Browser.ps1'
        }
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
    $runnerSettings = if ($MaxParallelThreads -gt 0) { @('--', "xUnit.MaxParallelThreads=$MaxParallelThreads") } else { @() }
    & $Dotnet test @testTarget --no-build --configuration $Configuration --logger 'console;verbosity=normal' --logger trx @filterArguments @runnerSettings *> (Join-Path $backendRoot ('.local/' + $LogName))
    $testResult = $LASTEXITCODE
    Get-Content (Join-Path $backendRoot ('.local/' + $LogName)) -Tail 90
    if ($testResult -ne 0) { throw "dotnet test failed. See .local/$LogName and TestResults." }
}
catch {
    $runFailed = $true
    throw
}
finally {
    $env:SMARTFARM_AUTOMATED_TEST = $previousTestMarker
    $env:SMARTFARM_DISPOSABLE_POSTGRES_RUN = $previousDisposableCluster
    $env:TEST_POSTGRES_CONNECTION = $previousConnection
    $env:TEST_POSTGRES_PSQL = $previousTestPsql
    if ($locationPushed) { Pop-Location }
    if ($workspaceCreated) {
        try {
            Assert-WorkspacePath
            if ($startAttempted) { Stop-TestPostgres }
            Confirm-WorkspaceHasNoLinks
            # Recursive removal is restricted to the workspace this invocation created.
            Remove-Item -LiteralPath $runPath -Recurse -Force -ErrorAction Stop
            if (Test-Path -LiteralPath $runPath) { throw 'The workspace still exists after removal.' }
        }
        catch {
            $cleanupError = "PostgreSQL cleanup failed for '$runPath': $($_.Exception.Message)"
            if ($runFailed) {
                Write-Warning -Message $cleanupError -WarningAction Continue
            } else {
                throw $cleanupError
            }
        }
    }
    if (!$runFailed) { $global:LASTEXITCODE = 0 }
}
