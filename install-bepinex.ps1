# Installs the BepInEx client mod (Phase 2) into the local Nazi Zombies install.
# Run this AFTER closing the game. Everything it copies is additive; to
# uninstall, delete winhttp.dll, doorstop_config.ini, .doorstop_version,
# the BepInEx folder and the dotnet folder from the game directory.
#
# Usage:  powershell -ExecutionPolicy Bypass -File .\install-bepinex.ps1 [-GameDir "C:\path\to\Nazi Zombies"]

param(
    [string]$GameDir = "C:\Program Files (x86)\Steam\steamapps\common\Nazi Zombies"
)

$ErrorActionPreference = "Stop"
$dist = Join-Path $PSScriptRoot "dist\BepInEx-win"

if (-not (Test-Path $GameDir)) {
    Write-Error "Game directory not found: $GameDir. Pass -GameDir."
    exit 1
}

if (Test-Path (Join-Path $GameDir "winhttp.dll")) {
    Write-Host "BepInEx appears to already be installed at $GameDir (winhttp.dll exists)."
    Write-Host "Re-copying anyway (files are overwritten)."
}

Write-Host "Installing BepInEx + NZMorePlayers plugin to: $GameDir"
Write-Host ""

# The game must not be running (Windows locks loaded modules)
$proc = Get-Process | Where-Object { $_.Name -eq "Nazi Zombies" } -ErrorAction SilentlyContinue
if ($proc) {
    Write-Error "The game is running - close it first."
    exit 1
}

Copy-Item -Path (Join-Path $dist "*") -Destination $GameDir -Recurse -Force

Write-Host "Done. Files copied:"
Get-ChildItem $GameDir -Filter "*.dll" | Where-Object { $_.Name -in @("winhttp.dll") } | ForEach-Object { Write-Host "  $($_.Name)" }
Write-Host "  BepInEx\ (core, plugins\NZMorePlayers.dll, config)"
Write-Host "  dotnet\ (BepInEx runtime)"
Write-Host ""
Write-Host "Notes:"
Write-Host " - First launch after installing will take longer: BepInEx generates"
Write-Host "   its interop assemblies once (BepInEx\interop)."
Write-Host " - Config: BepInEx\config\nz.moreplayers.cfg (TotalSlots, default 8)."
Write-Host " - Log: BepInEx\LogOutput.log"
Write-Host " - Every player in a >4 player game must install this."
