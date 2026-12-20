# Changelog

All notable changes to this project. The client packs in `dist/` are built from
the tag matching the version below.

## [1.2.2] - 2026-12-20

### Fixed
- **5th+ players were silently turned into spectators.** The game's own
  `PUNController.OnJoinedRoom` marks any client that joins while
  `Room.PlayerCount > 4` with `CustomProperties["SPECTATOR"] = true`; the body
  claim code (`GameManager.zp`) then puts them on the spectator list instead of
  assigning a spawn, so they never got a body. The plugin now rewrites the two
  `cmp eax, 4` gates in `PUNController` (`OnJoinedRoom` at `0x2B8E99` and
  `ToggleSpectating`/`cnr` at `0x2BDD20`) in memory from `4` to `TotalSlots`
  at load time. The patch targets the Windows build, which is also what Linux
  players run under Proton.
- **`NullReferenceException: PUNController+dt.MoveNext`** on the 5th+ client
  (the spectator coroutine unboxing `CustomProperties["SPECTATOR"]` before the
  property was visible). The coroutine can no longer start.

### Changed
- **Native Linux pack withdrawn.** `NZMorePlayers-client-linux-x64.zip` and
  `hotfix-linux.zip` are no longer shipped. Linux players use the Windows pack
  (`NZMorePlayers-client-win-x64.zip`) under **Proton**: force a Proton version
  in Steam -> *Properties* -> **Compatibility**, extract the Windows pack next
  to `Nazi Zombies.exe`, set Launch Options to
  `WINEDLLOVERRIDES="winhttp.dll=n,b" %command%`, and launch through Steam.

### Notes
- Release tooling: `tools/package-release.ps1` + `tools/publish-release.ps1`
  (GitHub release assets); `docs/RELEASING.md`.

## [1.2.1] - 2026-12-19

### Fixed
- **Per-frame `NullReferenceException` at `GameManager.bbq()`** (scoreboard /
  HUD update). Cloned scoreboard rows could contain a null text/voice component
  when the game's row layout did not match the template subtree. Component
  matching is now three-tier (exact path -> same object name -> share the
  template component) and can never store null. The previous behaviour caused
  an exception every frame, and was the likely cause of host freezes on
  alt-tab and a Proton client hard-crash.

## [1.2.0] - 2026-12-19

### Fixed
- **`Received OnSerialization for view ID X006. We have no such PhotonView!`
  spam and invisible players 5+.** Clone Photon view IDs were derived from the
  highest view ID registered at map start, which differs per machine because
  of leftover per-actor dynamic views (`actorN * 1000 + n`). Clones are now
  assigned IDs from a constant reserved block starting at **20000**, above
  every ID the game can generate in a 16-slot room. All clients agree by
  construction. All players must run 1.2.0+ together.

## [1.1.0] - 2026-12-19

### Added
- Lobby narration: `OnPlayerEnteredRoom` / `OnPlayerLeftRoom` /
  `OnJoinRoomFailed` are logged postfix on every client (`[lobby] name joined
  (5/8)`, `[lobby] room FULL`, ...).

## [1.0.0] - 2026-12-19

### Added
- First working BepInEx plugin (Phase 2): clones authored player bodies,
  spawn points, colours and scoreboard rows so players 5+ spawn, are visible,
  can be revived, and appear on the scoreboard.
- Host-side runtime cap enforcement through `PhotonNetwork.CreateRoom` /
  `JoinOrCreateRoom` and `SteamMatchmaking.CreateLobbyAsync` (makes the Phase 1
  binary patch optional).
- Windows and Linux client packs (BepInEx 6.0.0-be.794), including the
  `Il2CppInterop.Runtime` class-init fix and the ICU fix for native Linux.
