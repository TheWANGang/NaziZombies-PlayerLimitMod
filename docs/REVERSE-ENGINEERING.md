# Reverse-engineering notes

Everything here was derived from the shipped `GameAssembly.dll` (IL2CPP,
Unity 2022.3.62f2) and `global-metadata.dat`, with
[Il2CppDumper](https://github.com/Perfare/Il2CppDumper) 6.7.46 for the
class/method/RVA map and Capstone for disassembly. Method names below are the
obfuscated ones from the dump.

> Offsets are for the build this project was developed against. The plugin
> validates bytes before writing and skips (with a warning) if they differ.

## 1. The network cap (Phase 1)

Four host-side paths hardcode the room/lobby size as `mov edx, 4`
(`BA 04 00 00 00`):

| # | Method | What it sets | RVA |
|---|---|---|---|
| 1 | `MenuManager.HostGame()` | Photon `RoomOptions.MaxPlayers` | `0x426E9A` |
| 2 | `MenuManager.HostPrivateGame()` | Photon `RoomOptions.MaxPlayers` | `0x426F3A` |
| 3 | `SteamManager.cvz(bool)` (host via Steam) | Steam lobby member limit | `0x2EB32D` |
| 4 | `SteamManager.cvy(Friend)` (host from invite) | Steam lobby member limit | `0x2EB275` |
| 5 | `PUNController.cmr(int)` (quick-join create) | Steam lobby member limit | `0x2BB0AD` |
| 6 | `PUNController.cmj` coroutine | Photon `RoomOptions.MaxPlayers` | `0x2DDAEA` |

`patch_player_limit.py` rewrites the immediate at each site (file offset =
RVA - 0x1000 for this build). Photon and Steam then enforce the new number
server-side; joining clients never check it themselves.

The plugin achieves the same at runtime through stable public APIs:
`PhotonNetwork.CreateRoom`, `PhotonNetwork.JoinOrCreateRoom` and
`SteamMatchmaking.CreateLobbyAsync`.

## 2. Why 4? Content, not just networking

Each map ships exactly four of everything, indexed by client index:

| Asset | farm | house | tiny |
|---|---|---|---|
| Pre-placed bodies (`PlayerManager`) | 4 | 4 | 4 |
| Spawn points (`playerSpawnPoints`) | 4 | 4 | 4 |
| Player colours (`playerColors`) | 4 | 4 | 4 |
| Lobby avatar slots (`LobbyPrefab`) | 4 (intro) / 8 (menu) | | |

The claim code bounds-checks these arrays, so a 5th client without extension
gets `IndexOutOfRangeException` at `allPlayerObjects[4]` - no body, no spawn.
`playerColors` overflow throws as well, which is why colour extension is
load-bearing. The lobby player list itself is rebuilt dynamically and already
handles more than 4 entries.

Quick join (`MenuManager.QuickJoinCoopGame(roomSize)`) takes its size from
scene UI data (two buttons pass `3`, one passes `1`), so those fixed-name
rooms keep their sizes with the binary patch alone; the plugin's
`JoinOrCreateRoom` hook overrides them.

## 3. Body claim flow

`GameManager.zp` (RVA `0x3950A0`) is the per-client claim routine:

1. For each player in `PhotonNetwork.PlayerList`, read
   `CustomProperties["SPECTATOR"]` (see section 4).
2. Non-spectators: assign
   `PlayerData.playerTransform = allPlayerObjects[i].transform`, activate the
   body, then call `PlayerManager.bko(player)`.
3. `bko` calls `PhotonView.RequestOwnership()` for the local player. Bodies use
   `OwnershipOption.Takeover`, so no approval handler is needed - which is why
   the game has no `OnOwnershipRequest` implementation.

Each body syncs through its own `PhotonView` (7 observed components). The
claim, revive, spectator and scoreboard code all index the same arrays, so
clones appended before `GameManager.Start` runs are treated exactly like
authored bodies.

## 4. The spectator gate (v1.2.2)

`PUNController.OnJoinedRoom` (RVA `0x2B8B20`) contains a leftover
"over capacity = spectator" path:

```
if (Room.PlayerCount > 4) {
    LocalPlayer.SetCustomProperties({ "SPECTATOR": true });
    StartCoroutine(cnt(true));      // waits for the property, then RefreshLobbyToAll
}
```

- `GameManager.zp` reads that property; when true the player is appended to a
  spectator list instead of getting a spawn/body.
- The coroutine's state machine (`PUNController+dt.MoveNext`, RVA `0x2DE390`)
  unboxes `CustomProperties["SPECTATOR"]`. If the property is not visible yet,
  `Hashtable.get_Item` returns null and the unbox throws
  `NullReferenceException` - the error players 5+ saw in the in-game console.
- A second gate in `PUNController.cnr` (RVA `0x2BDC90`, reached from
  `MenuManager.ToggleSpectating`) refuses to un-spectate while
  `PlayerCount >= 4`.

Both comparisons are the 3-byte instruction `83 F8 04` (`cmp eax, 4`):

| RVA | Method | Original | Patched at runtime |
|---|---|---|---|
| `0x2B8E99` | `PUNController.OnJoinedRoom` | `83 F8 04` + `jle` | `83 F8 <TotalSlots>` |
| `0x2BDD20` | `PUNController.cnr` | `83 F8 04` + `jge` | `83 F8 <TotalSlots>` |

The plugin resolves `GameAssembly.dll` with `GetModuleHandleA`, checks the
bytes, flips the immediate via `VirtualProtect` + `FlushInstructionCache`, and
logs the result. Nothing is written to disk.

This runs only on the Windows build (including under Proton). The native Linux
`GameAssembly.so` is a separate compilation with different offsets, so on a
non-Windows OS the plugin logs a warning and leaves the binary untouched.

## 5. Extra bodies and view IDs (v1.2.0+)

A Harmony prefix on `GameManager.Start` runs before the claim code:

1. If `PhotonNetwork.PlayerList.Length` exceeds the authored body count, clone
   the last body N times.
2. Assign each clone a `PhotonView.ViewID` from a **constant reserved block
   starting at 20000**. Scene views use ids <= 999 and PUN allocates per-actor
   dynamic blocks at `actorNumber * 1000 + n` (<= 16999 at the 16-slot cap), so
   20000+ can never collide and is identical on every machine.
3. Append to `GameManager.allPlayerObjects`, extend `playerSpawnPoints`
   (authored points, offset), `playerColors` (palette) and the scoreboard
   `entries`.

### Why the reserved block

v1.1 derived the base from the highest view id registered at map start. That
value includes leftover dynamic views from earlier scenes, and those differ per
machine (`actor 1` sees `1005`, `actor 5` sees `5005`, ...). Every client
computed a different base, so clones were locally unique but mutually
invisible: other clients spammed
`Received OnSerialization for view ID X006. We have no such PhotonView!` and
players 5+ were ghosts. A constant block removes the scan entirely.

`PhotonView.Awake` (RVA `0xA61040`) keeps pre-assigned ids: it skips when the
instantiation-id field (`+0x94`) is non-zero, and otherwise calls
`set_ViewID` with the serialized field (`+0x90`). `PhotonNetwork.SetLevelPrefix`
(RVA `0xA5A070`) has no callers in this build, so the level prefix is always 0.

## 6. Scoreboard rows (v1.2.1)

The scoreboard row template's text/voice components are not always inside the
cloned `scoreObject` subtree. The original relative-path lookup could therefore
return null, and `GameManager.bbq()` (the per-frame HUD updater) threw an NRE
every frame - thousands of stack traces per minute, enough to freeze the host
on alt-tab and hard-kill a Proton client.

v1.2.1 matches in three tiers: exact relative path -> component with the same
game-object name anywhere in the clone -> share the template's component as a
last resort (cosmetic overlap, never null). The last tier logs a warning.

## 7. Linux specifics

- **Class-init:** upstream Il2CppInterop resolves `Class::Init` by scanning the
  game binary for MSVC-shaped signatures; the clang-built Linux
  `GameAssembly.so` never matches and the fallback calls
  `mono_class_instance_size` instead, segfaulting during chainloader boot. The
  patched `Il2CppInterop.Runtime.dll` first tries the `il2cpp_class_init` and
  `il2cpp_runtime_class_init` exports (both part of the standard il2cpp C API),
  then the original scan. Source: `tools/Il2CppInteropPatcher`.
- **ICU:** the bundled .NET 6 runtime needs `libicu`; distro updates and
  Steam's runtime can break the soname resolution, killing the process before
  BepInEx logs anything. The shipped `run_bepinex.sh` exports
  `DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1`, which only affects culture
  formatting in the mod's .NET runtime (the game is native IL2CPP).
- **Proton:** the Windows pack plus
  `WINEDLLOVERRIDES="winhttp.dll=n,b" %command%` avoids all of the above.

## 8. Toolchain

- IL2CPP dump: Il2CppDumper 6.7.46 -> `dump.cs`, `script.json`,
  `stringliteral.json`.
- Interop assemblies: generated offline with the exact Cpp2IL +
  Il2CppInterop pipeline shipped in BepInEx 6.0.0-be.794, against a staged copy
  of the game.
- Plugin: .NET 6, HarmonyX, `Il2CppInterop.HarmonySupport`.
- Scene data: `data.unity3d` parsed with UnityPy (body counts, spawn points,
  colours, PhotonView ownership modes, `PUNController.roomSize`).

## Anti-cheat notes

The game bundles CodeStage Anti-Cheat Toolkit (save-file and cheat detectors)
and GUPS Obfuscator. Nothing observed checks `GameAssembly.dll` integrity, and
the ACTk detectors target save tampering and cheat-tool patterns rather than
binary patches or BepInEx. This is still an online game: use judgement, keep a
backup, and expect the developer's anti-cheat and updates to evolve.
