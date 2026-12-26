#requires -RunAsAdministrator
# Applies only to the Debug executable on its device-https Wi-Fi address.
[CmdletBinding()]
param([ipaddress]$HotspotPi)

$ErrorActionPreference = 'Stop'
$api = Join-Path $PSScriptRoot '../src/FarmMonitoring.Api'
$settings = Get-Content -LiteralPath "$api/Properties/launchSettings.json" -Raw | ConvertFrom-Json
$profileSettings = if ($HotspotPi) { $settings.profiles.'device-hotspot-https' } else { $settings.profiles.'device-https' }
$endpoint = [uri]($profileSettings.applicationUrl.Split(';')[0])
if ($endpoint.Scheme -ne 'https' -or $endpoint.HostNameType -ne 'IPv4' -or $endpoint.Port -ne 7043) {
    throw 'Expected the device-https IPv4 endpoint on port 7043.'
}
$ip = $endpoint.Host
$adapter = Get-NetIPAddress -AddressFamily IPv4 -IPAddress $ip
if ((-not $HotspotPi -and $adapter.InterfaceAlias -ne 'Wi-Fi') -or
    $adapter.PrefixLength -ne 24 -or $ip -notmatch '^192\.168\.(\d{1,3})\.\d+$') {
    throw 'Check Wi-Fi address and subnet. This rule supports a 192.168.x.0/24 development LAN.'
}
$octet = [int]$Matches[1]
$program = (Resolve-Path -LiteralPath "$api/bin/Debug/net10.0/FarmMonitoring.Api.exe").Path
$common = @{
    Direction = 'Inbound'
    Protocol = 'TCP'
    LocalAddress = $ip
    LocalPort = 7043
    Program = $program
    Profile = @('Public','Private')
    Enabled = 'True'
}
$lan = "192.168.$octet.0/24"
$lower = if ($octet -eq 0) { '192.167.255.255' } else { "192.168.$($octet - 1).255" }
$upper = if ($octet -eq 255) { '192.169.0.0' } else { "192.168.$($octet + 1).0" }
# A pre-existing broad application allow rule can coexist with a narrower allow.
# Block off-subnet clients on this endpoint only. Leave all unrelated rules intact.
$rules = @(
    @{ Name='SmartFarm-DeviceHttps-OffLan'; Action='Block'; RemoteAddress=@("0.0.0.0-$lower","$upper-255.255.255.255") }
    @{ Name='SmartFarm-DeviceHttps-Lan'; Action='Allow'; RemoteAddress=$lan }
)
if ($HotspotPi) {
    $client = $HotspotPi.IPAddressToString
    $last = [int]$HotspotPi.GetAddressBytes()[3]
    if ($ip -ne '192.168.137.1' -or $client -notlike '192.168.137.*' -or $last -lt 2 -or $last -gt 254) {
        throw 'Expected a Raspberry Pi client on the Windows 192.168.137.0/24 hotspot.'
    }
    # Exact local and remote IPs avoid depending on Windows' dynamic hotspot adapter name.
    $lan = $client
    $rules = @(
        @{ Name='SmartFarm-DeviceHttps-HotspotOthers'; Action='Block'; RemoteAddress=@("0.0.0.0-192.168.137.$($last-1)","192.168.137.$($last+1)-255.255.255.255") }
        @{ Name='SmartFarm-DeviceHttps-HotspotPi'; Action='Allow'; RemoteAddress=$client }
    )
} else {
    $common.InterfaceAlias = 'Wi-Fi'
}
foreach ($rule in $rules) {
    if (Get-NetFirewallRule -Name $rule.Name -ErrorAction SilentlyContinue) {
        Set-NetFirewallRule @common @rule | Out-Null
    } else {
        New-NetFirewallRule @common @rule -DisplayName $rule.Name | Out-Null
    }
}
Write-Output "SmartFarm HTTPS on ${ip}:7043 for $lan"
