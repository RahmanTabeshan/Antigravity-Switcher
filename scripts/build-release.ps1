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

# Portable binary
$builtExe = Join-Path $root 'Antigravity Switcher.exe'
$portableExe = Join-Path $releaseDir "Antigravity-Switcher-Portable-$Version.exe"
Copy-Item -LiteralPath $builtExe -Destination $portableExe -Force
Write-Host "Portable: $portableExe ($((Get-Item -LiteralPath $portableExe).Length) bytes)"

# Locate Inno Setup compiler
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
$sumsPath = Join-Path $releaseDir 'SHA256SUMS.txt'
$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
[System.IO.File]::WriteAllLines($sumsPath, [string[]]$checksumLines, $utf8NoBom)

# Verify the written checksum file (guards against zeroed/partial writes on some hosts)
$writtenLines = [System.IO.File]::ReadAllLines($sumsPath, $utf8NoBom)
if ($writtenLines.Count -ne $checksumLines.Count -or (($writtenLines -join "`n") -ne ($checksumLines -join "`n"))) {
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
