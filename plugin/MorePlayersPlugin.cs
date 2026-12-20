using System;
using System.Runtime.InteropServices;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using Photon.Pun;
using Photon.Realtime;
using Steamworks;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace NZMorePlayers;

/// <summary>
/// Nazi Zombies — More Players (Phase 2).
///
/// The game is authored for exactly 4 players: every map ships 4 pre-placed
/// player bodies (GameManager.allPlayerObjects), 4 spawn points, 4 player
/// colors and 4 scoreboard rows, all indexed by client index.
/// Phase 1 (binary patch) lifts the network cap only.
///
/// This plugin makes >4 genuinely playable on every client:
///  * On the HOST it forces the Photon room MaxPlayers / Steam lobby size
///    to the configured value (supersedes/extends the binary patch).
///  * On EVERY client, right before GameManager.Start claims player bodies,
///    it clones player bodies with deterministic Photon view IDs (computed
///    from the scene's highest scene-view ID, so all clients agree without
///    any network round-trip), and extends allPlayerObjects, playerSpawnPoints,
///    playerColors and the scoreboard entries.
///
/// The vanilla claim code (GameManager.zp / PlayerManager.bko) then treats
/// clones exactly like the original bodies: each client claims its body,
/// requests ownership (bodies use OwnershipOption.Takeover) and the clone's
/// PhotonView syncs it like any other body.
///
/// ALL players in a >4 game must run this mod. 1-4 player games work with a
/// mix of modded/unmodded clients (the plugin does nothing when <= 4 players).
/// </summary>
[BepInPlugin(PluginGuid, PluginName, PluginVersion)]
public class MorePlayersPlugin : BasePlugin
{
    public const string PluginGuid = "nz.moreplayers";
    public const string PluginName = "NZ More Players";
    public const string PluginVersion = "1.2.2";

    internal static new ManualLogSource Log;
    internal static ConfigEntry<int> TotalSlots;
    internal static ConfigEntry<bool> DebugLogging;

    public override void Load()
    {
        Log = base.Log;

        TotalSlots = Config.Bind("Multiplayer", "TotalSlots", 8,
            new ConfigDescription(
                "Total player slots: forced as the Photon room MaxPlayers / Steam lobby size by the host, " +
                "and used to extend player bodies/spawns/scoreboard on every client.",
                new AcceptableValueRange<int>(2, 16)));

        DebugLogging = Config.Bind("Multiplayer", "DebugLogging", false,
            "Verbose logging of the content extension (view IDs, scoreboard rows, ...).");

        Harmony.CreateAndPatchAll(typeof(Patches));
        SpectatorGatePatch.Apply(TotalSlots.Value);

        Log.LogInfo($"{PluginName} v{PluginVersion} loaded (TotalSlots={TotalSlots.Value})");
    }
}

internal static class Patches
{
    // =====================================================================
    // Part 1 — network cap (host side)
    // =====================================================================

    // PUNController.cmt / cmu / cmr build RoomOptions with a hardcoded
    // MaxPlayers (4, or whatever the binary patch set) and call
    // PhotonNetwork.CreateRoom / JoinOrCreateRoom. We override it here so
    // the plugin alone is sufficient (the binary patch can stay or go).
    [HarmonyPatch(typeof(PhotonNetwork), nameof(PhotonNetwork.CreateRoom))]
    [HarmonyPrefix]
    private static void ForceCreateRoomMax(RoomOptions roomOptions)
    {
        ForceMax(roomOptions, "CreateRoom");
    }

    [HarmonyPatch(typeof(PhotonNetwork), nameof(PhotonNetwork.JoinOrCreateRoom))]
    [HarmonyPrefix]
    private static void ForceJoinOrCreateMax(RoomOptions roomOptions)
    {
        ForceMax(roomOptions, "JoinOrCreateRoom");
    }

