param([string]$PostgresBin = 'C:/Program Files/PostgreSQL/18/bin')

Set-Location (Split-Path -Parent $PSScriptRoot)
if (!(Test-Path (Join-Path $PostgresBin 'psql.exe') -PathType Leaf)) { throw 'Pass -PostgresBin with the PostgreSQL bin directory.' }
$ErrorActionPreference='Stop'; $n='uav-paid-e2e-'+[guid]::NewGuid().ToString('N').Substring(0,8); $env:POSTGRES_PASSWORD=[guid]::NewGuid().ToString('N')
try {
docker run -d --name $n -p 127.0.0.1::5432 -e POSTGRES_PASSWORD -e POSTGRES_USER=auth_test postgres:18-alpine; if($LASTEXITCODE){throw 'docker run'}
if((docker port $n 5432/tcp) -notmatch '^127\.0\.0\.1:(\d+)$'){throw 'Bad binding'}; $p=$Matches[1]; if($p -eq '5432'){throw 'Live port'}
$ready = $false
for($i=0;$i -lt 30;$i++){docker exec $n pg_isready -h 127.0.0.1 -U auth_test | Out-Null; if(!$LASTEXITCODE){$ready = $true; break}; Start-Sleep 1}
if (!$ready) { throw 'Isolated PostgreSQL is not ready.' }
$env:TEST_POSTGRES_CONNECTION="Host=127.0.0.1;Port=$p;Database=postgres;Username=auth_test;Password=$env:POSTGRES_PASSWORD;"
"Test cluster 127.0.0.1:$p, database postgres; fixtures create separate databases"
$env:Email__Enabled='false'; $env:Email__WorkerEnabled='false'; $env:RentalExpiration__Enabled='false'; $env:Monitoring__Enabled='false'; $env:MaintenanceScheduler__Enabled='false'; $env:PayOs__Enabled='false'; $env:HTTP_PROXY='http://127.0.0.1:1'; $env:HTTPS_PROXY=$env:HTTP_PROXY; $env:NO_PROXY='127.0.0.1,localhost'

$backend=$PWD.Path; $frontend=(Resolve-Path '../../FE').Path
$d=Join-Path $env:TEMP ('paid-e2e-'+[guid]::NewGuid().ToString('N')); New-Item -ItemType Directory $d|Out-Null; Write-Output $d
$env:SEED_ADMIN_EMAIL='';$env:SEED_ADMIN_PASSWORD='';$env:PayOS__ClientId='';$env:PayOS__ApiKey='';$env:PayOS__ChecksumKey=''
$env:E2E_API_URL='http://127.0.0.1:5191';$env:VITE_API_BASE_URL=$env:E2E_API_URL;$env:VITE_API_PROXY_TARGET=$env:E2E_API_URL
$env:CONSULTATION_TEST_PSQL=(Join-Path $PostgresBin 'psql.exe'); $env:ASPNETCORE_TEST_CONTENTROOT_FARMMONITORING_API=Join-Path $backend 'src/FarmMonitoring.Api'
$l=[Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback,5191);try{$l.Start()}finally{$l.Stop()}
$cfg=@{testDir=(Join-Path $frontend 'e2e');workers=1;timeout=90000;outputDir=(Join-Path $d 'results');use=@{baseURL='http://127.0.0.1:5192';channel='msedge';headless=$true;launchOptions=@{args=@('--proxy-server=http://127.0.0.1:1')}};webServer=@{command='node node_modules/vite/bin/vite.js --configLoader runner --host 127.0.0.1 --port 5192 --strictPort';cwd=$frontend;url='http://127.0.0.1:5192';reuseExistingServer=$false}}
$f=Join-Path $d 'playwright.config.cjs'; ('module.exports = '+($cfg|ConvertTo-Json -Depth 8 -Compress))|Set-Content $f
dotnet run --project tests/FarmMonitoring.PaidBrowser --artifacts-path "$d/artifacts" -p:NuGetAudit=false -- "$frontend" "$f"
$testExit=$LASTEXITCODE

} finally {docker rm -fv $n | Out-Null}
exit $testExit
