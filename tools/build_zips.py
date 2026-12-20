#!/usr/bin/env python3
"""Build the distributable client pack and update zip.

Produces, in ``dist/``:

  NZMorePlayers-client-win-x64.zip     full Windows pack
                                       (Linux players use this through Proton)
  NZMorePlayers-update-<version>.zip   plugin-only update
  SHA256SUMS.txt                       checksums for both

Zip entries use forward slashes and preserve file timestamps.

Usage:
    python tools/build_zips.py [--version X.Y.Z]
"""

from __future__ import annotations

import argparse
import hashlib
import os
import re
import sys
import time
import zipfile

REPO_ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
DIST = os.path.join(REPO_ROOT, "dist")
PLUGIN_SOURCE = os.path.join(REPO_ROOT, "plugin", "MorePlayersPlugin.cs")

PACKS = [
    ("BepInEx-win", "NZMorePlayers-client-win-x64.zip"),
]


def detect_version() -> str:
    with open(PLUGIN_SOURCE, encoding="utf-8") as f:
        m = re.search(r'PluginVersion\s*=\s*"([^"]+)"', f.read())
    if not m:
        sys.exit("could not detect PluginVersion in plugin/MorePlayersPlugin.cs")
    return m.group(1)


def build(folder: str, zip_path: str) -> None:
    src = os.path.join(DIST, folder)
    if not os.path.isdir(src):
        sys.exit(f"missing pack directory: {src}")
    if os.path.exists(zip_path):
        os.remove(zip_path)

    count = 0
    with zipfile.ZipFile(zip_path, "w", zipfile.ZIP_DEFLATED, compresslevel=6) as z:
        for base, dirs, files in os.walk(src):
            dirs.sort()
            for name in sorted(files):
                full = os.path.join(base, name)
                arc = os.path.relpath(full, src).replace("\\", "/")
                st = os.stat(full)
                info = zipfile.ZipInfo(arc, date_time=time.localtime(st.st_mtime)[:6])
                info.compress_type = zipfile.ZIP_DEFLATED
                info.external_attr = 0o644 << 16
                with open(full, "rb") as f:
                    z.writestr(info, f.read())
                count += 1
    print(f"{os.path.basename(zip_path)}: {count} files, "
          f"{os.path.getsize(zip_path) / 1048576:.2f} MB")


def build_update(version: str) -> str:
    """Plugin-only update zip, laid out like the game folder."""
    src = os.path.join(DIST, "update")
    dll = os.path.join(src, "BepInEx", "plugins", "NZMorePlayers.dll")
    if not os.path.isfile(dll):
        sys.exit(f"missing update payload: {dll}")

    out = os.path.join(DIST, f"NZMorePlayers-update-{version}.zip")
    if os.path.exists(out):
        os.remove(out)
    with zipfile.ZipFile(out, "w", zipfile.ZIP_DEFLATED) as z:
        info = zipfile.ZipInfo("BepInEx/plugins/NZMorePlayers.dll")
        info.compress_type = zipfile.ZIP_DEFLATED
        info.external_attr = 0o644 << 16
        with open(dll, "rb") as f:
            z.writestr(info, f.read())
    print(f"{os.path.basename(out)}: {os.path.getsize(out)} bytes")
    return out


def verify(zip_paths: list[str]) -> None:
    update_dll = os.path.join(DIST, "update", "BepInEx", "plugins", "NZMorePlayers.dll")
    with open(update_dll, "rb") as f:
        expected = hashlib.sha256(f.read()).hexdigest()
    for zp in zip_paths:
        with zipfile.ZipFile(zp) as z:
            names = z.namelist()
            bad = [n for n in names if "\\" in n]
            if bad:
                sys.exit(f"{zp}: {len(bad)} backslash entries (e.g. {bad[0]})")
            if "BepInEx/plugins/NZMorePlayers.dll" not in names:
                sys.exit(f"{zp}: missing BepInEx/plugins/NZMorePlayers.dll")
            actual = hashlib.sha256(z.read("BepInEx/plugins/NZMorePlayers.dll")).hexdigest()
            if actual != expected:
                sys.exit(f"{zp}: NZMorePlayers.dll ({actual[:16]}) does not match "
                         f"the built plugin ({expected[:16]}) - run package-release.ps1")
            if zp.endswith("client-win-x64.zip"):
                for required in ("winhttp.dll", "doorstop_config.ini", "BepInEx/core/BepInEx.Core.dll"):
                    if required not in names:
                        sys.exit(f"{zp}: missing {required}")
    print("verified: forward-slash entries, matching plugin dll, Windows pack complete")


def write_checksums(paths: list[str]) -> None:
    out = os.path.join(DIST, "SHA256SUMS.txt")
    lines = []
    for p in paths:
        h = hashlib.sha256()
        with open(p, "rb") as f:
            for chunk in iter(lambda: f.read(1 << 20), b""):
                h.update(chunk)
        lines.append(f"{h.hexdigest()}  {os.path.basename(p)}")
    with open(out, "w", encoding="utf-8", newline="\n") as f:
        f.write("\n".join(lines) + "\n")
    print(f"wrote {os.path.basename(out)} ({len(lines)} files)")


def main() -> None:
    ap = argparse.ArgumentParser()
    ap.add_argument("--version", default=None,
                    help="release version (default: read from the plugin source)")
    args = ap.parse_args()
    version = args.version or detect_version()

    zips = []
    for folder, name in PACKS:
        zp = os.path.join(DIST, name)
        build(folder, zp)
        zips.append(zp)
    zips.append(build_update(version))

    verify(zips)
    write_checksums(zips)
    print(f"\nrelease assets ready for v{version} in {DIST}")


if __name__ == "__main__":
    main()
