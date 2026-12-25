#!/usr/bin/env python3
"""Puts the public source together: the code this game is built from, without pictures and without anything of the game.

  python scripts/make_source.py <folder>      an empty folder, or the clone of the public repository
"""
import re
import shutil
import subprocess
import sys
from pathlib import Path

import make_kit

ROOT = make_kit.ROOT
# left out: android/ and assets/ (another game's app, with its pictures), web/, config/ and the documents about that game
KEEP = set(make_kit.FILES) | {"CREDITS.md", "docs/tester-kit.md", ".gitmodules"}
MODULES = ("third_party/pcsx2", "third_party/GekkoNet")
MORE = """
## The source

Everything the game is built with is in this repository, except what other projects publish themselves:

- `third_party/GekkoNet` and `third_party/pcsx2` are links to their own repositories: `git submodule update --init third_party/GekkoNet`. PCSX2 is only needed to build `pcsx2-gsrunner.exe` yourself: apply `patches/pcsx2-un3-all.patch`, then run `scripts/build_gsdx_backend_win.ps1`.
- The compiler (Zig 0.14.1), Python, SDL2, wgpu-native, zlib and Valve's `steam_api64.dll` are in the release: copy its folders `toolchain`, `steam` and `build` into the clone.

Then `launcher\\build.cmd` makes `UN3Launcher.exe`, and **INSTALL** in it builds the game from your disc. `scripts/make_kit.py <version>` makes the release.

| Folder | What is in it |
| --- | --- |
| `recomp` | the translators: PlayStation 2 machine code to C++ (`eerecomp`, `vurecomp`) |
| `runtime`, `host`, `menu` | the console around it: graphics, sound, disc, memory card, rollback online play |
| `launcher` | the launcher for Windows |
| `server` | the server for playing online without Steam |
| `scripts` | building and packaging |

This is a port of [NUN5-Recomp](https://github.com/gmmelo127/NUN5-Recomp) by Samir Nuri to this game. Its Android, Linux and web versions are not part of this one: find them there.

"""


def main():
    if len(sys.argv) != 2:
        raise SystemExit(__doc__)
    out = Path(sys.argv[1]).resolve()
    dirty = [l for l in make_kit.git("status", "--porcelain").splitlines() if not l.endswith("third_party/pcsx2")]
    if dirty:
        raise SystemExit("commit first:\n" + "\n".join(dirty[:10]))
    out.mkdir(parents=True, exist_ok=True)
    left = [p for p in out.iterdir() if p.name != ".git"]
    if left and not (out / ".git").exists():
        raise SystemExit("not empty, and not a clone: %s" % out)
    for p in left:
        shutil.rmtree(p) if p.is_dir() else p.unlink()
    make_kit.OUT = out
    for f in make_kit.git("ls-files").splitlines():
        if f not in MODULES and (f.split("/")[0] in make_kit.SOURCES or f in KEEP) and not f.startswith(make_kit.OTHERS):
            make_kit.copy(ROOT / f, f)
    make_kit.copy(ROOT / "games/un3/entries.txt", "games/un3/entries.txt")
    ignore = (out / ".gitignore").read_text(encoding="utf-8").replace("/games/\n", "/games/*\n!/games/un3/\n/games/un3/*\n!/games/un3/entries.txt\n")
    (out / ".gitignore").write_text(ignore, encoding="utf-8", newline="\n")
    readme = (ROOT / "docs/tester-kit.md").read_text(encoding="utf-8")
    readme = readme.replace("This download contains", "This project contains", 1).replace("## Licences\n", MORE.lstrip("\n") + "## Licences\n", 1)
    readme = readme.replace("1. Unpack the whole zip", "1. Download the zip from the [newest release](https://github.com/BuiiBuii1/Ultimate-Ninja-3-recompile/releases/latest) and unpack all of it", 1)
    (out / "README.md").write_text(readme, encoding="utf-8", newline="\n")
    count, samples, bad = make_kit.check()
    bad += ["picture " + f.relative_to(out).as_posix() for f in out.rglob("*") if ".git" not in f.parts and re.search(r"\.(png|jpe?g|ico|bmp|gif)$", f.name, re.I) and f.name != "plain.ico"]
    print("checked %d files against %d samples of the game: %s" % (count, samples, "clean" if not bad else "NOT CLEAN"))
    print("\n".join(bad[:30]))
    for m in MODULES:
        print("submodule %s %s" % (m, subprocess.run(["git", "rev-parse", "HEAD"], cwd=ROOT / m, check=True, capture_output=True, text=True).stdout.strip()))
    return 1 if bad else 0


if __name__ == "__main__":
    sys.exit(main())
