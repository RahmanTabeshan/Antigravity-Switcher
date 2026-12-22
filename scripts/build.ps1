param(
    [string]$Version = ""
)

$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
$srcDir = Join-Path $root 'src'
$outExe = Join-Path $root 'Antigravity Switcher.exe'
$versionFile = Join-Path $root 'VERSION'
$assemblyInfoPath = Join-Path $srcDir 'AssemblyInfo.cs'

if ([string]::IsNullOrWhiteSpace($Version)) {
    if (Test-Path -LiteralPath $versionFile) {
        $Version = (Get-Content -LiteralPath $versionFile -Raw -Encoding UTF8).Trim()
    } else {
        $Version = '1.0.0'
    }
}

if ($Version -notmatch '^\d+\.\d+\.\d+$') {
    throw "فرمت نسخه نامعتبر است: '$Version' (باید مانند 1.2.0 باشد)."
}

$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
[System.IO.File]::WriteAllText($versionFile, $Version, $utf8NoBom)

$assemblyVersion = "$Version.0"
$assemblyInfoContent = @"
using System.Reflection;

[assembly: AssemblyTitle("Antigravity Switcher")]
[assembly: AssemblyDescription("Native Windows Account Switcher for Antigravity")]
[assembly: AssemblyProduct("Antigravity Switcher")]
[assembly: AssemblyVersion("$assemblyVersion")]
[assembly: AssemblyFileVersion("$assemblyVersion")]
[assembly: AssemblyInformationalVersion("$Version")]
"@
[System.IO.File]::WriteAllText($assemblyInfoPath, $assemblyInfoContent, $utf8NoBom)

# Keep plugin and installer default versions synchronized with VERSION
$pluginJsonPath = Join-Path $root 'plugin\plugin.json'
if (Test-Path -LiteralPath $pluginJsonPath) {
    $pluginJson = [System.IO.File]::ReadAllText($pluginJsonPath, $utf8NoBom)
    $updatedPluginJson = [System.Text.RegularExpressions.Regex]::Replace(
        $pluginJson,
        '("version"\s*:\s*")[^"]+(")',
        "`${1}$Version`${2}"
    )
    if ($updatedPluginJson -ne $pluginJson) {
        [System.IO.File]::WriteAllText($pluginJsonPath, $updatedPluginJson, $utf8NoBom)
    }
}

$mcpServerPath = Join-Path $root 'plugin\mcp_server.js'
if (Test-Path -LiteralPath $mcpServerPath) {
    $mcpJs = [System.IO.File]::ReadAllText($mcpServerPath, $utf8NoBom)
    $updatedMcpJs = [System.Text.RegularExpressions.Regex]::Replace(
        $mcpJs,
        "(const SERVER_INFO = \{[^}]*version:\s*')[^']+(')",
        "`${1}$Version`${2}"
    )
    $updatedMcpJs = [System.Text.RegularExpressions.Regex]::Replace(
        $updatedMcpJs,
        "(appInfo:\s*\{[^}]*version:\s*')(?!\$\{)[^']+(')",
        "`${1}$Version`${2}"
    )
    if ($updatedMcpJs -ne $mcpJs) {
        [System.IO.File]::WriteAllText($mcpServerPath, $updatedMcpJs, $utf8NoBom)
    }
}

$issPath = Join-Path $root 'installer\AntigravitySwitcher.iss'
if (Test-Path -LiteralPath $issPath) {
    $issText = [System.IO.File]::ReadAllText($issPath, $utf8NoBom)
    $updatedIss = [System.Text.RegularExpressions.Regex]::Replace(
        $issText,
        '(#define MyAppVersion ")[^"]+(")',
        "`${1}$Version`${2}"
    )
    if ($updatedIss -ne $issText) {
        [System.IO.File]::WriteAllText($issPath, $updatedIss, $utf8NoBom)
    }
}

$cscCandidates = @(
    "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe",
    "$env:WINDIR\Microsoft.NET\Framework\v4.0.30319\csc.exe"
)
$csc = $cscCandidates | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
if (-not $csc) {
    throw "csc.exe (.NET Framework 4.0.30319) پیدا نشد."
}

$sources = Get-ChildItem -LiteralPath $srcDir -Filter '*.cs' | Sort-Object Name | ForEach-Object { $_.FullName }
if (-not $sources -or $sources.Count -eq 0) {
    throw "هیچ فایل .cs در پوشه src پیدا نشد."
}

Write-Host "Compiler: $csc"
Write-Host "Building: $outExe"

$fontDir = Join-Path $root 'fonts\Vazirmatn'
$fontResources = @()
foreach ($fontFile in @('Vazirmatn-Regular.ttf', 'Vazirmatn-Medium.ttf', 'Vazirmatn-SemiBold.ttf', 'Vazirmatn-Bold.ttf')) {
    $fp = Join-Path $fontDir $fontFile
    if (-not (Test-Path -LiteralPath $fp)) {
        throw "Required font resource missing: $fp"
    }
    $fontResources += "/resource:$fp,$fontFile"
}

$assetsDir = Join-Path $root 'assets'
$icoPath = Join-Path $assetsDir 'app.ico'
$iconPreview = Join-Path $assetsDir 'app-icon-preview.png'
$extraArgs = @()
if (-not (Test-Path -LiteralPath $icoPath)) {
    throw "Required icon file missing: $icoPath"
}
$extraArgs += "/win32icon:$icoPath"
if (-not (Test-Path -LiteralPath $iconPreview)) {
    throw "Required preview icon missing: $iconPreview"
}
$extraArgs += "/resource:$iconPreview,app-icon-preview.png"

$pluginDir = Join-Path $root 'plugin'
$pluginResources = @()
$pluginMap = @(
    @('plugin.json', 'plugin.plugin.json'),
    @('assets\logo.svg', 'plugin.logo.svg'),
    @('mcp_server.js', 'plugin.mcp_server.js'),
    @('skills\account-switcher\SKILL.md', 'plugin.SKILL.md')
)
foreach ($pair in $pluginMap) {
    $pp = Join-Path $pluginDir $pair[0]
    if (-not (Test-Path -LiteralPath $pp)) {
        throw "Required embedded plugin resource missing: $pp"
    }
    $pluginResources += "/resource:$pp,$($pair[1])"
}

$cscArgs = @(
    '/nologo',
    '/target:winexe',
    '/optimize+',
    '/platform:anycpu',
    '/utf8output',
    "/out:$outExe",
    '/reference:System.dll',
    '/reference:System.Core.dll',
    '/reference:System.Drawing.dll',
    '/reference:System.Windows.Forms.dll',
    '/reference:System.Web.Extensions.dll',
    '/reference:System.Security.dll'
) + $extraArgs + $fontResources + $pluginResources + $sources

& $csc @cscArgs
if ($LASTEXITCODE -ne 0) {
    throw "کامپایل با خطا متوقف شد (کد خروج: $LASTEXITCODE)."
}

$info = Get-Item -LiteralPath $outExe
Write-Host "SUCCESS: $($info.FullName) ($($info.Length) bytes)"
