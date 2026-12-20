#!/usr/bin/env python3
"""
Nazi Zombies (Steam app 3044350) - Player Limit Patcher
=======================================================
Raises the multiplayer player cap by patching the six hardcoded `4`s in the
game's IL2CPP code (GameAssembly.dll / GameAssembly.so).

What it patches (all HOST-side only):
  1+2. MenuManager.HostGame / HostPrivateGame  -> Photon room MaxPlayers
  3.   SteamManager.cvz (host via Steam)        -> Steam lobby member limit
  4.   SteamManager.cvy (host from invite)      -> Steam lobby member limit
  5.   PUNController.cmr  (quick join create)  -> Steam lobby member limit
  6.   PUNController cmj coroutine              -> Photon room MaxPlayers

Because both Photon (server-side) and Steam (server-side) enforce whatever the
HOST sets when creating the room/lobby, only the host needs this patch.
Players 5+ can join from unmodded clients - caveats about actually PLAYING
with more than 4 are documented in README.md.

Usage:
  python patch_player_limit.py                 # patch to 8 players
  python patch_player_limit.py --limit 12     # patch to N players
  python patch_player_limit.py --game-dir "C:\\path\\to\\Nazi Zombies"
  python patch_player_limit.py --restore      # restore original file
  python patch_player_limit.py --verify       # only report current state
  python patch_player_limit.py --dry-run       # show what would happen

Works on Windows (GameAssembly.dll) and Linux (GameAssembly.so) game installs.
"""

import argparse
import os
import shutil
import sys

APP_ID = 3044350
STEAM_DIRS = [
    r"C:\Program Files (x86)\Steam",
    r"C:\Program Files\Steam",
    os.path.expanduser("~/.steam/steam"),
    os.path.expanduser("~/.local/share/Steam"),
]

# ---------------------------------------------------------------------------
# Site definitions
# ---------------------------------------------------------------------------
# 'rvas' are RVAs on the verified Windows build (buildid 26805691;
# file offset = RVA - 0x1000). 'pattern' is a byte signature used to relocate
# the site on any other build (or on the Linux ELF); '?' bytes are wildcards.


def P(hexstr):
    """'4533c0ba??000000...' -> [0x45,0x33,0xc0,0xba,None,0,0,0,...]
    Each '??' is one wildcard byte; each hex pair is one literal byte."""
    out, i = [], 0
    while i < len(hexstr):
        if hexstr[i] == "?":
            out.append(None)
            i += 2
        else:
            out.append(int(hexstr[i:i + 2], 16))
            i += 2
    return out


SITES = [
    {
        # MenuManager.HostGame AND MenuManager.HostPrivateGame:
        #   xor r8d,r8d ; mov edx,4 ; add rsp,0x28 ; jmp rel32
        # two occurrences (public + private host buttons)
        "name": "MenuManager.HostGame/HostPrivateGame -> CreateRoom(MaxPlayers)",
        "pattern": P("488b094885c974??4533c0ba??0000004883c428e9????????"),
        "expected": 2,
        "rvas": [0x426E9A, 0x426F3A],
    },
    {
        # SteamManager.cvz: xor r9d,r9d ; movzx r8d,dil ; mov edx,4 ; mov rcx,rbx ; call
        "name": "SteamManager.cvz -> CreateLobby(maxMembers)",
        "pattern": P("4533c9440fb6c7ba??000000488bcbe8????????"),
        "expected": 1,
        "rvas": [0x2EB32D],
    },
    {
        # SteamManager.cvy: xor r9d,r9d ; xor r8d,r8d ; mov edx,4 ; mov rcx,rsi ; call
        "name": "SteamManager.cvy -> CreateLobby(maxMembers)",
        "pattern": P("4533c94533c0ba??000000488bcee8????????"),
        "expected": 1,
        "rvas": [0x2EB275],
    },
    {
        # PUNController.cmr: xor r9d,r9d ; xor r8d,r8d ; mov edx,4 ; call rel32
        "name": "PUNController.cmr -> CreateLobby(maxMembers)",
        "pattern": P("488b094885c974??4533c94533c0ba??000000e8????????"),
        "expected": 1,
        "rvas": [0x2BB0AD],
    },
    {
        # PUNController cmj coroutine:
        #   xor r8d,r8d ; mov edx,4 ; cmp [rbx+0x28],r8b ; jne rel8 ; call rel32
        "name": "PUNController cmj coroutine -> CreateRoom(MaxPlayers)",
        "pattern": P("4533c0ba??0000004438432875??e8????????"),
        "expected": 1,
        "rvas": [0x2DDAEA],
    },
]

# index of the 0xBA opcode within each site's pattern
BA_INDEX = {id(s): s["pattern"].index(0xBA) for s in SITES}


# ---------------------------------------------------------------------------
# helpers
# ---------------------------------------------------------------------------

def die(msg):
    print(f"ERROR: {msg}")
    sys.exit(1)


