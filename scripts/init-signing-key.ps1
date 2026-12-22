param(
    [string]$KeyPath = "",
    [string]$PublicKeyOutPath = "",
    [switch]$Force
)

$ErrorActionPreference = 'Stop'

if ([string]::IsNullOrWhiteSpace($KeyPath)) {
    $KeyPath = Join-Path $env:USERPROFILE '.antigravity-switcher-signing\release-signing-private.xml'
}
$keyDir = Split-Path -Parent $KeyPath

if ((Test-Path -LiteralPath $KeyPath) -and -not $Force) {
    throw "Signing key already exists at '$KeyPath'. Refusing to overwrite (use -Force only if rotating keys)."
}

New-Item -ItemType Directory -Path $keyDir -Force | Out-Null

function Set-RestrictedAcl {
    param([string]$TargetPath, [bool]$IsDirectory)
    $acl = if ($IsDirectory) {
        New-Object System.Security.AccessControl.DirectorySecurity
    } else {
        New-Object System.Security.AccessControl.FileSecurity
    }
    $acl.SetAccessRuleProtection($true, $false)
    $me = [System.Security.Principal.WindowsIdentity]::GetCurrent().User
    $system = New-Object System.Security.Principal.SecurityIdentifier('S-1-5-18')
    $admins = New-Object System.Security.Principal.SecurityIdentifier('S-1-5-32-544')

    if ($IsDirectory) {
        $inherit = [System.Security.AccessControl.InheritanceFlags]'ContainerInherit,ObjectInherit'
        $prop = [System.Security.AccessControl.PropagationFlags]::None
        foreach ($sid in @($me, $system, $admins)) {
            $rule = New-Object System.Security.AccessControl.FileSystemAccessRule($sid, 'FullControl', $inherit, $prop, 'Allow')
            $acl.AddAccessRule($rule)
        }
    } else {
        foreach ($sid in @($me, $system, $admins)) {
            $rule = New-Object System.Security.AccessControl.FileSystemAccessRule($sid, 'FullControl', 'Allow')
            $acl.AddAccessRule($rule)
        }
    }
    if ($IsDirectory) {
        [System.IO.Directory]::SetAccessControl($TargetPath, $acl)
    } else {
        [System.IO.File]::SetAccessControl($TargetPath, $acl)
    }
}

Set-RestrictedAcl -TargetPath $keyDir -IsDirectory $true

$csp = New-Object System.Security.Cryptography.CspParameters(24) # PROV_RSA_AES (supports RSA-3072 + SHA-256 on .NET 4.0)
$csp.KeyNumber = 1
$rsa = New-Object System.Security.Cryptography.RSACryptoServiceProvider(3072, $csp)
try {
    $rsa.PersistKeyInCsp = $false
    $privXml = $rsa.ToXmlString($true)
    $pubXml = $rsa.ToXmlString($false)

    $utf8NoBom = New-Object System.Text.UTF8Encoding($false)
    $tmp = $KeyPath + '.' + [Guid]::NewGuid().ToString('N') + '.tmp'
    try {
        [System.IO.File]::WriteAllText($tmp, $privXml, $utf8NoBom)
        Set-RestrictedAcl -TargetPath $tmp -IsDirectory $false
        Move-Item -LiteralPath $tmp -Destination $KeyPath -Force
        Set-RestrictedAcl -TargetPath $KeyPath -IsDirectory $false
    } catch {
        if (Test-Path -LiteralPath $tmp) { Remove-Item -LiteralPath $tmp -Force -ErrorAction SilentlyContinue }
        throw
    } finally {
        $privXml = $null
    }

    if (-not [string]::IsNullOrWhiteSpace($PublicKeyOutPath)) {
        [System.IO.File]::WriteAllText($PublicKeyOutPath, $pubXml + "`n", $utf8NoBom)
    }

    Write-Host "Private key saved (keep OFFLINE & backed up, NEVER commit): $KeyPath"
    Write-Host "PUBLIC_KEY_XML:"
    Write-Output $pubXml
} finally {
    $rsa.Clear()
    $rsa.Dispose()
}
