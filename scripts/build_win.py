#!/usr/bin/env python3
"""Build the native Windows runner without CMake or a Unix shell.

The release toolchain ships Zig as its C++ compiler. This script compiles the
runtime, the SDL2 window host and the generated game units with
`zig c++ -target x86_64-windows-gnu`, links ps2run.exe and copies the SDL2,
SDL3 and wgpu-native DLLs next to it.

  build_win.py --root <repo> --generated <dir> --out <dir> --zig <zig.exe>
               --sdl2 <sdl2 package> --wgpu <wgpu-native package>
               [--jobs N] [--clean]

It is incremental: an object is rebuilt only when its source or the compiler
flags change, so a runtime fix does not recompile the whole game.
"""
import argparse
import concurrent.futures
import hashlib
import json
import os
import shutil
import subprocess
import sys
from pathlib import Path

RUNTIME_SOURCES = [
    "runtime/src/memory.cpp", "runtime/src/dispatch.cpp", "runtime/src/system.cpp",
    "runtime/src/kernel.cpp", "runtime/src/hw.cpp", "runtime/src/cop.cpp",
    "runtime/src/disc.cpp", "runtime/src/dmac.cpp", "runtime/src/vif.cpp",
    "runtime/src/vu_micro.cpp", "runtime/src/vu_arena.cpp", "runtime/src/rollback.cpp", "runtime/src/rollback_net.cpp", "runtime/src/rollback_steam.cpp", "runtime/src/vu_jit.cpp", "runtime/src/vu_jit_web.cpp",
    "runtime/src/ipu/ipu.cpp", "runtime/src/gs/gs.cpp", "runtime/src/gs/gif.cpp",
    "runtime/src/gsdump.cpp", "runtime/src/gs/queue.cpp", "runtime/src/gs/raster.cpp",
    "runtime/src/iop/cpu.cpp", "runtime/src/iop/kernel.cpp", "runtime/src/iop/libs.cpp",
    "runtime/src/iop/hw.cpp", "runtime/src/iop/spu2.cpp", "runtime/src/iop/sio2.cpp",
    "runtime/src/iop/io.cpp", "runtime/src/iop/cdvd.cpp", "runtime/src/iop/sif.cpp",
    "runtime/src/iop/cdvdfsv.cpp", "runtime/src/menu/recomp_menu.cpp",
    "runtime/src/menu/game_settings.cpp", "runtime/src/menu/menu_overlay.cpp",
    "runtime/src/gs/gpu/gpu.cpp", "runtime/src/gs/gsdx_ipc.cpp", "host/main.cpp", "host/window.cpp",
]

SYSTEM_LIBS = ["user32", "gdi32", "ole32", "shell32", "ws2_32", "dxgi", "d3d12",
               "bcrypt", "ntdll", "psapi"]


def embed(root: Path, source: str, name: str, out: Path) -> None:
    text = (root / source).read_text()
    out.write_text('extern const char %s[];\nconst char %s[] = R"WGSL(%s)WGSL";\n' % (name, name, text))


def compile_one(job):
    zig, flags, src, obj, log = job
    obj.parent.mkdir(parents=True, exist_ok=True)
    if str(src).endswith(".c"):
        flags = ["-O2"] + [f for i, f in enumerate(flags) if f.startswith("-march") or f == "-I" or (i and flags[i - 1] == "-I")]
        cmd = [zig, "cc", "-target", "x86_64-windows-gnu", *flags, "-c", str(src), "-o", str(obj)]
    else:
        cmd = [zig, "c++", "-target", "x86_64-windows-gnu", *flags, "-c", str(src), "-o", str(obj)]
    proc = subprocess.run(cmd, stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True)
    if proc.returncode != 0:
        return str(src), proc.stdout
    return str(src), None


