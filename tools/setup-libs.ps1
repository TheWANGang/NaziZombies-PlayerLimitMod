# Populates plugin/libs with the reference assemblies the plugin compiles
# against. They are generated from the game's IL2CPP metadata by BepInEx and
# are not redistributable, so they are gitignored.
#
# Prerequisite: the client pack is installed and the game has been launched at
# least once, so <GameDir>\BepInEx\interop exists.
#
# Usage:
#   powershell -ExecutionPolicy Bypass -File .\tools\setup-libs.ps1 `
#       -GameDir "C:\Program Files (x86)\Steam\steamapps\common\Nazi Zombies"

param(
    [string]$GameDir = "C:\Program Files (x86)\Steam\steamapps\common\Nazi Zombies"
)

$ErrorActionPreference = "Stop"

$root = Split-Path -Parent $PSScriptRoot
$libs = Join-Path $root "plugin\libs"
$interop = Join-Path $GameDir "BepInEx\interop"
$core = Join-Path $GameDir "BepInEx\core"

if (-not (Test-Path $interop)) {
    Write-Error "Interop assemblies not found at $interop. Launch the modded game once so BepInEx generates them."
    exit 1
}
if (-not (Test-Path $core)) {
    Write-Error "BepInEx core not found at $core. Install the client pack first."
    exit 1
}

New-Item -ItemType Directory -Force -Path $libs | Out-Null

# Game-generated proxies (Assembly-CSharp, UnityEngine.*, Photon*, Steamworks,
# Il2Cppmscorlib, Il2CppSystem, ...).
Copy-Item (Join-Path $interop "*.dll") $libs -Force

# BepInEx / Harmony / Il2CppInterop reference assemblies.
$coreDlls = @(
    "BepInEx.Core.dll",
    "BepInEx.Unity.IL2CPP.dll",
    "0Harmony.dll",
    "Il2CppInterop.Common.dll",
    "Il2CppInterop.Runtime.dll",
    "Il2CppInterop.HarmonySupport.dll"
)
foreach ($name in $coreDlls) {
    $src = Join-Path $core $name
    if (Test-Path $src) {
        Copy-Item $src $libs -Force
    } else {
        Write-Warning "missing $name in $core"
    }
}

$count = (Get-ChildItem $libs -Filter *.dll).Count
Write-Host "Populated $libs with $count reference assemblies."
Write-Host "Next: dotnet build .\plugin\NZMorePlayers.csproj -c Release"