    // SteamManager.cwo creates the Steam lobby (maxMembers = 4 hardcoded or
    // patched value). Override to config.
    [HarmonyPatch(typeof(SteamMatchmaking), nameof(SteamMatchmaking.CreateLobbyAsync))]
    [HarmonyPrefix]
    private static void ForceSteamLobbyMax(ref int maxMembers)
    {
        MorePlayersPlugin.Log.LogInfo(
            $"[host] Steam lobby size {maxMembers} -> {MorePlayersPlugin.TotalSlots.Value}");
        maxMembers = MorePlayersPlugin.TotalSlots.Value;
    }

    private static void ForceMax(RoomOptions roomOptions, string via)
    {
        if (roomOptions == null)
            return;
        var want = MorePlayersPlugin.TotalSlots.Value;
        if (roomOptions.MaxPlayers != want)
        {
            roomOptions.MaxPlayers = want;
            MorePlayersPlugin.Log.LogInfo($"[host] {via} MaxPlayers -> {want}");
        }
    }

    // =====================================================================
    // Lobby visibility (v1.1): who's in, who left, when the room is full.
    // These fire on every machine in the room, so any log shows the same
    // membership timeline. Join/leave events are the game's own PUN
    // callbacks, logged postfix without touching behaviour.
    // =====================================================================

    [HarmonyPatch(typeof(PUNController), nameof(PUNController.OnPlayerEnteredRoom))]
    [HarmonyPostfix]
    private static void LogPlayerJoin(Player newPlayer)
    {
        try
        {
            int count = PhotonNetwork.PlayerList?.Length ?? 0;
            int cap = PhotonNetwork.CurrentRoom?.MaxPlayers ?? 0;
            bool full = cap > 0 && count >= cap;
            MorePlayersPlugin.Log.LogInfo(
                $"[lobby] {newPlayer?.NickName ?? "?"} joined ({count}/{cap}{(full ? " - FULL" : "")})");
            if (GameManager.instance != null)
                MorePlayersPlugin.Log.LogWarning(
                    "[lobby] mid-match join is not supported - this player will have no body");
        }
        catch (Exception e)
        {
            MorePlayersPlugin.Log.LogDebug($"[lobby] join log failed: {e.Message}");
        }
    }

    [HarmonyPatch(typeof(PUNController), nameof(PUNController.OnPlayerLeftRoom))]
    [HarmonyPostfix]
    private static void LogPlayerLeave(Player otherPlayer)
    {
        try
        {
            int count = PhotonNetwork.PlayerList?.Length ?? 0;
            MorePlayersPlugin.Log.LogInfo($"[lobby] {otherPlayer?.NickName ?? "?"} left ({count} in room)");
        }
        catch (Exception e)
        {
            MorePlayersPlugin.Log.LogDebug($"[lobby] leave log failed: {e.Message}");
        }
    }

    // This is the "lobby is full" event: it fires on the machine that was
    // REJECTED (Photon refuses the 9th join server-side, code 32760).
    [HarmonyPatch(typeof(PUNController), nameof(PUNController.OnJoinRoomFailed))]
    [HarmonyPostfix]
    private static void LogJoinFailed(short returnCode, string message)
    {
        try
        {
            MorePlayersPlugin.Log.LogWarning($"[lobby] join rejected by server: {returnCode} {message ?? ""}");
            if (returnCode == 32760)
                MorePlayersPlugin.Log.LogWarning(
                    "[lobby] the room is FULL - raise TotalSlots on the host or wait for a slot");
        }
        catch (Exception e)
        {
            MorePlayersPlugin.Log.LogDebug($"[lobby] join-failed log failed: {e.Message}");
        }
    }

    // =====================================================================
    // Part 2 — content extension (every client)
    // =====================================================================

    [HarmonyPatch(typeof(GameManager), nameof(GameManager.Start))]
    [HarmonyPrefix]
    private static void ExtendContentBeforeClaim(GameManager __instance)
    {
        try
        {
            TryExtend(__instance);
        }
        catch (Exception e)
        {
            MorePlayersPlugin.Log.LogWarning($"[MorePlayers] content extension failed: {e}");
        }
    }

