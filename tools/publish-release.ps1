# Publishes the assets built by package-release.ps1 as a GitHub release.
#
# Requires the GitHub CLI:  winget install --id GitHub.cli  ;  gh auth login
# The repository must already exist on GitHub and be configured as "origin".
#
# Usage:
#   powershell -ExecutionPolicy Bypass -File .\tools\publish-release.ps1 -Version 1.2.2
#   powershell -ExecutionPolicy Bypass -File .\tools\publish-release.ps1 -Version 1.2.2 -Repo owner/name -Draft

param(
    [string]$Version,
    [string]$Repo,
    [switch]$Draft
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$dist = Join-Path $root "dist"

if (-not $Version) {
    $m = Select-String -Path (Join-Path $root "plugin\MorePlayersPlugin.cs") -Pattern 'PluginVersion\s*=\s*"([^"]+)"'
    if (-not $m) { throw "Could not read PluginVersion from the plugin source." }
    $Version = $m.Matches[0].Groups[1].Value
}

$gh = Get-Command gh -ErrorAction SilentlyContinue
if (-not $gh) {
    throw "GitHub CLI (gh) not found. Install it with: winget install --id GitHub.cli, then run: gh auth login"
}

if (-not $Repo) {
    $url = git -C $root remote get-url origin 2>$null
    if ($LASTEXITCODE -ne 0 -or -not $url) { throw "No 'origin' remote. Pass -Repo owner/name." }
    if ($url -match 'github\.com[:/]([^/]+/[^/]+?)(?:\.git)?/?$') { $Repo = $Matches[1] }
    else { throw "Could not parse a GitHub repo from origin '$url'. Pass -Repo owner/name." }
}

if (git -C $root status --porcelain) {
    throw "Working tree is not clean - commit your changes first."
}

$assets = @(
    "NZMorePlayers-client-win-x64.zip",
    "NZMorePlayers-client-linux-x64.zip",
    "NZMorePlayers-update-$Version.zip",
    "hotfix-linux.zip",
    "SHA256SUMS.txt"
) | ForEach-Object { Join-Path $dist $_ }
foreach ($a in $assets) {
    if (-not (Test-Path $a)) { throw "Missing release asset $a - run tools\package-release.ps1 first." }
}

# Release notes = the matching CHANGELOG.md section.
$changelog = Get-Content (Join-Path $root "CHANGELOG.md") -Raw
$pattern = "(?ms)^## \[" + [regex]::Escape($Version) + "\][^\r\n]*\r?\n(.*?)(?=^## \[|\z)"
if ($changelog -match $pattern) {
    $notes = $Matches[1].Trim()
} else {
    $notes = "See CHANGELOG.md for details."
}
$notesFile = Join-Path ([System.IO.Path]::GetTempPath()) "nzmoreplayers-notes-$Version.md"
# UTF-8 without BOM: Windows PowerShell's Set-Content -Encoding UTF8 adds one.
[System.IO.File]::WriteAllText($notesFile, $notes, (New-Object System.Text.UTF8Encoding($false)))

$tag = "v$Version"
if (-not (git -C $root tag --list $tag)) {
    git -C $root tag -a $tag -m "v$Version"
    if ($LASTEXITCODE -ne 0) { throw "git tag failed" }
}

$ghArgs = @("release", "create", $tag, "--repo", $Repo, "--title", "v$Version", "--notes-file", $notesFile)
if ($Draft) { $ghArgs += "--draft" }
$ghArgs += $assets

Write-Host "Creating GitHub release $tag on $Repo ..."
& $gh.Source @ghArgs
if ($LASTEXITCODE -ne 0) { throw "gh release create failed (exit $LASTEXITCODE)" }

Write-Host ""
Write-Host "Published: https://github.com/$Repo/releases/tag/$tag"