def main() -> int:
    parser = argparse.ArgumentParser()
    parser.add_argument("--root", required=True)
    parser.add_argument("--generated", required=True)
    parser.add_argument("--out", required=True)
    parser.add_argument("--zig", required=True)
    parser.add_argument("--sdl2", required=True)
    parser.add_argument("--wgpu", required=True)
    parser.add_argument("--jobs", type=int, default=min(4, os.cpu_count() or 4))
    # not "native": sums come out a little differently with other instructions, and online both games must agree to the last bit
    parser.add_argument("--march", default="haswell", help="CPU baseline; the same for everybody who plays together")
    parser.add_argument("--clean", action="store_true")
    args = parser.parse_args()

    root = Path(args.root).resolve()
    generated = Path(args.generated).resolve()
    out = Path(args.out).resolve()
    zig = str(Path(args.zig).resolve())
    sdl = Path(args.sdl2).resolve()
    wgpu = Path(args.wgpu).resolve()
    objdir = out / "obj"
    if args.clean:
        shutil.rmtree(objdir, ignore_errors=True)
    out.mkdir(parents=True, exist_ok=True)
    objdir.mkdir(parents=True, exist_ok=True)
    embed(root, "runtime/src/gs/gpu/gs.wgsl", "kGsShader", out / "gs_wgsl.cpp")
    embed(root, "runtime/src/gs/gpu/blit.wgsl", "kBlitShader", out / "blit_wgsl.cpp")
    embed(root, "runtime/src/gs/gpu/hw.wgsl", "kHwShader", out / "hw_wgsl.cpp")

    sources = [root / s for s in RUNTIME_SOURCES]
    # zlib (compressed save states): the official source, unpacked into toolchain/zlib
    zlib = root / "toolchain" / "zlib"
    sources += [zlib / (n + ".c") for n in ("adler32", "compress", "crc32", "deflate", "inffast", "inflate", "inftrees", "trees", "uncompr", "zutil")]
    sources += [out / "gs_wgsl.cpp", out / "blit_wgsl.cpp", out / "hw_wgsl.cpp"]
    gekko = root / "third_party/GekkoNet/GekkoLib"   # rollback sessions (BSD 2-Clause)
    sources += sorted((gekko / "src").glob("*.cpp"))
    steamworks = root / "third_party/steamworks/sdk"  # optional; from Valve, not to be passed on with the sources
    if not (steamworks / "public").is_dir():
        steamworks = root / "steam"   # our own list of the calls, and the DLL that may be passed on
    # vurecomp.cpp is the tool source, not the game runtime; CMake only
    # links it lazily, but an explicit object list would duplicate main().
    sources += [p for p in sorted(generated.glob("*.cpp")) if p.name != "vurecomp.cpp"]
    flags = [
        "-std=c++20", "-O3", "-march=" + args.march, "-DNDEBUG", "-DPS2_GPU", "-DPS2_WINDOW", "-DSDL_MAIN_HANDLED",
        "-I", str(root / "runtime/include"), "-I", str(root / "runtime/src"),
        "-I", str(root / "menu"), "-I", str(root / "runtime/src/menu"),
        "-I", str(root / "runtime/src/gs/gpu"),
        "-I", str(zlib),
        "-I", str(generated), "-I", str(sdl / "include"), "-I", str(wgpu / "include"),
        "-Wall", "-Wextra", "-Wno-unused-label", "-Wno-unused-variable",
        "-Wno-unused-parameter", "-Wno-unused-function",
    ]
    digest = hashlib.sha256((" ".join(flags) + "|" + zig).encode()).hexdigest()[:16]
    jobs = []
    manifest = {}
    for src in sources:
        if not src.is_file():
            print("missing source", src, file=sys.stderr)
            return 1
        key = hashlib.sha256(str(src).encode()).hexdigest()[:16]
        obj = objdir / (key + ".o")
        stamp = obj.with_suffix(".stamp")
        # Hash the content, not the mtime: translate()/retime rewrite every
        # generated unit even when its text did not change, and an mtime-based
        # stamp then recompiles all 1500+ units on every install.
        src_hash = hashlib.sha256(src.read_bytes()).hexdigest()
        sig = "%s|%s|%s" % (digest, src_hash, src)
        if src.name == "rollback_steam.cpp":
            sig += "|" + str(steamworks)
        old = stamp.read_text() if stamp.is_file() else ""
        manifest[str(src)] = sig
        if old != sig or not obj.is_file():
            own = ["-I", str(gekko / "include")] if src.name == "rollback.cpp" else ["-DGEKKONET_STATIC", "-DGEKKONET_NO_ASIO", "-w", "-I", str(gekko / "include"),
                   "-I", str(gekko / "include/private"), "-I", str(gekko / "thirdparty")] if gekko in src.parents else []
            if src.name == "rollback_steam.cpp" and (steamworks / "public").is_dir():
                own = ["-DPS2_STEAM", "-w", "-isystem", str(steamworks / "public")]
            jobs.append((zig, flags + own, src, obj, stamp))

    print("building %d/%d objects with %d jobs" % (len(jobs), len(sources), args.jobs))
    failures = []
    done = 0
    with concurrent.futures.ThreadPoolExecutor(max_workers=max(1, args.jobs)) as pool:
        futures = {pool.submit(compile_one, job): job for job in jobs}
        for future in concurrent.futures.as_completed(futures):
            src, error = future.result()
            done += 1
            if error:
                failures.append((src, error))
                print("FAILED", src, file=sys.stderr)
            elif done % 50 == 0 or done == len(jobs):
                print("  %d/%d" % (done, len(jobs)), flush=True)
    if failures:
        for src, error in failures[:5]:
            print("\n--- %s ---\n%s" % (src, error[-4000:]), file=sys.stderr)
        print("%d object(s) failed" % len(failures), file=sys.stderr)
        return 1
    for job in jobs:
        job[4].write_text(manifest[str(job[2])])

    objects = []
    for src in sources:
        key = hashlib.sha256(str(src).encode()).hexdigest()[:16]
        objects.append(objdir / (key + ".o"))
    rsp = out / "objects.rsp"
    rsp.write_text("\n".join('"%s"' % str(o) for o in objects) + "\n")
    exe = out / "ps2run.exe"
    link = [zig, "c++", "-target", "x86_64-windows-gnu", "-o", str(exe), "@" + str(rsp),
            str(sdl / "lib/x64/SDL2.lib"), str(wgpu / "lib/libwgpu_native.dll.a")]
    for lib in SYSTEM_LIBS:
        link += ["-l" + lib]
    print("linking", exe.name)
    proc = subprocess.run(link, stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True)
    if proc.returncode != 0:
        print(proc.stdout[-8000:], file=sys.stderr)
        return 1
    for name, source in (("SDL2.dll", sdl / "lib/x64/SDL2.dll"),
                         ("SDL3.dll", sdl / "lib/x64/SDL3.dll"),
                         ("steam_api64.dll", steamworks / "redistributable_bin/win64/steam_api64.dll"),
                         ("wgpu_native.dll", wgpu / "lib/wgpu_native.dll"),
                         # The wgpu DX12 presentation uses DXC; FXC hangs on
                         # this game's WGSL shaders (DirectX 12 API option).
                         ("dxcompiler.dll", wgpu / "lib/dxcompiler.dll")):
        if source.is_file():
            shutil.copy2(source, out / name)
    # online play: both games must come from the same sources and the same disc (asio: not used)
    digest = hashlib.sha256()
    for base in (root / "runtime", root / "host", gekko, generated):
        for p in sorted((p for p in base.rglob("*") if p.suffix in (".cpp", ".hpp", ".h", ".inc") and "asio" not in p.parts), key=lambda p: p.relative_to(base).as_posix()):
            digest.update(p.relative_to(base).as_posix().encode() + b"\0" + p.read_bytes().replace(b"\r\n", b"\n"))
    (out / "version.txt").write_text(digest.hexdigest()[:16])
    print("built", exe)
    return 0


if __name__ == "__main__":
    sys.exit(main())