    private static void TryExtend(GameManager gm)
    {
        if (!PhotonNetwork.InRoom)
            return;

        var players = PhotonNetwork.PlayerList;
        int playerCount = players?.Length ?? 0;
        if (playerCount <= 1)
            return; // offline / solo

        var bodies = gm.allPlayerObjects;
        int have = bodies?.Length ?? 0;
        if (have == 0)
            return;

        if (playerCount <= have)
        {
            MorePlayersPlugin.Log.LogDebug(
                $"[MorePlayers] {playerCount} players, {have} bodies - nothing to extend");
            return;
        }

        int total = Math.Min(playerCount, 32);
        int extra = total - have;
        if (playerCount > 32)
            MorePlayersPlugin.Log.LogWarning(
                $"[MorePlayers] room has {playerCount} players; capping content extension at 32");

        MorePlayersPlugin.Log.LogInfo(
            $"[MorePlayers] {playerCount} players in room: extending content {have} -> {have + extra}");

        ExtendBodies(gm, bodies, have, extra);
        TrySafe("spawn points", () => ExtendSpawnPoints(gm, have, extra));
        TrySafe("player colors", () => ExtendColors(gm, have, extra));
        TrySafe("scoreboard", () => ExtendScoreboard(gm, have, extra));
    }

    private static void TrySafe(string what, Action action)
    {
        try
        {
            action();
        }
        catch (Exception e)
        {
            // cosmetic failure - the round is still playable
            MorePlayersPlugin.Log.LogWarning($"[MorePlayers] failed to extend {what}: {e.Message}");
        }
    }

    // ---------------------------------------------------------------------
    // player bodies (+ Photon view IDs)
    // ---------------------------------------------------------------------

    private static void ExtendBodies(GameManager gm, Il2CppReferenceArray<PlayerManager> bodies,
        int have, int extra)
    {
        // v1.2: clones get view IDs from a RESERVED block instead of deriving
        // a base from whatever views happen to be registered at scan time.
        //
        // The game assigns scene views raw ids 1..999 (level prefix 0) and
        // allocates per-actor dynamic blocks at actorNumber*1000+n. Machines
        // carry different leftovers from earlier scenes, so the old
        // "highest registered viewID + 1" base came out DIFFERENT on every
        // machine (e.g. host: 1006, actor-5's machine: 5006), breaking
        // cross-machine clone sync ("We have no such PhotonView!" spam and
        // invisible 5th/6th players).
        //
        // A constant block above every id the game can generate
        // (16 actors max -> 16999) is identical on all clients by
        // construction and can collide with nothing.
        const int ReservedViewIdBase = 20000;

        int baseId = ReservedViewIdBase;
        MorePlayersPlugin.Log.LogInfo(
            $"[MorePlayers] clone viewIDs start at {baseId} (reserved block)");

        // Template: prefer an inactive body (bodies are activated by the
        // claim code, so before Start they should all be inactive).
        PlayerManager template = null;
        for (int i = have - 1; i >= 0; i--)
            if (!bodies[i].gameObject.activeSelf)
            {
                template = bodies[i];
                break;
            }

        if (template == null)
        {
            template = bodies[have - 1];
            MorePlayersPlugin.Log.LogWarning(
                "[MorePlayers] no inactive body template found; cloning an active one " +
                "(expect duplicate-viewID warnings, clones will be re-registered)");
        }

        var templateGo = template.gameObject;

        var newBodies = new Il2CppReferenceArray<PlayerManager>(have + extra);
        for (int i = 0; i < have; i++)
            newBodies[i] = bodies[i];

        for (int k = 0; k < extra; k++)
        {
            var cloneGo = UnityEngine.Object
                .Instantiate(templateGo, templateGo.transform.position, templateGo.transform.rotation)
                .TryCast<GameObject>();
            cloneGo.name = $"PlayerBody{have + k + 1}";
            cloneGo.SetActive(false);

            var pv = cloneGo.GetComponent<PhotonView>();
            pv.sceneViewId = 0;               // not a build-time scene view
            pv.isRuntimeInstantiated = true;  // runtime-created like a network instantiate
            pv.ViewID = baseId + k;           // deterministic -> identical on every client

            var pm = cloneGo.GetComponent<PlayerManager>();
            newBodies[have + k] = pm;

            MorePlayersPlugin.Log.LogDebug(
                $"[MorePlayers] cloned body slot {have + k} (viewID={pv.ViewID})");
        }

        gm.allPlayerObjects = newBodies;
    }

