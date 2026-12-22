param(
    [string]$KeyPath = "",
    [string]$PublicKeyOutPath = "",
    [switch]$Force
)

$ErrorActionPreference = 'Stop'

if ([string]::IsNullOrWhiteSpace($KeyPath)) {
    if ([string]::IsNullOrWhiteSpace($env:USERPROFILE)) {
        throw "USERPROFILE environment variable is unavailable; specify -KeyPath explicitly."
    }
    $KeyPath = Join-Path $env:USERPROFILE '.antigravity-switcher-signing\release-signing-private.xml'
}
$KeyPath = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($KeyPath)
$keyDir = Split-Path -Parent $KeyPath
if ([string]::IsNullOrWhiteSpace($keyDir)) {
    throw "Could not determine parent directory for KeyPath: $KeyPath"
}

function Assert-NoReparsePointInAncestors {
    param([string]$TargetPath, [string]$Label)
    $cur = [System.IO.Path]::GetFullPath($TargetPath).TrimEnd('\', '/')
    $root = ([System.IO.Path]::GetPathRoot($cur)).TrimEnd('\', '/')
    while (-not [string]::IsNullOrEmpty($cur) -and ($cur -ine $root)) {
        if (Test-Path -LiteralPath $cur) {
            $item = Get-Item -LiteralPath $cur -Force
            if (($item.Attributes -band [System.IO.FileAttributes]::ReparsePoint) -ne 0) {
                throw "Refusing to use symbolic link or reparse point for ${Label}: $cur"
            }
        }
        $parent = [System.IO.Path]::GetDirectoryName($cur)
        if ([string]::IsNullOrEmpty($parent) -or ($parent -ieq $cur)) { break }
        $cur = $parent.TrimEnd('\', '/')
    }
}

Assert-NoReparsePointInAncestors -TargetPath $KeyPath -Label 'signing key'
if (Test-Path -LiteralPath $KeyPath) {
    if (-not $Force) {
        throw "Signing key already exists at '$KeyPath'. Refusing to overwrite (use -Force only if rotating keys)."
    }
}

if (-not [string]::IsNullOrWhiteSpace($PublicKeyOutPath)) {
    $PublicKeyOutPath = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($PublicKeyOutPath)
    Assert-NoReparsePointInAncestors -TargetPath $PublicKeyOutPath -Label 'public key output'
    $pubDir = Split-Path -Parent $PublicKeyOutPath
    if (-not [string]::IsNullOrWhiteSpace($pubDir) -and -not (Test-Path -LiteralPath $pubDir)) {
        New-Item -ItemType Directory -Path $pubDir -Force | Out-Null
    }
}

$createdNewDir = $false
if (-not (Test-Path -LiteralPath $keyDir)) {
    New-Item -ItemType Directory -Path $keyDir -Force | Out-Null
    $createdNewDir = $true
}

function New-RestrictedFileSecurity {
    $acl = New-Object System.Security.AccessControl.FileSecurity
    $acl.SetAccessRuleProtection($true, $false)
    $me = [System.Security.Principal.WindowsIdentity]::GetCurrent().User
    $system = New-Object System.Security.Principal.SecurityIdentifier('S-1-5-18')
    $admins = New-Object System.Security.Principal.SecurityIdentifier('S-1-5-32-544')
    foreach ($sid in @($me, $system, $admins)) {
        $rule = New-Object System.Security.AccessControl.FileSystemAccessRule($sid, 'FullControl', 'Allow')
        $acl.AddAccessRule($rule)
    }
    return $acl
}

function Write-RestrictedUtf8File {
    param([string]$TargetPath, [string]$Content)
    $sec = New-RestrictedFileSecurity
    $bytes = $null
    $fs = $null
    try {
        $bytes = (New-Object System.Text.UTF8Encoding($false)).GetBytes($Content)
        $fs = New-Object System.IO.FileStream(
            $TargetPath,
            [System.IO.FileMode]::CreateNew,
            [System.Security.AccessControl.FileSystemRights]::Write,
            [System.IO.FileShare]::None,
            4096,
            [System.IO.FileOptions]::None,
            $sec
        )
        $fs.Write($bytes, 0, $bytes.Length)
        $fs.Flush($true)
    } finally {
        if ($null -ne $fs) { try { $fs.Dispose() } catch {} }
        if ($null -ne $bytes) { [System.Array]::Clear($bytes, 0, $bytes.Length) }
    }
}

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
        [System.IO.Directory]::SetAccessControl($TargetPath, $acl)
    } else {
        foreach ($sid in @($me, $system, $admins)) {
            $rule = New-Object System.Security.AccessControl.FileSystemAccessRule($sid, 'FullControl', 'Allow')
            $acl.AddAccessRule($rule)
        }
        [System.IO.File]::SetAccessControl($TargetPath, $acl)
    }
}

# Only replace directory DACL when WE created a brand-new dedicated folder (never strip ACLs off Desktop/shared dirs!)
if ($createdNewDir) {
    Set-RestrictedAcl -TargetPath $keyDir -IsDirectory $true
}

$csp = New-Object System.Security.Cryptography.CspParameters(24) # PROV_RSA_AES (supports RSA-3072 + SHA-256 on .NET 4.0)
$csp.KeyNumber = 1
$csp.Flags = [System.Security.Cryptography.CspProviderFlags]::CreateEphemeralKey -bor [System.Security.Cryptography.CspProviderFlags]::NoPrompt
$rsa = $null
$privXml = $null
$tmp = $KeyPath + '.' + [Guid]::NewGuid().ToString('N') + '.tmp'
$moved = $false
try {
    $rsa = New-Object System.Security.Cryptography.RSACryptoServiceProvider(3072, $csp)
    $rsa.PersistKeyInCsp = $false
    $privXml = $rsa.ToXmlString($true)
    $pubXml = $rsa.ToXmlString($false)

    $utf8NoBom = New-Object System.Text.UTF8Encoding($false)
    Write-RestrictedUtf8File -TargetPath $tmp -Content $privXml

    if ($Force -and (Test-Path -LiteralPath $KeyPath)) {
        $bak = $KeyPath + '.bak.' + (Get-Date -Format 'yyyyMMdd-HHmmss-fff') + '-' + ([Guid]::NewGuid().ToString('N').Substring(0, 8))
        $bakWritten = $false
        $oldContent = [System.IO.File]::ReadAllText($KeyPath, $utf8NoBom)
        try {
            Write-RestrictedUtf8File -TargetPath $bak -Content $oldContent
            $bakWritten = $true
        } finally {
            $oldContent = $null
            if (-not $bakWritten -and (Test-Path -LiteralPath $bak)) {
                Remove-Item -LiteralPath $bak -Force -ErrorAction SilentlyContinue
            }
        }
        Write-Host "Backed up previous signing key to: $bak"
    }

    Move-Item -LiteralPath $tmp -Destination $KeyPath -Force
    $moved = $true
    Set-RestrictedAcl -TargetPath $KeyPath -IsDirectory $false

    Write-Host "Private key saved (keep OFFLINE & backed up, NEVER commit): $KeyPath"
    Write-Host "PUBLIC_KEY_XML:"
    Write-Output $pubXml

    if (-not [string]::IsNullOrWhiteSpace($PublicKeyOutPath)) {
        $pubTmp = $PublicKeyOutPath + '.' + [Guid]::NewGuid().ToString('N') + '.tmp'
        $pubMoved = $false
        try {
            [System.IO.File]::WriteAllText($pubTmp, $pubXml + "`n", $utf8NoBom)
            Move-Item -LiteralPath $pubTmp -Destination $PublicKeyOutPath -Force
            $pubMoved = $true
        } finally {
            if (-not $pubMoved -and (Test-Path -LiteralPath $pubTmp)) {
                Remove-Item -LiteralPath $pubTmp -Force -ErrorAction SilentlyContinue
            }
        }
    }
} finally {
    $privXml = $null
    if (-not $moved -and (Test-Path -LiteralPath $tmp)) {
        Remove-Item -LiteralPath $tmp -Force -ErrorAction SilentlyContinue
    }
    if ($null -ne $rsa) {
        $rsa.Dispose()
    }
}
