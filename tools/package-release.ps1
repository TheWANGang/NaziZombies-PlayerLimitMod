# Builds the plugin and assembles the GitHub release assets in dist\.
#
#   dist\NZMorePlayers-client-win-x64.zip     full Windows pack
#                                             (Linux players use this via Proton)
#   dist\NZMorePlayers-update-<version>.zip   plugin-only update
#   dist\SHA256SUMS.txt                       checksums for the above
#
# The native-Linux pack has been withdrawn - Linux players use the Windows
# pack under Proton.
#
# Usage:
#   powershell -ExecutionPolicy Bypass -File .\tools\package-release.ps1
#   powershell -ExecutionPolicy Bypass -File .\tools\package-release.ps1 -SkipBuild
#
# The version defaults to PluginVersion in plugin\MorePlayersPlugin.cs.

param(
    [string]$Version,
    [switch]$SkipBuild
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$dist = Join-Path $root "dist"

function Resolve-Dotnet {
    # Prefer the per-user .NET 6 install (BepInEx-era toolchain) when present;
    # a machine-wide dotnet may be an older SDK that cannot target net6.0.
    $candidates = @(
        (Join-Path $env:LOCALAPPDATA "Microsoft\dotnet\dotnet.exe"),
        (Join-Path $env:ProgramFiles "dotnet\dotnet.exe")
    )
    foreach ($c in $candidates) {
        if (Test-Path $c) { return $c }
    }
    $cmd = Get-Command dotnet -ErrorAction SilentlyContinue
    if ($cmd) { return $cmd.Source }
    throw "dotnet not found. Install the .NET 6 SDK."
}

function Resolve-Python {
    $cmd = Get-Command python -ErrorAction SilentlyContinue
    if (-not $cmd) { $cmd = Get-Command py -ErrorAction SilentlyContinue }
    if (-not $cmd) { throw "Python 3 not found." }
    return $cmd.Source
}

# --- version ---------------------------------------------------------------
$source = Join-Path $root "plugin\MorePlayersPlugin.cs"
if (-not $Version) {
    $m = Select-String -Path $source -Pattern 'PluginVersion\s*=\s*"([^"]+)"'
    if (-not $m) { throw "Could not read PluginVersion from $source" }
    $Version = $m.Matches[0].Groups[1].Value
}

$changelog = Get-Content (Join-Path $root "CHANGELOG.md") -Raw
if ($changelog -notmatch ("(?m)^## \[" + [regex]::Escape($Version) + "\]")) {
    Write-Warning "CHANGELOG.md has no '## [$Version]' section"
}

# --- build -----------------------------------------------------------------
if (-not $SkipBuild) {
    $dotnet = Resolve-Dotnet
    $env:DOTNET_ROOT = Split-Path -Parent $dotnet
    Write-Host "Building plugin v$Version ..."
    & $dotnet build (Join-Path $root "plugin\NZMorePlayers.csproj") -c Release --nologo
    if ($LASTEXITCODE -ne 0) { throw "dotnet build failed (exit $LASTEXITCODE)" }
}

$dll = Join-Path $root "plugin\bin\Release\NZMorePlayers.dll"
if (-not (Test-Path $dll)) {
    throw "Built plugin not found at $dll - run without -SkipBuild first."
}

# --- refresh the pack payloads ---------------------------------------------
$payloadDirs = @(
    "dist\BepInEx-win\BepInEx\plugins",
    "dist\update\BepInEx\plugins"
)
foreach ($rel in $payloadDirs) {
    $dir = Join-Path $root $rel
    if (-not (Test-Path $dir)) { throw "Missing pack directory: $dir" }
    Copy-Item $dll $dir -Force
}

# --- zips + checksums ------------------------------------------------------
$python = Resolve-Python
& $python (Join-Path $PSScriptRoot "build_zips.py") --version $Version
if ($LASTEXITCODE -ne 0) { throw "build_zips.py failed (exit $LASTEXITCODE)" }

Get-ChildItem $dist -Filter "NZMorePlayers-update-*.zip" |
    Where-Object { $_.Name -ne "NZMorePlayers-update-$Version.zip" } |
    ForEach-Object {
        Remove-Item $_.FullName -Force
        Write-Host "removed stale $($_.Name)"
    }

# Native-Linux assets were withdrawn - Linux players use the Windows pack
# through Proton. Drop any leftovers so they cannot be uploaded by mistake.
foreach ($obsolete in @("NZMorePlayers-client-linux-x64.zip", "hotfix-linux.zip")) {
    $p = Join-Path $dist $obsolete
    if (Test-Path $p) {
        Remove-Item $p -Force
        Write-Host "removed obsolete $obsolete"
    }
}

$hash = (Get-FileHash $dll -Algorithm SHA256).Hash.ToLower()
Write-Host ""
Write-Host ("Plugin v{0}: NZMorePlayers.dll {1} bytes, sha256 {2}" -f $Version, (Get-Item $dll).Length, $hash)
Write-Host "Release assets in dist\:"
Get-Content (Join-Path $dist "SHA256SUMS.txt") | ForEach-Object { Write-Host "  $_" }
Write-Host ""
Write-Host "Next: test, commit, then run tools\publish-release.ps1 -Version $Version"
