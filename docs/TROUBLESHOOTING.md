# Troubleshooting

Start with `BepInEx\LogOutput.log` (Windows) or `BepInEx/LogOutput.log`
(Linux), and set `DebugLogging = true` in `BepInEx/config/nz.moreplayers.cfg`
for verbose output. Unity's own `Player.log` is at
`%USERPROFILE%\AppData\LocalLow\FossettGaming\Nazi Zombies\Player.log`
(Windows) or `~/.config/unity3d/FossettGaming/Nazi Zombies/Player.log` (Linux).

## Quick checks

- **Plugin not loading:** `winhttp.dll` must be next to the game executable,
  and no antivirus may quarantine it. The first launch after installing is
  slow while BepInEx generates `BepInEx\interop`.
- **Lobby cap still 4:** the host is not running the plugin/patch, or
  `TotalSlots` is 4. The host log should show
  `Steam lobby size 4 -> 8` / `CreateRoom MaxPlayers -> 8`.
- **5th+ player has no body:** every client must run the same plugin version;
  check for `spectator gate: OnJoinedRoom spectator gate threshold 4 -> 8`.
  Native Linux clients cannot apply that gate patch (see above) - use Proton.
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
Windows-build only; native Linux clients log
`spectator gate: only the Windows build is patched in memory` and should use
the Proton path for 5+ player games.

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

### Linux native: segfault after "Class::Init signatures have been exhausted"

Upstream Il2CppInterop only signature-scans for `Class::Init`; the clang-built
Linux `GameAssembly.so` does not match and the fallback segfaults during
chainloader boot. The packs ship a patched
`BepInEx/core/Il2CppInterop.Runtime.dll` that tries the `il2cpp_class_init`
and `il2cpp_runtime_class_init` exports first. Source:
`tools/Il2CppInteropPatcher`.

### Linux native: "Couldn't find a valid ICU package"

The bundled .NET runtime needs `libicu`; a distro or Steam-runtime update can
break soname resolution, killing the process before BepInEx logs anything.
The shipped `run_bepinex.sh` exports
`DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1`. Manually:

```bash
DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1 ./run_bepinex.sh "./Nazi Zombies.x86_64"
```

## Linux native rescue

If a native-Linux install does not boot, run from inside the game folder:

```bash
sh fix-linux.sh
```

It checks the layout, fixes permissions and line endings, verifies the patched
`Il2CppInterop.Runtime.dll`, re-checks the ICU environment, and prints the
Proton instructions instead if it detects that the installed game is actually
the Windows build running under Proton.

## Reporting a problem

Include:

1. `BepInEx\LogOutput.log` from every machine in the match.
2. The Unity `Player.log` tail from the affected machine.
3. How many players were in the room, who hosted, and the platform
   (Windows / native Linux / Proton).
4. The exact plugin version line from the log.
