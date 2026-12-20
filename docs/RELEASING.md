# Releasing

The repo holds source only. The client pack (BepInEx + .NET runtime, ~38 MB) is **not committed**; it is
attached to GitHub Releases by the scripts in `tools/`. Linux players use the
same Windows pack under Proton; no native-Linux pack is built or shipped.

## One-time setup

1. Create an empty repository on GitHub (no README, no license, no
   `.gitignore`).
2. Connect this checkout and push `main`:

   ```powershell
   git remote add origin git@github.com:<you>/<repo>.git
   git push -u origin main
   ```

3. For uploading release assets, install the GitHub CLI and sign in once:

   ```powershell
   winget install --id GitHub.cli
   gh auth login
   ```

## Cut a release

1. **Bump the version in every place that names it:**

   - `plugin/MorePlayersPlugin.cs` - `PluginVersion`
   - `CHANGELOG.md` - new `## [x.y.z] - YYYY-MM-DD` section (becomes the
     release notes automatically)
   - `README.md` - the expected log lines in *Install - Windows*
   - `docs/TROUBLESHOOTING.md` if the release fixes a listed issue

2. **Build and package:**

   ```powershell
   powershell -ExecutionPolicy Bypass -File .\tools\package-release.ps1
   ```

   This builds the plugin (`Release`), copies `NZMorePlayers.dll` into the
   Windows pack and update folder, rebuilds the zips, verifies the DLL hash in
   every zip, removes stale/withdrawn assets, and writes `dist/SHA256SUMS.txt`.

   Requirements: .NET 6 SDK and Python 3. `plugin/libs/` must already be
   populated (see *Build from source* in the README).

3. **Test the packaged build** before publishing. Copy the DLL from
   `dist/update/BepInEx/plugins/` (or extract the update zip) to every test
   machine and run a 5+ player session.

4. **Commit, then publish:**

   ```powershell
   git add -A
   git commit -m "Release v1.2.2"
   git push
   powershell -ExecutionPolicy Bypass -File .\tools\publish-release.ps1 -Version 1.2.2
   ```

   `publish-release.ps1` tags `v<version>` if needed, creates the GitHub
   release with the matching CHANGELOG section as notes, and uploads:

   | Asset | Contents |
   |---|---|
   | `NZMorePlayers-client-win-x64.zip` | full Windows pack (also used by Linux players under Proton) |
   | `NZMorePlayers-update-<version>.zip` | `BepInEx/plugins/NZMorePlayers.dll` only (existing installs) |
   | `SHA256SUMS.txt` | SHA-256 of both zips |

   Add `-Repo owner/name` if `origin` is not set, or `-Draft` to review the
   release on GitHub before publishing it.

## What is intentionally not on GitHub

- `dist/` - built pack and zip (release assets only)
- native-Linux packs (`client-linux-x64`, `hotfix-linux`) - withdrawn; Linux
  players use the Windows pack under Proton
- `plugin/libs/` - reference assemblies generated from the game's IL2CPP
  metadata by BepInEx; not redistributable, rebuilt with
  `tools/setup-libs.ps1`
- `plugin/bin`, `plugin/obj`, `tools/**/bin`, `tools/**/obj` - build output
- `*.nzpl.bak` - local `GameAssembly.dll` backup made by the Phase 1 patcher
