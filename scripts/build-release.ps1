param(
    [string]$Version = "",
    [switch]$Sign
)

$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
$versionFile = Join-Path $root 'VERSION'
$releaseDir = Join-Path $root 'release'
$issFile = Join-Path $root 'installer\AntigravitySwitcher.iss'

if ([string]::IsNullOrWhiteSpace($Version)) {
    if (Test-Path -LiteralPath $versionFile) {
        $Version = (Get-Content -LiteralPath $versionFile -Raw -Encoding UTF8).Trim()
    } else {
        throw "VERSION file not found."
    }
}

Write-Host "=== 1. Building Antigravity Switcher v$Version ==="
$global:LASTEXITCODE = 0
& (Join-Path $PSScriptRoot 'build.ps1') -Version $Version
if ($LASTEXITCODE -ne 0) { throw "Build failed." }

New-Item -ItemType Directory -Path $releaseDir -Force | Out-Null

# Remove stale installer/checksums/signature BEFORE replacing release binaries so a failed rebuild never leaves mismatched metadata
$sumsPath = Join-Path $releaseDir 'SHA256SUMS.txt'
$sigPath = $sumsPath + '.sig'
$setupExe = Join-Path $releaseDir "Antigravity-Switcher-Setup-$Version.exe"
if (Test-Path -LiteralPath $sigPath) { Remove-Item -LiteralPath $sigPath -Force }
if (Test-Path -LiteralPath $sumsPath) { Remove-Item -LiteralPath $sumsPath -Force }
if (Test-Path -LiteralPath $setupExe) { Remove-Item -LiteralPath $setupExe -Force }

# Portable binary
$builtExe = Join-Path $root 'Antigravity Switcher.exe'
$portableExe = Join-Path $releaseDir "Antigravity-Switcher-Portable-$Version.exe"
Copy-Item -LiteralPath $builtExe -Destination $portableExe -Force
Write-Host "Portable: $portableExe ($((Get-Item -LiteralPath $portableExe).Length) bytes)"

function Get-InnoSetupVersion([string]$IsccPath) {
    $psi = New-Object System.Diagnostics.ProcessStartInfo
    $psi.FileName = $IsccPath
    $psi.Arguments = '/O- -'
    $psi.UseShellExecute = $false
    $psi.RedirectStandardInput = $true
    $psi.RedirectStandardOutput = $true
    $psi.RedirectStandardError = $true
    $psi.CreateNoWindow = $true
    $p = [System.Diagnostics.Process]::Start($psi)
    try {
        $p.StandardInput.WriteLine('#pragma message "ISVER=" + Str(VER)')
        $p.StandardInput.Close()
        $out = $p.StandardOutput.ReadToEnd() + "`n" + $p.StandardError.ReadToEnd()
        $p.WaitForExit(10000) | Out-Null
        if ($out -match 'ISVER=(\d+)') {
            $v = [int64]$Matches[1]
            $maj = ($v -shr 24) -band 0xFF
            $min = ($v -shr 16) -band 0xFF
            return [version]"$maj.$min"
        }
        if ($out -match 'Inno Setup\s+(\d+\.\d+)') {
            return [version]$Matches[1]
        }
    } finally {
        $p.Dispose()
    }
    return $null
}

# Locate Inno Setup compiler (>= 6.3 required for x64compatible)
$isccCandidates = @(
    (Get-Command 'iscc' -ErrorAction SilentlyContinue | Select-Object -ExpandProperty Source -ErrorAction SilentlyContinue),
    "${env:LOCALAPPDATA}\Programs\Inno Setup 6\ISCC.exe",
    "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
    "${env:ProgramFiles}\Inno Setup 6\ISCC.exe"
) | Where-Object { $_ -and (Test-Path -LiteralPath $_) }

$iscc = $isccCandidates | Select-Object -First 1
if (-not $iscc) {
    throw "Inno Setup (ISCC.exe) not found. Install it with: winget install JRSoftware.InnoSetup"
}
$parsedIscc = Get-InnoSetupVersion $iscc
if ($null -ne $parsedIscc -and $parsedIscc -lt [version]'6.3') {
    throw "Inno Setup $parsedIscc is older than 6.3 (required for x64compatible)."
}

Write-Host "=== 2. Building Windows Installer with Inno Setup ==="
Write-Host "ISCC: $iscc"
& $iscc "/DMyAppVersion=$Version" $issFile
if ($LASTEXITCODE -ne 0) { throw "Inno Setup compilation failed (exit $LASTEXITCODE)." }

$setupExe = Join-Path $releaseDir "Antigravity-Switcher-Setup-$Version.exe"
if (-not (Test-Path -LiteralPath $setupExe)) {
    throw "Expected installer not found: $setupExe"
}
Write-Host "Installer: $setupExe ($((Get-Item -LiteralPath $setupExe).Length) bytes)"

# SHA-256 checksums
Write-Host "=== 3. Generating SHA256SUMS.txt ==="
$checksumLines = @()
foreach ($f in @($setupExe, $portableExe)) {
    $hash = (Get-FileHash -LiteralPath $f -Algorithm SHA256).Hash.ToLowerInvariant()
    $name = Split-Path -Leaf $f
    $checksumLines += "$hash  $name"
}
$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
$expectedContent = ($checksumLines -join "`n") + "`n"
[System.IO.File]::WriteAllText($sumsPath, $expectedContent, $utf8NoBom)

# Verify the written checksum file (guards against zeroed/partial writes on some hosts)
$writtenContent = [System.IO.File]::ReadAllText($sumsPath, $utf8NoBom)
if ($writtenContent -ne $expectedContent) {
    throw "SHA256SUMS.txt verification failed after writing: content does not match computed hashes."
}
Get-Content -LiteralPath $sumsPath | ForEach-Object { Write-Host "  $_" }

if ($Sign) {
    Write-Host "=== 4. Signing SHA256SUMS.txt ==="
    & (Join-Path $PSScriptRoot 'sign-release.ps1') -ChecksumsPath $sumsPath
    if ($LASTEXITCODE -ne 0) { throw "Release signing failed." }
} else {
    Write-Host "NOTE: SHA256SUMS.txt is unsigned. Run scripts/sign-release.ps1 (or pass -Sign) before publishing a GitHub Release."
}

Write-Host "SUCCESS: Release artifacts ready in $releaseDir"
