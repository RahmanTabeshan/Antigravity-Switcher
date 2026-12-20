param(
    [switch]$Uninstall
)

$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
$exePath = Join-Path $root 'Antigravity Switcher.exe'

if (-not (Test-Path -LiteralPath $exePath)) {
    throw "Antigravity Switcher.exe پیدا نشد. ابتدا scripts/build.ps1 را اجرا کنید."
}

$flag = if ($Uninstall) { '--uninstall-plugin' } else { '--install-plugin' }
$output = (& $exePath $flag | Out-String).Trim()
if ($LASTEXITCODE -ne 0) {
    throw "Plugin operation failed ($flag, exit $LASTEXITCODE): $output"
}

if ($Uninstall) {
    Write-Host "Removed global plugin (account-switcher)."
} else {
    Write-Host "Installed global plugin: $output"
    Write-Host "Restart Antigravity (or open Plugins/Customizations) to enable Account Switcher."
}
