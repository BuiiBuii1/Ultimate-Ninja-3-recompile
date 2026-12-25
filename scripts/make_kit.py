#!/usr/bin/env python3
"""Puts the version for others together: everything to build the game from one's own disc, and nothing of the game.

  python scripts/make_kit.py 0.3        -> dist/Ultimate-Ninja-3-Recomp/ and Ultimate-Ninja-3-Recomp-v0.3-Windows-x64.zip
"""
import os
import re
import shutil
import subprocess
import sys
import zipfile
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
OUT = ROOT / "dist" / "Ultimate-Ninja-3-Recomp"
SOURCES = ("host", "runtime", "menu", "recomp", "scripts", "patches", "launcher", "server", "cmake", "steam")
FILES = ("LICENSE", "CREDITS.md", "CMakeLists.txt", "Play UN3.cmd", "docs/licenses.md", ".gitignore", "recomplauncher.json")   # recomplauncher.json: at the top of every release
OTHERS = ("scripts/ntsc_ccs.py", "scripts/gt4_core.py", "scripts/dev/", "scripts/android/", "scripts/build_web.sh", "scripts/serve.py")   # for other games and systems
STEAM = ("steam/public/steam/steam_api_flat.h", "steam/redistributable_bin/win64/steam_api64.dll")   # our own header; the DLL Valve allows
RUNNER = ("pcsx2-gsrunner.exe", "SDL3.dll", "dxcompiler.dll", "freetype.dll", "jpeg62.dll", "libpng16.dll", "libsharpyuv.dll", "libwebp.dll",
          "lz4.dll", "plutosvg.dll", "plutovg.dll", "ryml.dll", "z.dll", "zstd.dll")
PYTHON = ("python.exe", "python3.dll", "python311.dll", "vcruntime140.dll", "vcruntime140_1.dll", "LICENSE.txt")
NOT_PYTHON = ("test", "tests", "site-packages", "idlelib", "tkinter", "turtledemo", "ensurepip", "lib2to3", "__pycache__", "pydoc_data", "venv")


def copy(src, to):
    to = OUT / to
    to.parent.mkdir(parents=True, exist_ok=True)
    shutil.copy2(src, to)


def tree(src, to, skip=()):
    shutil.copytree(src, OUT / to, ignore=lambda d, names: [n for n in names if n in skip or n.endswith((".pdb", ".pyc", ".patch-orig"))], dirs_exist_ok=True)


def git(*args, cwd=ROOT):
    return subprocess.run(["git", *args], cwd=cwd, check=True, capture_output=True, text=True).stdout


def check():
    """Nothing private and nothing of the game may be inside."""
    bad = []
    names = re.compile(r"(\.(iso|ps2|state|bin|ppm|log|dmp|pdb|psu)$)|ps2run|SLUS_|(^|/)generated/|launcher/art/|steam_api|steamworks|launcher\.ini|iso_path|last_run", re.I)
    user = os.environ.get("USERNAME", "")
    words = [w for w in {user, Path.home().name} if len(w) > 3]
    needles = [n for w in words for n in (w.encode(), w.encode("utf-16-le"))]
    # samples of the game's program: 32 bytes every 4 KB, without the dull ones
    samples = set()
    for elf in (ROOT / "games/un3/disc").glob("SLUS_*"):
        data = elf.read_bytes()
        samples |= {data[i:i + 32] for i in range(0, len(data) - 32, 4096) if len(set(data[i:i + 32])) > 12}
    # the game contains the CRC-32 table of zlib, like half of all programs
    table = b""
    for n in range(256):
        for _ in range(8):
            n = (n >> 1) ^ (0xEDB88320 if n & 1 else 0)
        table += n.to_bytes(4, "little")
    samples = {s for s in samples if s not in table}
    if not samples:
        bad.append("the game's program was not there to compare with")
    count = 0
    for f in OUT.rglob("*"):
        if not f.is_file():
            continue
        rel = f.relative_to(OUT).as_posix()
        if rel.startswith((".git/", "toolchain/zig/", "toolchain/python/")):
            continue
        count += 1
        if names.search(rel) and rel not in STEAM:
            bad.append("file " + rel)
        data = f.read_bytes()
        bad += ["name of this PC's user in " + rel for n in needles if n in data][:1]
        if any(data.find(s) >= 0 for s in samples):
            bad.append("part of the game's program in " + rel)
    return count, len(samples), bad


