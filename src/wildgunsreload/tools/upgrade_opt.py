#!/usr/bin/env python3
"""In-place v4 managed + Android D-Pad InputManager upgrade for existing Wild Guns Reloaded installations."""
import hashlib
import os
import shutil
import struct
import subprocess
import sys
import tarfile
import tempfile
import zipfile
from pathlib import Path
from typing import Tuple

ASM_ENTRY = "assets/bin/Data/Managed/Assembly-CSharp.dll"
HELPER_ENTRY = "assets/bin/Data/Managed/WildGunsLocal.dll"
GGM_ENTRY = "assets/bin/Data/globalgamemanagers"
RECIPE_TAG = b"wildguns-opt-v4-dpad-bossfix"


def sha256_bytes(data: bytes) -> str:
    return hashlib.sha256(data).hexdigest()


def write_opt_marker(game, opt_hash):
    marker = game / ".opt_v4_state.sha256"
    pending = marker.with_suffix(".part")
    pending.write_text(opt_hash + "\n", encoding="utf-8")
    pending.replace(marker)


def patch_ggm_dpad(ggm_bytes: bytes) -> Tuple[bytes, int]:
    """Fix Windows XInput hat axes (5/6) -> Android AXIS_HAT_X/Y (4/5 inv=1) for Horizontal/Vertical & P1..P4."""
    buf = bytearray(ggm_bytes)

    def read_str(b: bytearray, off: int) -> Tuple[str, int]:
        n = struct.unpack_from("<I", b, off)[0]
        if n > 200:
            raise ValueError("bad len")
        s = b[off + 4 : off + 4 + n].decode("utf-8", "replace")
        return s, off + 4 + ((n + 3) & ~3)

    patched = 0
    targets = [
        ("Horizontal", 5, 4, 0), ("Vertical", 6, 5, 1),
        ("P1 Horizontal", 5, 4, 0), ("P1 Vertical", 6, 5, 1),
        ("P2 Horizontal", 5, 4, 0), ("P2 Vertical", 6, 5, 1),
        ("P3 Horizontal", 5, 4, 0), ("P3 Vertical", 6, 5, 1),
        ("P4 Horizontal", 5, 4, 0), ("P4 Vertical", 6, 5, 1),
    ]
    for tname, old_axis, new_axis, new_inv in targets:
        raw = tname.encode("ascii")
        padded = raw + b"\x00" * ((4 - (len(raw) % 4)) % 4)
        needle = struct.pack("<I", len(raw)) + padded
        pos = 0
        while True:
            i = buf.find(needle, pos)
            if i < 0:
                break
            pos = i + 4
            try:
                name, o2 = read_str(buf, i)
                if name != tname:
                    continue
                for _ in range(6):
                    _, o2 = read_str(buf, o2)
                o2 += 12  # gravity, dead, sensitivity
                inv_off = o2 + 1
                o2 += 4   # snap, invert, pad2
                typ_off = o2
                typ, axis, joy = struct.unpack_from("<iii", buf, o2)
                if typ == 2 and axis == old_axis and 0 <= joy <= 4:
                    struct.pack_into("<B", buf, inv_off, new_inv)
                    struct.pack_into("<i", buf, typ_off + 4, new_axis)
                    patched += 1
            except Exception:
                continue
    return bytes(buf), patched


def main() -> int:
    if len(sys.argv) != 2:
        return 0
    root = Path(sys.argv[1]).resolve()
    apk_path = root / "game" / "wildguns.apk"
    managed_dir = root / "tools" / "managed"
    helper_src = managed_dir / "WildGunsLocal.dll"
    patcher_dll = managed_dir / "PatchManaged.dll"
    dotnet_tar = root / "tools" / "dotnet-runtime.tar.gz"
    if not (apk_path.is_file() and helper_src.is_file() and patcher_dll.is_file() and dotnet_tar.is_file()):
        return 0

    want_helper = helper_src.read_bytes()
    want_patcher = patcher_dll.read_bytes()
    want_hash = sha256_bytes(RECIPE_TAG + want_helper + want_patcher)
    marker = root / "game" / ".opt_v4_state.sha256"
    if marker.is_file() and marker.read_text(encoding="utf-8").strip() == want_hash:
        return 0

    with zipfile.ZipFile(apk_path, "r") as zf:
        cur_asm = zf.read(ASM_ENTRY)
        cur_ggm = zf.read(GGM_ENTRY)

    print("[wildguns/opt] Updating managed assemblies + D-Pad InputManager inside wildguns.apk to v4...", flush=True)
    work = Path(tempfile.mkdtemp(prefix="wg_opt_"))
    try:
        dotnet_dir = work / "dotnet"
        dotnet_dir.mkdir()
        with tarfile.open(dotnet_tar, "r:gz") as tf:
            tf.extractall(dotnet_dir)
        asm_in = work / "Assembly-CSharp.in.dll"
        asm_out = work / "Assembly-CSharp.out.dll"
        asm_in.write_bytes(cur_asm)
        env = dict(
            os.environ,
            DOTNET_SYSTEM_GLOBALIZATION_INVARIANT="1",
            DOTNET_CLI_TELEMETRY_OPTOUT="1",
            DOTNET_NOLOGO="1",
            DOTNET_CLI_HOME=str(work),
        )
        subprocess.run(
            [str(dotnet_dir / "dotnet"), str(patcher_dll), str(asm_in), str(helper_src), str(asm_out)],
            env=env,
            check=True,
        )
        new_asm = asm_out.read_bytes()
        new_ggm, n_axes = patch_ggm_dpad(cur_ggm)
        print(f"[wildguns/opt] InputManager D-Pad hat axes patched: {n_axes}", flush=True)

        tmp_apk = apk_path.with_suffix(".apk.next")
        rep = {ASM_ENTRY: new_asm, HELPER_ENTRY: want_helper, GGM_ENTRY: new_ggm}
        with zipfile.ZipFile(apk_path, "r") as zin, zipfile.ZipFile(tmp_apk, "w") as zout:
            expected = len(zin.infolist())
            for info in zin.infolist():
                if info.filename in rep:
                    ni = zipfile.ZipInfo(info.filename, date_time=info.date_time)
                    ni.compress_type = info.compress_type
                    zout.writestr(ni, rep[info.filename])
                else:
                    zout.writestr(info, zin.read(info.filename))
        with zipfile.ZipFile(tmp_apk, "r") as zchk:
            if len(zchk.infolist()) != expected or zchk.testzip() is not None:
                raise RuntimeError("Integrity check failed on upgraded APK")
        os.replace(tmp_apk, apk_path)
        write_opt_marker(root / "game", want_hash)
        old_marker = root / "game" / ".opt_v3_helper.sha256"
        if old_marker.is_file():
            try:
                old_marker.unlink()
            except OSError:
                pass
        print("[wildguns/opt] wildguns.apk upgraded to v4 cleanly.", flush=True)
    finally:
        shutil.rmtree(work, ignore_errors=True)
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
