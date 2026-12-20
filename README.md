# More Players for *Nazi Zombies*

Raises the 4-player cap of **Nazi Zombies** (Steam app `3044350`) and makes
**5-8 player co-op actually playable** - every extra player gets a body, spawn
point, colour and scoreboard row.

The game is Unity 2022.3.62f2 / IL2CPP / Photon PUN 2 with Steam lobbies. The
4-player limit is enforced by a handful of hardcoded constants on the host,
and the maps ship exactly four player bodies - this project fixes both layers
for **5-8 player** games.

> **Playing with 4 or fewer players? That's just the normal game - install
> nothing.** This mod is only for games with more than 4 players.

> **Status:** vanilla 1-4 player games are untouched and need no mod. 5-8
> player support works (bodies, view IDs, spawns, colours and scoreboard are
> extended on every client), but the 1.2.2 spectator-gate fix has not yet been
> confirmed in a full 5+ player match - test 1.2.2 before relying on it. See
> [Known limitations](#known-limitations).
>
> **Linux players:** use **Proton** with the Windows pack - the native Linux
> mod has been withdrawn. See [Install - Linux (Proton)](#install---linux-proton).

---

## What you need

| Players | Host | Everyone else |
|---|---|---|
| **1-4** (normal game) | nothing | nothing |
| **5-8** | plugin (binary patch optional) | **plugin required on every machine** |

- Games with 4 or fewer players are the unmodified game - no mod, no patch, no
  files to change.
- Extras start above 4 players. Extra bodies exist only on machines running
  the plugin. A vanilla client in a 5+ game can join the lobby but will have
  no body at match start.
- The game must be **closed** while installing or patching.
- Both Steam (lobby members) and Photon (room `MaxPlayers`) enforce the cap
  server-side from whatever the host creates, so clients never need the binary
  patch.

## Download

Only needed for **5+ player** games. From the [latest release](releases/latest):

| Asset | Use it for |
|---|---|
| `NZMorePlayers-client-win-x64.zip` | Windows, and **Linux players running the game through Proton** |
| `NZMorePlayers-update-<version>.zip` | tiny update for an existing install (replaces `BepInEx\plugins\NZMorePlayers.dll`) |
| `SHA256SUMS.txt` | checksums for the zips |

There is no separate Linux download at this stage - Linux players use the
Windows pack under Proton. The full pack bundles
[BepInEx 6.0.0-be.794](https://github.com/BepInEx/BepInEx) and its .NET 6
runtime, so there is nothing else to install.

## Install - Windows

Only needed for **5+ player** games - for 1-4 players do nothing.

1. Close the game.
2. In Steam: right-click *Nazi Zombies* -> **Manage** -> **Browse local files**.
3. Extract **everything inside** `NZMorePlayers-client-win-x64.zip` into that
   folder (next to `Nazi Zombies.exe`). Overwrite when asked.
4. Launch the game through Steam. No launch options are needed on Windows.

Expected in `BepInEx\LogOutput.log`:

```
[Info   :NZ More Players] NZ More Players v1.2.2 loaded (TotalSlots=8)
[Info   :NZ More Players] [MorePlayers] spectator gate: OnJoinedRoom spectator gate threshold 4 -> 8
```

The first launch is slow: BepInEx generates its interop assemblies once
(`BepInEx\interop`). Later launches are normal.

## Install - Linux (Proton)

Only needed for **5+ player** games - for 1-4 players do nothing. Linux
players must run the game through **Proton** with the **Windows pack**. The
native-Linux mod is not supported at this stage.

1. **Force Proton for the game.** Close the game, then in Steam:
   *Library* -> right-click *Nazi Zombies* -> **Properties** ->
   **Compatibility** -> tick **Force the use of a specific Steam Play
   compatibility tool** -> pick a Proton version (e.g. *Proton 9.0* or
   *Proton Experimental*).
2. **Remove leftovers from any earlier native-Linux attempt.** In the game
   folder delete: `BepInEx`, `dotnet`, `winhttp.dll`,
   `doorstop_config.ini`, `.doorstop_version`, `libdoorstop.so`,
   `run_bepinex.sh`, `fix-linux.sh`.
3. **Install the Windows pack.** In Steam: right-click *Nazi Zombies* ->
   **Manage** -> **Browse local files**. Extract **everything inside**
   `NZMorePlayers-client-win-x64.zip` into that folder (next to
   `Nazi Zombies.exe`). Overwrite when asked.
4. **Set the launch options.** *Properties* -> **General** -> **Launch
   Options**, paste exactly:

   ```
   WINEDLLOVERRIDES="winhttp.dll=n,b" %command%
   ```

   This tells Proton to load the mod's `winhttp.dll` (BepInEx's Doorstop
   entry point) instead of Proton's built-in one. Without it the plugin will
   not load.
5. **Launch through Steam.** Press the green **Play** button in Steam (do
   not start `Nazi Zombies.exe` directly or from a file manager - the launch
   option only applies when Steam starts the game). The first launch
   generates BepInEx's interop assemblies under Proton and takes a while.

On Windows, leave the Launch Options box empty - the override is only for
Steam for Linux / Proton.

No ICU or class-init workarounds are needed on this path - it runs the same
Windows code as a normal PC install.

## Updating an existing install

Grab `NZMorePlayers-update-<version>.zip`, close the game, and extract it over
the game folder (it contains only `BepInEx/plugins/NZMorePlayers.dll`).
**Everyone in a 5+ game must run the same version** - mixed versions
reintroduce the extra-body desync fixed in 1.2.0.

## Configure

`BepInEx\config\nz.moreplayers.cfg` is created on first launch:

| Key | Default | Meaning |
|---|---|---|
| `TotalSlots` | `8` | lobby cap on the host **and** number of extended bodies on every client (2-16). |
| `DebugLogging` | `false` | verbose extension logs (view IDs, scoreboard matching, ...). |

All clients should use the same `TotalSlots`. It must also match the Phase 1
binary patch limit if you use both.

## Optional: Phase 1 binary patch (host only, 5+ player games)

`patch_player_limit.py` flips the six hardcoded `mov edx, 4` instructions in
`GameAssembly.dll` that set the Photon room size and Steam lobby size. The
plugin already overrides these at runtime, so the patch is optional - it is
useful if you want the lobby cap raised before the plugin loads. It does not
make 5+ players playable on its own (extra players still have no body without
the plugin); it is never needed for 1-4 player games.

```text
python patch_player_limit.py               # patch to 8 (default)
python patch_player_limit.py --limit 12    # patch to N (2..255)
python patch_player_limit.py --verify      # report current state
python patch_player_limit.py --dry-run     # show what would change
python patch_player_limit.py --restore     # restore GameAssembly.dll.nzpl.bak
python patch_player_limit.py --game-dir "C:\path\to\Nazi Zombies"
```

The patcher matches each site by exact offset for the verified build and falls
back to a unique byte-signature scan, keeps a one-time backup
(`GameAssembly.dll.nzpl.bak`), and refuses to write if a site does not match
exactly. Uninstall with `--restore` or Steam -> *Verify integrity of game
files*.

## How it works

- **Network cap:** the host's room/lobby creation paths hardcode 4. The plugin
  overrides `PhotonNetwork.CreateRoom` / `JoinOrCreateRoom` /
  `SteamMatchmaking.CreateLobbyAsync` at runtime; the optional patcher edits
  the same constants in the binary.
- **Content:** each map ships exactly 4 `PlayerManager` bodies, 4 spawn points,
  4 colours and 4 scoreboard rows, indexed by client. On every client, a
  Harmony prefix on `GameManager.Start` clones the authored body N times,
  assigns each clone a Photon view ID from a reserved block (`20000+`) that is
  identical on every machine, and extends the spawn/colour/scoreboard arrays
  before the vanilla claim code runs.
- **Spectator gate:** the game's own join code marks anyone joining a room with
  more than 4 players as a `SPECTATOR`, which skips body assignment. The plugin
  rewrites those two comparisons to `TotalSlots` in memory at load.

Full reverse-engineering notes, offsets and the body-claim flow are in
[docs/REVERSE-ENGINEERING.md](docs/REVERSE-ENGINEERING.md). Diagnostics for
older versions are in [docs/TROUBLESHOOTING.md](docs/TROUBLESHOOTING.md).

## Known limitations

- **Everyone must be in the lobby before the host starts the map.** Late joins
  are not supported (same as the vanilla flow).
- The Steam invite panel still shows 4 avatar slots (cosmetic - the in-game
  lobby list is dynamic).
- The scoreboard clone falls back to sharing a template component if the game's
  row layout changes; that is cosmetic and logs a warning.
- **Native Linux is not supported at this stage.** Linux players must run the
  Windows build through Proton (see
  [Install - Linux (Proton)](#install---linux-proton)); the native-Linux pack
  has been withdrawn and the spectator-gate rewrite only exists for the
  Windows binary.
- 1-4 player games are the normal unmodified game and need nothing installed.
  In a 5+ game, unmodded clients have no body.
- If the game updates, the Phase 1 patcher may need new byte patterns. The
  plugin uses stable method names and in-memory offsets that are verified
  against this build; it logs and skips any patch whose bytes do not match.
- This is an online game with an anti-cheat toolkit. Nothing observed checks
  `GameAssembly.dll` integrity, but use your judgement - see
  [docs/REVERSE-ENGINEERING.md](docs/REVERSE-ENGINEERING.md#anti-cheat-notes).

## Troubleshooting

| Symptom | Fix |
|---|---|
| Plugin does not load | `winhttp.dll` must sit next to the game exe; check antivirus quarantine and `BepInEx\LogOutput.log`. |
| Plugin does not load under Linux/Proton | Launch Options must be exactly `WINEDLLOVERRIDES="winhttp.dll=n,b" %command%`; start the game with Steam's **Play** button (not the exe); extract the Windows pack next to `Nazi Zombies.exe`. |
| Game does not start under Proton | *Properties* -> **Compatibility**: force a Proton version; remove leftover native-Linux files (`run_bepinex.sh`, `libdoorstop.so`, `fix-linux.sh`, `BepInEx`, `dotnet`); then Steam -> *Verify integrity of game files*. |
| 5th player has no body | Check every client logs `v1.2.2` and `spectator gate ... 4 -> 8`. Windows and Proton clients only. |
| `We have no such PhotonView!` spam | Mixed plugin versions - update everyone to the same version. |
| Lobby cap still 4 | Host is not running the plugin/patch, or `TotalSlots` is 4. |

Version-specific histories (the 1.2.0 view-ID desync, the 1.2.1 `bbq` NRE
storm, the 1.2.2 spectator gate) are documented in
[docs/TROUBLESHOOTING.md](docs/TROUBLESHOOTING.md).

## Uninstall

- Plugin (Windows, or Linux under Proton): delete `winhttp.dll`,
  `doorstop_config.ini`, `.doorstop_version`, and the `BepInEx` and `dotnet`
  folders from the game directory. Also remove any leftovers from the old
  native-Linux pack if present (`libdoorstop.so`, `run_bepinex.sh`,
  `fix-linux.sh`).
- Binary patch: `python patch_player_limit.py --restore`, or Steam -> *Verify
  integrity of game files*.

## Build from source

The plugin references assemblies generated from the game's IL2CPP metadata
(`plugin/libs`), which are **not** redistributable and therefore not in this
repository. To build:

1. Install the client pack once and launch the game so BepInEx generates
   `BepInEx\interop`.
2. Populate the reference assemblies:

   ```powershell
   powershell -ExecutionPolicy Bypass -File .\tools\setup-libs.ps1 -GameDir "C:\Program Files (x86)\Steam\steamapps\common\Nazi Zombies"
   ```

3. Build and package (builds `Release`, copies the DLL into each pack,
   rebuilds the zips and `SHA256SUMS.txt`; version is read from the source):

   ```powershell
   powershell -ExecutionPolicy Bypass -File .\tools\package-release.ps1
   ```

   Then see [docs/RELEASING.md](docs/RELEASING.md) for publishing the
   release to GitHub.

`tools\Il2CppInteropPatcher` builds the patched `Il2CppInterop.Runtime.dll`
used in the Windows pack (adds `il2cpp_class_init` /
`il2cpp_runtime_class_init` export lookup before the signature scan). It
needs `Mono.Cecil.dll` and `Mono.Cecil.Rocks.dll` from `BepInEx\core`:

```powershell
dotnet build .\tools\Il2CppInteropPatcher -c Release -p:CecilDir="C:\Program Files (x86)\Steam\steamapps\common\Nazi Zombies\BepInEx\core"
```

## Repository layout

```
plugin/                     BepInEx IL2CPP plugin source
  MorePlayersPlugin.cs      cap override, content extension, spectator gate
  NZMorePlayers.csproj      build (libs/ generated locally)
tools/
  build_zips.py             pack + update zip builder (forward-slash entries)
  package-release.ps1       build plugin + packs + zips + SHA256SUMS
  publish-release.ps1       create the GitHub release (uses gh)
  setup-libs.ps1            populate plugin/libs from a local install
  Il2CppInteropPatcher/     source for the patched Il2CppInterop.Runtime.dll
patch_player_limit.py       Phase 1 binary patcher
install-bepinex.ps1         local installer for a repo checkout
docs/
  RELEASING.md              version bump + publish checklist
  REVERSE-ENGINEERING.md    offsets, claim flow, view IDs, spectator gate
  TROUBLESHOOTING.md        error -> fix, per-version issue history
```

## Third-party components

The client packs redistribute:

- [BepInEx 6.0.0-be.794](https://github.com/BepInEx/BepInEx) (LGPL-2.1) and
  Doorstop 4.6.0 (LGPL-2.1)
- the .NET 6.0.7 runtime (MIT)
- HarmonyX / MonoMod (MIT)
- Il2CppInterop, Cpp2IL, AsmResolver, Iced, LibCpp2IL and friends, as shipped
  with BepInEx (MIT / their respective licenses)

The patched `Il2CppInterop.Runtime.dll` is a modified LGPL-2.1 library; its
modification source is `tools/Il2CppInteropPatcher`. No game files are
redistributed.

## License

MIT - see [LICENSE](LICENSE). Not affiliated with the game's developer or
publisher. Use at your own risk; modding an online game can violate its terms
of service.