def main():
    version = [a for a in sys.argv[1:] if re.fullmatch(r"\d+(\.\d+)+", a)]
    if not version and "--no-zip" not in sys.argv:
        raise SystemExit("which version? for example: make_kit.py 0.3")
    if OUT.exists():
        shutil.rmtree(OUT)
    tracked = [f for f in git("ls-files").splitlines()]
    dirty = [l for l in git("status", "--porcelain").splitlines() if not l.endswith("third_party/pcsx2")]
    if dirty and "--dirty" not in sys.argv:
        print("commit first, so that everybody knows what is in the kit:\n" + "\n".join(dirty[:10]))
        return 1
    for f in tracked:
        if (f.split("/")[0] in SOURCES or f in FILES) and not f.startswith(OTHERS):
            copy(ROOT / f, f)
    copy(ROOT / "docs/tester-kit.md", "README.md")
    copy(ROOT / "third_party/steamworks/sdk/redistributable_bin/win64/steam_api64.dll", STEAM[1])
    gekko = ROOT / "third_party/GekkoNet"
    for f in git("ls-files", cwd=gekko).splitlines():
        if f.startswith(("GekkoLib/src/", "GekkoLib/include/", "GekkoLib/thirdparty/zpp/")) or f.startswith("LICENSE"):
            copy(gekko / f, "third_party/GekkoNet/" + f)
    tools = ROOT / "toolchain"
    tree(tools / "zig", "toolchain/zig", ("doc",))
    tree(tools / "sdl2", "toolchain/sdl2", ("docs", "cmake"))
    tree(tools / "wgpu-native", "toolchain/wgpu-native")
    tree(tools / "zlib", "toolchain/zlib")
    for name in ("eerecomp.exe", "vurecomp.exe"):
        copy(tools / "bin" / name, "toolchain/bin/" + name)
    python = Path(sys.base_prefix)
    if sys.version_info[:2] != (3, 11):
        raise SystemExit("run this with Python 3.11, it goes into the kit")
    for name in PYTHON:
        copy(python / name, "toolchain/python/" + name)
    tree(python / "Lib", "toolchain/python/Lib", NOT_PYTHON)
    tree(python / "DLLs", "toolchain/python/DLLs", ("_tkinter.pyd", "tcl86t.dll", "tk86t.dll", "py.ico", "pyc.ico", "pyd.ico"))
    runner = ROOT / "build/native-un3/gsdx"
    for name in RUNNER:
        copy(runner / name, "build/native-un3/gsdx/" + name)
    tree(runner / "resources", "build/native-un3/gsdx/resources")
    tree(runner / "D3D12", "build/native-un3/gsdx/D3D12", ("d3d12SDKLayers.dll",))
    (OUT / "build/native-un3/gsdx/portable.ini").write_text("")
    revision = git("rev-parse", "HEAD", cwd=ROOT / "third_party/pcsx2").strip()
    (OUT / "build/native-un3/gsdx/SOURCE.txt").write_text(
        "pcsx2-gsrunner.exe is made from PCSX2 (GPL-3.0, see COPYING.GPLv3).\nSource: https://github.com/PCSX2/pcsx2 at " + revision +
        "\nplus patches/pcsx2-un3-all.patch. Build: scripts/build_gsdx_backend_win.ps1\n")
    copy(ROOT / "third_party/pcsx2/COPYING.GPLv3", "build/native-un3/gsdx/COPYING.GPLv3")
    deps = tools / "dl/deps/deps/licenses"
    if deps.is_dir():
        tree(deps, "build/native-un3/gsdx/licenses")
    crt = sorted(Path("C:/").glob("Program Files*/Microsoft Visual Studio/2022/*/VC/Redist/MSVC/*/x64/Microsoft.VC143.CRT"))
    if not crt:
        raise SystemExit("Microsoft's redistributable C++ runtime was not found")
    for name in ("msvcp140.dll", "vcruntime140.dll", "vcruntime140_1.dll"):
        copy(crt[-1] / name, "build/native-un3/gsdx/" + name)
    copy(ROOT / "build/server/un3-server.exe", "build/server/un3-server.exe")
    for name in ("un3-server-x86_64", "un3-server-aarch64"):
        copy(ROOT / "server/deploy" / name, "server/deploy/" + name)
    (OUT / "games/un3").mkdir(parents=True, exist_ok=True)
    copy(ROOT / "games/un3/entries.txt", "games/un3/entries.txt")   # addresses the translator cannot find by itself
    made = subprocess.run(["cmd", "/c", str(ROOT / "launcher/build.cmd"), str(OUT / "UN3Launcher.exe"), r"launcher\plain.ico"], cwd=ROOT, capture_output=True, text=True)
    if not (OUT / "UN3Launcher.exe").is_file():
        raise SystemExit(made.stdout + made.stderr)
    count, samples, bad = check()
    print("checked %d files against %d samples of the game: %s" % (count, samples, "clean" if not bad else "NOT CLEAN"))
    if bad:
        print("\n".join(bad[:30]))
        return 1
    if "--no-zip" not in sys.argv:
        target = OUT.with_name("%s-v%s-Windows-x64.zip" % (OUT.name, version[0]))
        with zipfile.ZipFile(target, "w", zipfile.ZIP_DEFLATED, compresslevel=6) as z:
            for f in sorted(OUT.rglob("*")):
                if f.is_file():
                    z.write(f, OUT.name + "/" + f.relative_to(OUT).as_posix())
        print("%s, %.0f MB" % (target, target.stat().st_size / 1048576))
    return 0


if __name__ == "__main__":
    sys.exit(main())