    // ---------------------------------------------------------------------
    // spawn points
    // ---------------------------------------------------------------------

    private static void ExtendSpawnPoints(GameManager gm, int have, int extra)
    {
        var spawns = gm.playerSpawnPoints;
        if (spawns == null || spawns.Length < have)
            return;

        var newSpawns = new Il2CppStructArray<Vector3>(have + extra);
        for (int i = 0; i < have; i++)
            newSpawns[i] = spawns[i];

        // Deterministic: cycle the authored spawn points, offsetting each
        // extra ring to the side so players don't stack in one spot.
        for (int k = 0; k < extra; k++)
        {
            var basePt = spawns[k % have];
            newSpawns[have + k] = basePt + new Vector3(1.5f * (k + 1), 0f, 1.5f * (k + 1));
            MorePlayersPlugin.Log.LogDebug(
                $"[MorePlayers] spawn slot {have + k}: {newSpawns[have + k]}");
        }

        gm.playerSpawnPoints = newSpawns;
    }

    // ---------------------------------------------------------------------
    // player colors (the game guards index overflow already; this just
    // gives extras their own color instead of the default)
    // ---------------------------------------------------------------------

    private static readonly Color[] Palette =
    {
        new(0.96f, 0.44f, 0.71f, 1f), // pink
        new(0.30f, 0.85f, 0.85f, 1f), // teal
        new(0.95f, 0.85f, 0.30f, 1f), // yellow
        new(0.62f, 0.40f, 0.92f, 1f), // purple
        new(1.00f, 0.55f, 0.25f, 1f), // orange
        new(0.55f, 0.85f, 0.35f, 1f), // lime
        new(0.85f, 0.35f, 0.35f, 1f), // red
        new(0.35f, 0.35f, 0.35f, 1f), // gray
        new(0.45f, 0.72f, 1.00f, 1f), // sky
        new(0.75f, 0.60f, 0.45f, 1f), // tan
        new(0.40f, 1.00f, 0.60f, 1f), // mint
        new(1.00f, 0.40f, 0.40f, 1f), // coral
    };

    private static void ExtendColors(GameManager gm, int have, int extra)
    {
        var colors = gm.playerColors;
        if (colors == null)
            return;

        var newColors = new Il2CppStructArray<Color>(have + extra);
        for (int i = 0; i < have; i++)
            newColors[i] = colors[i];
        for (int k = 0; k < extra; k++)
            newColors[have + k] = Palette[k % Palette.Length];

        gm.playerColors = newColors;
    }

    // ---------------------------------------------------------------------
    // scoreboard entries
    // ---------------------------------------------------------------------