def find_game_dir(explicit=None):
    if explicit:
        if not os.path.isdir(explicit):
            die(f"Game directory not found: {explicit}")
        return explicit
    candidates = []
    for steam in STEAM_DIRS:
        roots = [os.path.join(steam, "steamapps")]
        vdf = os.path.join(steam, "steamapps", "libraryfolders.vdf")
        if os.path.isfile(vdf):
            try:
                with open(vdf, "r", encoding="utf-8", errors="replace") as f:
                    for line in f:
                        line = line.strip()
                        if line.startswith('"path"'):
                            p = line.split('"')[3].replace("\\\\", "\\")
                            roots.append(os.path.join(p, "steamapps"))
            except OSError:
                pass
        for root in roots:
            gd = os.path.join(root, "common", "Nazi Zombies")
            if os.path.isdir(gd):
                candidates.append(gd)
    if not candidates:
        die("Could not auto-detect the game. Pass --game-dir.")
    return candidates[0]


def find_assembly(gamedir):
    for name in ("GameAssembly.dll", "GameAssembly.so"):
        p = os.path.join(gamedir, name)
        if os.path.isfile(p):
            return p
    die(f"No GameAssembly.dll / GameAssembly.so found in {gamedir}")


def matches_at(data, off, pattern):
    if off < 0 or off + len(pattern) > len(data):
        return False
    for j, b in enumerate(pattern):
        if b is not None and data[off + j] != b:
            return False
    return True


def find_all(data, pattern):
    hits, start = [], 0
    while True:
        i = data.find(bytes([pattern[0]]), start)
        if i < 0 or i + len(pattern) > len(data):
            break
        if matches_at(data, i, pattern):
            hits.append(i)
        start = i + 1
    return hits


def locate_sites(data):
    """[(site, [file offsets of the imm32 low byte])]."""
    results = []
    for site in SITES:
        bi = BA_INDEX[id(site)]
        # 1) exact offsets for the verified build: pattern anchors at rva-bi
        imm_offs = []
        exact_ok = True
        for rva in site["rvas"]:
            anchor = rva - 0x1000 - bi
            if matches_at(data, anchor, site["pattern"]):
                imm_offs.append(anchor + bi + 1)
            else:
                exact_ok = False
        if not exact_ok:
            # 2) fall back to a full signature scan
            hits = find_all(data, site["pattern"])
            imm_offs = [h + bi + 1 for h in hits] if len(hits) == site["expected"] else []
        results.append((site, imm_offs))
    return results


# ---------------------------------------------------------------------------
# main
# ---------------------------------------------------------------------------

def main():
    ap = argparse.ArgumentParser(description="Nazi Zombies player-limit patcher")
    ap.add_argument("--game-dir", default=None, help="path to the 'Nazi Zombies' install dir")
    ap.add_argument("--limit", type=int, default=8, help="new player limit (default 8)")
    ap.add_argument("--restore", action="store_true", help="restore the backup")
    ap.add_argument("--verify", action="store_true", help="only show current state")
    ap.add_argument("--dry-run", action="store_true", help="do not write anything")
    args = ap.parse_args()

    if not 2 <= args.limit <= 255:
        die("--limit must be between 2 and 255 (Photon MaxPlayers is a byte)")
    if args.limit > 16:
        print("[!] limits above 16 are allowed but untested; 4 is the designed cap")

    gamedir = find_game_dir(args.game_dir)
    asm = find_assembly(gamedir)
    backup = asm + ".nzpl.bak"

    print(f"Game dir : {gamedir}")
    print(f"Assembly : {asm}")

    if args.restore:
        if not os.path.isfile(backup):
            die("no backup found - nothing to restore "
                "(Steam 'Verify integrity of game files' also restores it)")
        if args.dry_run:
            print(f"[dry-run] would restore {backup} -> {asm}")
        else:
            shutil.copyfile(backup, asm)
            print(f"Restored original from {backup}")
        return

    with open(asm, "rb") as f:
        data = bytearray(f.read())

    results = locate_sites(data)
    missing = [s["name"] for s, offs in results if not offs]
    if missing:
        print("\nThis build does not match the known patterns (game updated?).")
        for m in missing:
            print(f"  missing: {m}")
        die("Refusing to patch. Update the patcher offsets for the new build.")

    print("\nDiscovered patch sites:")
    for site, offs in results:
        for off in offs:
            v = data[off]
            state = "original (4)" if v == 4 else f"patched ({v})"
            print(f"  {site['name']}")
            print(f"    offset 0x{off:08X}: mov edx,{v:<3} -> {state}")

    if args.verify:
        return

    if all(data[off] == args.limit for _, offs in results for off in offs):
        print(f"\nAll sites already at {args.limit} - nothing to do.")
        return

    if args.dry_run:
        print(f"\n[dry-run] would patch all sites to {args.limit} (backup: {backup})")
        return

    # keep only the pristine first backup
    if not os.path.isfile(backup):
        shutil.copyfile(asm, backup)
        print(f"\nBackup written: {backup}")
    else:
        print(f"\nBackup already exists: {backup} (not overwritten)")

    for site, offs in results:
        for off in offs:
            data[off] = args.limit

    with open(asm, "wb") as f:
        f.write(data)

    # verify after writing
    with open(asm, "rb") as f:
        check = f.read()
    bad = [off for _, offs in results for off in offs if check[off] != args.limit]
    if bad:
        die(f"verification FAILED at {[hex(o) for o in bad]} - restore the backup!")

    total = sum(len(offs) for _, offs in results)
    print(f"\nOK: player limit patched to {args.limit} at {total} site(s).")
    print("Only the HOST needs this patch; everyone else can join unmodded.")
    print("See README.md for gameplay caveats above 4 players.")


if __name__ == "__main__":
    main()
