# Troubleshooting

Start with `BepInEx/LogOutput.log` in the game folder, and set
`DebugLogging = true` in `BepInEx/config/nz.moreplayers.cfg` for verbose
output. Unity's own `Player.log` is at
`%USERPROFILE%\AppData\LocalLow\FossettGaming\Nazi Zombies\Player.log` on
Windows, or inside the Proton prefix under
`.../steamapps/compatdata/3044350/pfx/drive_c/users/steamuser/AppData/LocalLow/FossettGaming/Nazi Zombies/Player.log`
on Linux/Proton.

> **Linux players use Proton, not a native mod.** The native-Linux pack was
> withdrawn. See [Linux / Proton](#linux--proton) below.

## Quick checks

- **Plugin not loading:** `winhttp.dll` must be next to the game executable,
  and no antivirus may quarantine it. The first launch after installing is
  slow while BepInEx generates `BepInEx\interop`.
- **Plugin not loading under Linux/Proton:** Steam -> *Properties* ->
  **Compatibility** must force a Proton version; Launch Options must be
  exactly `WINEDLLOVERRIDES="winhttp.dll=n,b" %command%`; extract the
  **Windows** pack (`NZMorePlayers-client-win-x64.zip`) next to
  `Nazi Zombies.exe`; and start the game with Steam's **Play** button (running
  the exe directly or via another launcher skips the launch option).
- **Lobby cap still 4:** the host is not running the plugin/patch, or
  `TotalSlots` is 4. The host log should show
  `Steam lobby size 4 -> 8` / `CreateRoom MaxPlayers -> 8`.
- **5th+ player has no body:** every client must run the same plugin version;
  check for `spectator gate: OnJoinedRoom spectator gate threshold 4 -> 8`.
  This check only exists for the Windows build (including Proton); native
  Linux is not supported.
- **`We have no such PhotonView!` spam / invisible players 5+:** mixed
  versions, or a pre-1.2.0 build. Update everyone to the latest release.
- **Scoreboard warning** `sharing template 'TMP_Text' for extra row`: the
  clone fell back to the template component (cosmetic overlap). It is safe;
  report it with the log line if it is visible.

## Version-specific issues (fixed)

### 1.2.2 - `PUNController+dt.MoveNext` NullReferenceException / 5th+ has no body

The game marks any client joining a room with more than 4 players as
`SPECTATOR = true`. The claim code then puts them on the spectator list instead
of assigning a body, and the follow-up coroutine unboxes the property before
it is visible, throwing the NRE. Fixed by rewriting the two `cmp eax, 4` gates
in `PUNController` to `TotalSlots` in memory at load
(`OnJoinedRoom` `0x2B8E99`, `ToggleSpectating`/`cnr` `0x2BDD20`). The patch is
for the Windows build (including under Proton); on a native-Linux binary the
plugin logs `spectator gate: only the Windows build is patched in memory` and
skips it.

### 1.2.1 - `NullReferenceException at GameManager.bbq()` every frame

A cloned scoreboard row could hold a null text/voice component when the row
layout differed from the cloned subtree, and the per-frame HUD updater threw
forever. The storm caused host freezes on alt-tab and at least one Proton
client hard-crash (logs showed ~10k identical stack frames and no other
exception). Fixed with three-tier component matching that can never return
null.

### 1.2.0 - `Received OnSerialization for view ID X006` spam

Clone view ids were derived from the highest registered view id, which differs
per machine because of leftover per-actor dynamic views. Clones were locally
unique but mutually invisible. Fixed by assigning ids from the constant
reserved block `20000+`.

## Linux / Proton

The native-Linux pack (`NZMorePlayers-client-linux-x64.zip`, `hotfix-linux.zip`)
has been withdrawn. Linux players must run the Windows build under **Proton**:

1. Steam -> *Nazi Zombies* -> **Properties** -> **Compatibility** -> force a
   Proton version.
2. Remove leftovers from any previous native-Linux attempt from the game
   folder: `BepInEx`, `dotnet`, `winhttp.dll`, `doorstop_config.ini`,
   `.doorstop_version`, `libdoorstop.so`, `run_bepinex.sh`, `fix-linux.sh`.
3. Extract `NZMorePlayers-client-win-x64.zip` into the game folder, next to
   `Nazi Zombies.exe`.
4. *Properties* -> **General** -> **Launch Options**:

   ```
   WINEDLLOVERRIDES="winhttp.dll=n,b" %command%
   ```

5. Launch with the green **Play** button in Steam.

If the game does not start, remove the files from step 2, run Steam -> *Verify
integrity of game files*, re-extract the Windows pack, and confirm the launch
option has no smart quotes or missing `%command%`.

For the record, the native path failed because upstream Il2CppInterop
signature-scans for MSVC-shaped `Class::Init` code that the clang-built
`GameAssembly.so` never matches, and the bundled .NET runtime needed libicu
sonames that distro/Steam-runtime updates broke. The repacked
`Il2CppInterop.Runtime.dll` (export lookup before the scan, source in
`tools/Il2CppInteropPatcher`) is still shipped in the Windows pack.

## Reporting a problem

Include:

1. `BepInEx/LogOutput.log` from every machine in the match.
2. The Unity `Player.log` tail from the affected machine.
3. How many players were in the room, who hosted, and the platform
   (Windows / Linux via Proton).
4. The exact plugin version line from the log.