    private static void ExtendScoreboard(GameManager gm, int have, int extra)
    {
        var entries = gm.entries;
        if (entries == null || entries.Length < have)
            return;

        var last = entries[have - 1];
        if (last?.scoreObject == null)
            return;

        var newEntries = new Il2CppReferenceArray<ScoreEntry>(have + extra);
        for (int i = 0; i < have; i++)
            newEntries[i] = entries[i];

        var parent = last.scoreObject.transform.parent;
        // Vertical step between rows; measured from the last two rows when
        // possible, otherwise a sane default.
        var step = new Vector3(0f, -30f, 0f);
        if (have >= 2 && entries[have - 2].scoreObject != null)
        {
            var delta = last.scoreObject.transform.localPosition -
                        entries[have - 2].scoreObject.transform.localPosition;
            if (delta.sqrMagnitude > 0.01f)
                step = delta;
        }

        for (int k = 0; k < extra; k++)
        {
            var rowGo = UnityEngine.Object.Instantiate(last.scoreObject, parent).TryCast<GameObject>();
            rowGo.name = $"ScoreRow{have + k + 1}";
            rowGo.transform.localPosition = last.scoreObject.transform.localPosition +
                                             new Vector3(step.x * (k + 1), step.y * (k + 1), 0f);
            // Keep the template's active state: the HUD toggles rows per
            // present player (bbq), so the clone must follow the same
            // lifecycle as the authored rows rather than start hidden.

            var e = new ScoreEntry();
            e.scoreObject = rowGo;
            e.scoreText = MatchComponent<TMP_Text>(rowGo, last.scoreText, last.scoreObject);
            e.voiceObject = MatchComponent<TMP_Text>(rowGo, last.voiceObject, last.scoreObject);
            e.addScoreAnimation = MatchComponent<Animation>(rowGo, last.addScoreAnimation, last.scoreObject);
            newEntries[have + k] = e;

            MorePlayersPlugin.Log.LogDebug(
                $"[MorePlayers] scoreboard row {have + k}: {rowGo.name} " +
                $"(text={(e.scoreText != null)}, voice={(e.voiceObject != null)}, anim={(e.addScoreAnimation != null)})");
        }

        gm.entries = newEntries;
    }

    private static T MatchComponent<T>(GameObject cloneRoot, Component original, GameObject originalRoot)
        where T : Component
    {
        try
        {
            if (original == null || cloneRoot == null)
                return null;

            var path = RelativePath(originalRoot.transform, original.transform);
            Transform t = null;
            if (path != null)
                t = string.IsNullOrEmpty(path) ? cloneRoot.transform : cloneRoot.transform.Find(path);

            if (t != null)
            {
                var c = t.GetComponent<T>();
                if (c != null)
                    return c;
            }

            // tier 2: find a component with the same object name anywhere in
            // the clone (Unity re-parented or restructured things)
            var candidates = cloneRoot.GetComponentsInChildren<T>(true);
            foreach (var c in candidates)
                if (c.gameObject.name == original.gameObject.name)
                    return c;

            // tier 3: share the template's component. Never null, never
            // crashes; worst case the extra player's value overwrites the
            // template row's display (cosmetic overlap).
            MorePlayersPlugin.Log.LogWarning(
                $"[MorePlayers] scoreboard: sharing template '{typeof(T).Name}' for extra row " +
                "(cosmetic overlap; report if you see this)");
            return original.TryCast<T>();
        }
        catch
        {
            return null;
        }
    }

    private static string RelativePath(Transform root, Transform target)
    {
        if (target == root)
            return "";
        var names = new System.Collections.Generic.List<string>();
        var t = target;
        while (t != null && t != root)
        {
            names.Add(t.name);
            t = t.parent;
        }

        if (t == null)
            return null; // not under root

        names.Reverse();
        return string.Join("/", names);
    }
}

/// <summary>
/// v1.2.2 — the game's own "over capacity = spectator" gate.
///
/// PUNController.OnJoinedRoom marks any client that joins when the room
/// already holds more than 4 players as SPECTATOR = true (Player custom
/// property). GameManager.zp then skips spawn/body assignment for spectators
/// (they go onto the spectator list instead), so the 5th+ player never gets a
/// body. The follow-up coroutine (PUNController+cnt -> dt.MoveNext) also
/// unboxes CustomProperties["SPECTATOR"] and throws NullReferenceException
/// when the property isn't visible yet (exactly the "PUNController+dt.MoveNext
/// NullReferenceException" from the in-game console).
///
/// Two `cmp eax, 4` gates in PUNController encode that 4-player limit:
///   OnJoinedRoom (0x2B8E99): if (Room.PlayerCount > 4)  -> mark self SPECTATOR
///   cnr          (0x2BDD20): if (Room.PlayerCount >= 4) -> refuse to un-spectate
/// We rewrite the immediate from 4 to TotalSlots in memory at plugin load,
/// so no client is ever auto-marked spectator while the room is within our
/// configured capacity, and the spectator coroutine never runs.
/// </summary>
internal static class SpectatorGatePatch
{
    private const int OnJoinedRoomCmpRva = 0x2B8E99; // 83 F8 04  cmp eax, 4  (followed by jle skip)
    private const int UnspectateCmpRva = 0x2BDD20;  // 83 F8 04  cmp eax, 4  (followed by jge return)
    private const uint PageExecuteReadWrite = 0x40;

