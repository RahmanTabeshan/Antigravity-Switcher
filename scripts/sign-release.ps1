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
    } elseif (-not [string]::IsNullOrWhiteSpace($env:USERPROFILE)) {
        $KeyPath = Join-Path $env:USERPROFILE '.antigravity-switcher-signing\release-signing-private.xml'
    } else {
        throw "USERPROFILE is unavailable; specify -KeyPath or AGY_SIGNING_KEY_PATH."
    }
}
if ([string]::IsNullOrWhiteSpace($OutSigPath)) {
    $OutSigPath = $ChecksumsPath + '.sig'
}

$ChecksumsPath = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($ChecksumsPath)
$KeyPath = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($KeyPath)
$OutSigPath = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutSigPath)

function Assert-NoReparsePointInAncestors {
    param([string]$TargetPath, [string]$Label)
    $cur = [System.IO.Path]::GetFullPath($TargetPath).TrimEnd('\', '/')
    $root = ([System.IO.Path]::GetPathRoot($cur)).TrimEnd('\', '/')
    while (-not [string]::IsNullOrEmpty($cur) -and ($cur -ine $root)) {
        if (Test-Path -LiteralPath $cur) {
            $item = Get-Item -LiteralPath $cur -Force
            if (($item.Attributes -band [System.IO.FileAttributes]::ReparsePoint) -ne 0) {
                throw "Refusing to access symbolic link or reparse point for ${Label}: $cur"
            }
        }
        $parent = [System.IO.Path]::GetDirectoryName($cur)
        if ([string]::IsNullOrEmpty($parent) -or ($parent -ieq $cur)) { break }
        $cur = $parent.TrimEnd('\', '/')
    }
}

Assert-NoReparsePointInAncestors -TargetPath $KeyPath -Label 'private signing key'
Assert-NoReparsePointInAncestors -TargetPath $ChecksumsPath -Label 'checksums file'
Assert-NoReparsePointInAncestors -TargetPath $OutSigPath -Label 'signature output'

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
if ($rawBytes.Length -ge 3 -and $rawBytes[0] -eq 0xEF -and $rawBytes[1] -eq 0xBB -and $rawBytes[2] -eq 0xBF) {
    throw "Checksums file must not contain a UTF-8 BOM: $ChecksumsPath"
}

$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
$privXml = [System.IO.File]::ReadAllText($KeyPath, $utf8NoBom)
$sha256Oid = [System.Security.Cryptography.CryptoConfig]::MapNameToOID('SHA256')

$cspSign = New-Object System.Security.Cryptography.CspParameters(24) # PROV_RSA_AES
$cspSign.Flags = [System.Security.Cryptography.CspProviderFlags]::CreateEphemeralKey -bor [System.Security.Cryptography.CspProviderFlags]::NoPrompt
$rsaSign = $null
try {
    $rsaSign = New-Object System.Security.Cryptography.RSACryptoServiceProvider($cspSign)
    $rsaSign.PersistKeyInCsp = $false
    $rsaSign.FromXmlString($privXml)
    if ($rsaSign.PublicOnly) {
        throw "Key file contains only a public key, not a private signing key."
    }
    if ($rsaSign.KeySize -ne 3072) {
        throw "Signing key size must be 3072 bits (got $($rsaSign.KeySize))."
    }
    $sigBytes = $rsaSign.SignData($rawBytes, $sha256Oid)
} finally {
    $privXml = $null
    if ($null -ne $rsaSign) {
        $rsaSign.Dispose()
    }
}

$sigB64 = [Convert]::ToBase64String($sigBytes)

# Self-verify against the exact public key constant pinned in src/UpdateChecker.cs
$updaterPath = Join-Path $root 'src\UpdateChecker.cs'
if (-not (Test-Path -LiteralPath $updaterPath)) {
    throw "UpdateChecker.cs not found: $updaterPath"
}
$updaterSrc = [System.IO.File]::ReadAllText($updaterPath, $utf8NoBom)
$m = [regex]::Match(
    $updaterSrc,
    '(?m)^\s*internal\s+const\s+string\s+PinnedReleasePublicKeyXml\s*=\s*"((?:\\.|[^"\\])*)"'
)
if (-not $m.Success) {
    throw "Could not locate PinnedReleasePublicKeyXml constant in src/UpdateChecker.cs."
}
$pinnedPubXml = $m.Groups[1].Value.Replace('\"', '"').Replace('\\', '\')

$cspVerify = New-Object System.Security.Cryptography.CspParameters(24)
$cspVerify.Flags = [System.Security.Cryptography.CspProviderFlags]::CreateEphemeralKey -bor [System.Security.Cryptography.CspProviderFlags]::NoPrompt
$rsaVerify = $null
try {
    $rsaVerify = New-Object System.Security.Cryptography.RSACryptoServiceProvider($cspVerify)
    $rsaVerify.PersistKeyInCsp = $false
    $rsaVerify.FromXmlString($pinnedPubXml)
    if (-not $rsaVerify.PublicOnly) {
        throw "PinnedReleasePublicKeyXml must be a public-only RSA key!"
    }
    if ($rsaVerify.KeySize -ne 3072) {
        throw "PinnedReleasePublicKeyXml must be 3072 bits (got $($rsaVerify.KeySize))."
    }
    if (-not $rsaVerify.VerifyData($rawBytes, $sha256Oid, $sigBytes)) {
        throw "Signature verification FAILED against PinnedReleasePublicKeyXml in src/UpdateChecker.cs. Check that you are using the matching private key."
    }
} finally {
    if ($null -ne $rsaVerify) {
        $rsaVerify.Dispose()
    }
}

$outDir = Split-Path -Parent $OutSigPath
if (-not [string]::IsNullOrWhiteSpace($outDir) -and -not (Test-Path -LiteralPath $outDir)) {
    New-Item -ItemType Directory -Path $outDir -Force | Out-Null
}

$tmp = $OutSigPath + '.' + [Guid]::NewGuid().ToString('N') + '.tmp'
$moved = $false
try {
    [System.IO.File]::WriteAllText($tmp, $sigB64 + "`n", $utf8NoBom)
    Move-Item -LiteralPath $tmp -Destination $OutSigPath -Force
    $moved = $true
} finally {
    if (-not $moved -and (Test-Path -LiteralPath $tmp)) {
        Remove-Item -LiteralPath $tmp -Force -ErrorAction SilentlyContinue
    }
}

Write-Host "Signed and verified: $OutSigPath ($($sigBytes.Length) bytes raw, $($sigB64.Length) chars base64)"
