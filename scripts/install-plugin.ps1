param(
    [switch]$Uninstall
)

$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
$pluginSrc = Join-Path $root 'plugin'
$pluginDst = Join-Path $env:USERPROFILE '.gemini\config\plugins\account-switcher'
$exePath = Join-Path $root 'Antigravity Switcher.exe'

if ($Uninstall) {
    if (Test-Path -LiteralPath $pluginDst) {
        Remove-Item -LiteralPath $pluginDst -Recurse -Force
        Write-Host "Removed plugin: $pluginDst"
    } else {
        Write-Host "Plugin is not installed."
    }
    exit 0
}

if (-not (Test-Path -LiteralPath $exePath)) {
    throw "Antigravity Switcher.exe پیدا نشد. ابتدا scripts/build.ps1 را اجرا کنید."
}

New-Item -ItemType Directory -Path $pluginDst -Force | Out-Null
New-Item -ItemType Directory -Path (Join-Path $pluginDst 'assets') -Force | Out-Null
New-Item -ItemType Directory -Path (Join-Path $pluginDst 'skills\account-switcher') -Force | Out-Null

Copy-Item -LiteralPath (Join-Path $pluginSrc 'plugin.json') -Destination (Join-Path $pluginDst 'plugin.json') -Force
Copy-Item -LiteralPath (Join-Path $pluginSrc 'mcp_server.js') -Destination (Join-Path $pluginDst 'mcp_server.js') -Force
Copy-Item -LiteralPath (Join-Path $pluginSrc 'assets\logo.svg') -Destination (Join-Path $pluginDst 'assets\logo.svg') -Force
Copy-Item -LiteralPath (Join-Path $pluginSrc 'skills\account-switcher\SKILL.md') -Destination (Join-Path $pluginDst 'skills\account-switcher\SKILL.md') -Force

$mcpServerPath = (Join-Path $pluginDst 'mcp_server.js').Replace('\', '/')
$mcpCfg = @{
    mcpServers = @{
        'account-switcher' = @{
            command = 'node'
            args = @($mcpServerPath)
        }
    }
} | ConvertTo-Json -Depth 5
[System.IO.File]::WriteAllText((Join-Path $pluginDst 'mcp_config.json'), $mcpCfg, (New-Object System.Text.UTF8Encoding($false)))

$launcherCfg = @{
    switcherExePath = $exePath
} | ConvertTo-Json -Depth 3
[System.IO.File]::WriteAllText((Join-Path $pluginDst 'launcher-config.json'), $launcherCfg, (New-Object System.Text.UTF8Encoding($false)))

Write-Host "Installed global plugin: $pluginDst"
Write-Host "Restart Antigravity (or open Plugins/Customizations) to enable Account Switcher."