    [DllImport("kernel32.dll", CharSet = CharSet.Ansi, SetLastError = true)]
    private static extern IntPtr GetModuleHandleA(string moduleName);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool VirtualProtect(IntPtr address, UIntPtr size, uint newProtect, out uint oldProtect);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool FlushInstructionCache(IntPtr process, IntPtr address, UIntPtr size);

    internal static void Apply(int totalSlots)
    {
        if (totalSlots <= 4)
        {
            MorePlayersPlugin.Log.LogInfo(
                $"[MorePlayers] TotalSlots={totalSlots} <= 4 - vanilla spectator gate left untouched");
            return;
        }

        // The byte offsets below are for the Windows x64 GameAssembly.dll. The
        // native Linux GameAssembly.so is a separate compilation with different
        // offsets, so never write these addresses into it.
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            MorePlayersPlugin.Log.LogWarning(
                "[MorePlayers] spectator gate: only the Windows build is patched in memory; " +
                "players 5+ on native Linux clients can still be flagged as spectators " +
                "(use the Windows pack via Proton for 5+ games)");
            return;
        }

        byte slots = (byte)Math.Min(totalSlots, 127); // cmp eax, imm8 is sign-extended
        IntPtr module = GetModuleHandleA("GameAssembly.dll");
        if (module == IntPtr.Zero)
        {
            MorePlayersPlugin.Log.LogWarning(
                $"[MorePlayers] spectator gate: GameAssembly.dll not loaded (err {Marshal.GetLastWin32Error()}); " +
                "5th+ player will be treated as a spectator");
            return;
        }

        PatchCmp(module, OnJoinedRoomCmpRva, slots, "OnJoinedRoom spectator gate");
        PatchCmp(module, UnspectateCmpRva, slots, "un-spectate gate");
    }

    private static void PatchCmp(IntPtr module, int rva, byte slots, string what)
    {
        try
        {
            IntPtr addr = IntPtr.Add(module, rva);
            byte b0 = Marshal.ReadByte(addr, 0);
            byte b1 = Marshal.ReadByte(addr, 1);
            byte b2 = Marshal.ReadByte(addr, 2);
            if (b0 != 0x83 || b1 != 0xF8 || b2 != 0x04)
            {
                MorePlayersPlugin.Log.LogWarning(
                    $"[MorePlayers] spectator gate: unexpected bytes at 0x{rva:X} " +
                    $"({b0:X2} {b1:X2} {b2:X2}) for {what} - skipping");
                return;
            }

            uint oldProtect;
            if (!VirtualProtect(addr, (UIntPtr)3, PageExecuteReadWrite, out oldProtect))
            {
                MorePlayersPlugin.Log.LogWarning(
                    $"[MorePlayers] spectator gate: VirtualProtect failed ({Marshal.GetLastWin32Error()}) for {what}");
                return;
            }

            Marshal.WriteByte(addr, 2, slots);
            uint ignored;
            VirtualProtect(addr, (UIntPtr)3, oldProtect, out ignored);
            FlushInstructionCache(GetCurrentProcess(), addr, (UIntPtr)3);

            MorePlayersPlugin.Log.LogInfo(
                $"[MorePlayers] spectator gate: {what} threshold 4 -> {slots}");
        }
        catch (Exception e)
        {
            MorePlayersPlugin.Log.LogWarning($"[MorePlayers] spectator gate: {what} patch failed: {e.Message}");
        }
    }
}
