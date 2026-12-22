param(
    [string]$ChecksumsPath = "",
    [string]$KeyPath = "",
    [string]$OutSigPath = ""
)

$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($ChecksumsPath)) {
    $ChecksumsPath = Join-Path $root 'release\SHA256SUMS.txt'
}
if ([string]::IsNullOrWhiteSpace($KeyPath)) {
    if (-not [string]::IsNullOrWhiteSpace($env:AGY_SIGNING_KEY_PATH)) {
        $KeyPath = $env:AGY_SIGNING_KEY_PATH
    } else {
        $KeyPath = Join-Path $env:USERPROFILE '.antigravity-switcher-signing\release-signing-private.xml'
    }
}
if ([string]::IsNullOrWhiteSpace($OutSigPath)) {
    $OutSigPath = $ChecksumsPath + '.sig'
}

if (-not (Test-Path -LiteralPath $ChecksumsPath)) {
    throw "Checksums file not found: $ChecksumsPath"
}
if (-not (Test-Path -LiteralPath $KeyPath)) {
    throw "Private signing key not found: $KeyPath (run scripts/init-signing-key.ps1 or set AGY_SIGNING_KEY_PATH)."
}

# Read exact raw bytes (no BOM stripping or newline conversion)
$rawBytes = [System.IO.File]::ReadAllBytes($ChecksumsPath)
if ($rawBytes.Length -eq 0) {
    throw "Checksums file is empty: $ChecksumsPath"
}

$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
$privXml = [System.IO.File]::ReadAllText($KeyPath, $utf8NoBom)
$sha256Oid = [System.Security.Cryptography.CryptoConfig]::MapNameToOID('SHA256')

$cspSign = New-Object System.Security.Cryptography.CspParameters(24) # PROV_RSA_AES
$rsaSign = New-Object System.Security.Cryptography.RSACryptoServiceProvider($cspSign)
try {
    $rsaSign.PersistKeyInCsp = $false
    $rsaSign.FromXmlString($privXml)
    if ($rsaSign.KeySize -lt 2048) {
        throw "Signing key size must be at least 2048 bits (got $($rsaSign.KeySize))."
    }
    $sigBytes = $rsaSign.SignData($rawBytes, $sha256Oid)
} finally {
    $privXml = $null
    $rsaSign.Clear()
    $rsaSign.Dispose()
}

$sigB64 = [Convert]::ToBase64String($sigBytes)

# Self-verify against the public key pinned in src/UpdateChecker.cs
$updaterPath = Join-Path $root 'src\UpdateChecker.cs'
if (-not (Test-Path -LiteralPath $updaterPath)) {
    throw "UpdateChecker.cs not found: $updaterPath"
}
$updaterSrc = [System.IO.File]::ReadAllText($updaterPath, $utf8NoBom)
$m = [regex]::Match($updaterSrc, 'PinnedReleasePublicKeyXml\s*=\s*"([^"]+)"')
if (-not $m.Success) {
    throw "Could not locate PinnedReleasePublicKeyXml constant in src/UpdateChecker.cs."
}
$pinnedPubXml = $m.Groups[1].Value.Replace('\"', '"')

$cspVerify = New-Object System.Security.Cryptography.CspParameters(24)
$rsaVerify = New-Object System.Security.Cryptography.RSACryptoServiceProvider($cspVerify)
try {
    $rsaVerify.PersistKeyInCsp = $false
    $rsaVerify.FromXmlString($pinnedPubXml)
    if (-not $rsaVerify.VerifyData($rawBytes, $sha256Oid, $sigBytes)) {
        throw "Signature verification FAILED against PinnedReleasePublicKeyXml in src/UpdateChecker.cs. Check that you are using the matching private key."
    }
} finally {
    $rsaVerify.Clear()
    $rsaVerify.Dispose()
}

$tmp = $OutSigPath + '.' + [Guid]::NewGuid().ToString('N') + '.tmp'
try {
    [System.IO.File]::WriteAllText($tmp, $sigB64 + "`n", $utf8NoBom)
    Move-Item -LiteralPath $tmp -Destination $OutSigPath -Force
} catch {
    if (Test-Path -LiteralPath $tmp) { Remove-Item -LiteralPath $tmp -Force -ErrorAction SilentlyContinue }
    throw
}

Write-Host "Signed and verified: $OutSigPath ($($sigBytes.Length) bytes raw, $($sigB64.Length) chars base64)"
