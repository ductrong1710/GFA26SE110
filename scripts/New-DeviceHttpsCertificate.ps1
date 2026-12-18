#requires -Version 7.4
using namespace System.Security.Cryptography
using namespace System.Security.Cryptography.X509Certificates
using namespace System.Security.AccessControl
using namespace System.Security.Principal

# Run as the Windows user who starts the API. Only the public CA is transferred to the Pi.
[CmdletBinding()]
param([switch]$Renew, [switch]$Hotspot)

$ErrorActionPreference = 'Stop'
if (-not $IsWindows) { throw 'This development profile uses Windows file permissions.' }
$launch = Get-Content -Raw -LiteralPath "$PSScriptRoot/../src/FarmMonitoring.Api/Properties/launchSettings.json" | ConvertFrom-Json
$profileSettings = if ($Hotspot) { $launch.profiles.'device-hotspot-https' } else { $launch.profiles.'device-https' }
$origin = [uri]($profileSettings.applicationUrl.Split(';')[0])
if ($origin.Scheme -ne 'https' -or $origin.HostNameType -ne 'IPv4') { throw 'Expected an IPv4 HTTPS endpoint.' }
$ip = [ipaddress]::Parse($origin.Host)
if (-not (Get-NetIPAddress -AddressFamily IPv4 -IPAddress $ip.IPAddressToString -ErrorAction SilentlyContinue)) {
    throw 'Update the LAN IP in device-https and gateway.json before issuing a certificate.'
}
$leafDir = if ($Hotspot) { 'DeviceHotspotHttps' } else { 'DeviceHttps' }
$dir = Join-Path $env:LOCALAPPDATA "SmartFarm/Development/$leafDir"
$server = Join-Path $dir 'server.pfx'
$public = Join-Path $dir 'SmartFarm-Device-CA.crt'
if (-not $Renew -and ((Test-Path -LiteralPath $server) -or (Test-Path -LiteralPath $public))) {
    throw 'Certificate already exists. Use -Renew only when ready to replace the CA on the Pi.'
}
$folder = [IO.Directory]::CreateDirectory($dir)
if ($folder.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw 'Unexpected certificate directory link.' }
$acl = [DirectorySecurity]::new()
$acl.SetAccessRuleProtection($true, $false)
foreach ($sid in @([WindowsIdentity]::GetCurrent().User, [SecurityIdentifier]::new('S-1-5-18'))) {
    $acl.AddAccessRule([FileSystemAccessRule]::new($sid, 'FullControl', 'ContainerInherit,ObjectInherit', 'None', 'Allow'))
}
Set-Acl -LiteralPath $dir -AclObject $acl

$start = [DateTimeOffset]::UtcNow.AddMinutes(-5)
$sha = [HashAlgorithmName]::SHA256
$padding = [RSASignaturePadding]::Pkcs1
$issuerKey = [RSA]::Create(3072)
$serverKey = [RSA]::Create(3072)
try {
    # Single-use CA. Its signing key never leaves this process.
    $ca = [CertificateRequest]::new("CN=SmartFarm Device Development CA $([guid]::NewGuid().ToString('N').Substring(0,8))", $issuerKey, $sha, $padding)
    $ca.CertificateExtensions.Add([X509BasicConstraintsExtension]::new($true, $true, 0, $true))
    $ca.CertificateExtensions.Add([X509KeyUsageExtension]::new([X509KeyUsageFlags]::KeyCertSign, $true))
    $ca.CertificateExtensions.Add([X509SubjectKeyIdentifierExtension]::new($ca.PublicKey, $false))
    $issuer = $ca.CreateSelfSigned($start, $start.AddDays(395))

    $request = [CertificateRequest]::new("CN=$ip", $serverKey, $sha, $padding)
    $san = [SubjectAlternativeNameBuilder]::new()
    $san.AddIpAddress($ip)
    $san.AddDnsName('localhost')
    $san.AddIpAddress([IPAddress]::Loopback)
    $san.AddIpAddress([IPAddress]::IPv6Loopback)
    $request.CertificateExtensions.Add($san.Build())
    $request.CertificateExtensions.Add([X509BasicConstraintsExtension]::new($false, $false, 0, $true))
    $request.CertificateExtensions.Add([X509KeyUsageExtension]::new([X509KeyUsageFlags]::DigitalSignature -bor [X509KeyUsageFlags]::KeyEncipherment, $true))
    $usage = [OidCollection]::new()
    [void]$usage.Add([Oid]::new('1.3.6.1.5.5.7.3.1'))
    $request.CertificateExtensions.Add([X509EnhancedKeyUsageExtension]::new($usage, $false))
    $request.CertificateExtensions.Add([X509SubjectKeyIdentifierExtension]::new($request.PublicKey, $false))
    $request.CertificateExtensions.Add([X509AuthorityKeyIdentifierExtension]::CreateFromCertificate($issuer, $true, $false))
    $cert = $request.Create($issuer, $start, $start.AddDays(365), [RandomNumberGenerator]::GetBytes(16))
    $leaf = [RSACertificateExtensions]::CopyWithPrivateKey($cert, $serverKey)
    # Kestrel reads this local PFX using the protected directory ACL. Never copy it to the Pi.
    [IO.File]::WriteAllBytes($server, $leaf.Export([X509ContentType]::Pfx))
    [IO.File]::WriteAllText($public, $issuer.ExportCertificatePem() + "`n", [Text.Encoding]::ASCII)
    Write-Output "Server IP $ip, valid until $($leaf.NotAfter.ToString('yyyy-MM-dd'))"
    Write-Output "Public CA $public"
    Write-Output "File SHA256 $((Get-FileHash -LiteralPath $public -Algorithm SHA256).Hash)"
} finally {
    foreach ($resource in @($leaf, $cert, $issuer, $serverKey, $issuerKey)) {
        if ($null -ne $resource) { $resource.Dispose() }
    }
}
