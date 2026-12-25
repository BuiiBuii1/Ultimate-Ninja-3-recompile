# Ultimate Ninja 3 for PC

<a href="https://recomplauncher.com"><picture><source media="(prefers-color-scheme: dark)" srcset="https://recomplauncher.com/assets/press/launcher/badge-light.svg"><img alt="Get it on RecompLauncher" src="https://recomplauncher.com/assets/press/launcher/badge-dark.svg" height="48"></picture></a>

**Naruto: Ultimate Ninja 3** (PlayStation 2, 2008) as a native Windows program, with online play. It is a static recompilation: the game's own code is translated to C++ and built into a real PC program on your computer, so no PlayStation 2 BIOS is needed. The picture is drawn by a separate program made from the graphics part of [PCSX2](https://github.com/PCSX2/pcsx2).

This project contains **no game**. It builds the game on your own PC, from your own disc.

## What it can do

- **Online play with rollback:** fight a friend over the internet through Steam, or through a server of your own. Rollback ([GekkoNet](https://github.com/HeatXD/GekkoNet)) keeps the buttons quick when the connection is not perfect.
- **A launcher for everything:** it installs the game from your disc image, starts it, and has pages for online play, settings, controls and saves.
- **The original speed:** the game runs as fast as on the PlayStation 2, with no speed or frame rate patches.
- **A sharper picture:** window sizes from 960 x 720 to 2560 x 1440, borderless or full screen, in the original 4:3 or stretched to 16:9, with clearer textures if you like.
- **DirectX 12, DirectX 11 or Vulkan**, chosen for you or by you.
- **Controllers and keyboard:** plug a controller in before you start the game.
- **Your saves:** a normal 8 MB PlayStation 2 memory card file. Back it up, bring a backup back, or import a card you already have (`.ps2`).
- **Works with [RecompLauncher](https://recomplauncher.com)**, but does not need it.

## You need

- Your own **US** disc of Naruto: Ultimate Ninja 3 (**SLUS-21727**) as an `.iso` file. Please do not ask for one or share one.
- Windows 10 or 11 (64-bit), a graphics card with DirectX 12 or Vulkan, a processor from about 2013 or newer (AVX2), and 4 GB of free space.

## Installing

1. Download the zip from the [newest release](https://github.com/BuiiBuii1/Ultimate-Ninja-3-recompile/releases/latest) and unpack all of it into a short path, for example `C:\UN3`.
2. Open `UN3Launcher.exe` and press **INSTALL**. Windows may warn about it, because it is not signed.
3. Choose your disc image. It takes about 5 to 30 minutes. If your virus scanner slows it down or stops it, allow the folder.
4. At the end the launcher makes its pictures from your own game, about 15 seconds. Then press **START**.

## Keys

| PlayStation 2 | Keyboard | PlayStation 2 | Keyboard |
| --- | --- | --- | --- |
| Cross (confirm) | Z | L1 / R1 | Q / W |
| Circle | X | L2 / R2 | 1 / 2 |
| Square | A | Move | Arrow keys |
| Triangle (cancel) | S | Start / Select | Enter / Backspace |

## With RecompLauncher

Nothing here needs it, but the download works with it: it asks for your disc image, builds the game and shows the settings on its page. To play online, set **Play Opens** to **Online play** there. Your memory card, settings and logs are then in the `recompdata` folder.

## Playing online

1. Both of you install the game and play once offline, so that it makes a memory card.
2. Open **ONLINE** in the launcher and choose **Steam** or **My own server**.
3. Type the same room code and press **Fight!**

- Both players need the **same download**: the game only connects equal versions.
- *My own server*: one of you runs `build\server\un3-server.exe` (or **Run a server here** in the launcher) and opens UDP port 47733 in the router, or rents a small Linux machine and runs `server/deploy/install.sh` there.
- *Steam*: nothing else to download. Both of you open Steam, each with your own account, choose **Steam** on the ONLINE page and type the same room code. Steam shows you as playing Spacewar, its test game. Tested in real matches. If the buttons feel slow and your friend is not far away, player 1 sets **Button delay** to **1 - quickest**.
- When you connect directly, the other player can see your internet address.

## Good to know

- Only the US version works (SLUS-21727), as an `.iso` file. Other regions and `.chd` files do not work yet.
- Windows only for now. Linux and the Steam Deck have not been tested.
- Online matches use a copy of player 1's memory card, and nothing is saved to your own card.

## If something goes wrong

Send the file `games\un3\last_run.log` (or `games\un3\install.log` when installing failed) and say what you were doing. Copy it before you start the game again.
**Never send `ps2run.exe`, the `generated` folder, the `launcher\art` folder or your disc image**: they contain the game or parts of it.

## The source

Everything the game is built with is in this repository, except what other projects publish themselves:

- `third_party/GekkoNet` and `third_party/pcsx2` are links to their own repositories: `git submodule update --init third_party/GekkoNet`. PCSX2 is only needed to build `pcsx2-gsrunner.exe` yourself: apply `patches/pcsx2-un3-all.patch`, then run `scripts/build_gsdx_backend_win.ps1`.
- The compiler (Zig 0.14.1), Python, SDL2, wgpu-native, zlib and Valve's `steam_api64.dll` are in the release: copy its folders `toolchain`, `steam` and `build` into the clone.

Then `launcher\build.cmd` makes `UN3Launcher.exe`, and **INSTALL** in it builds the game from your disc. `scripts/make_kit.py <version>` makes the release.

| Folder | What is in it |
| --- | --- |
| `recomp` | the translators: PlayStation 2 machine code to C++ (`eerecomp`, `vurecomp`) |
| `runtime`, `host`, `menu` | the console around it: graphics, sound, disc, memory card, rollback online play |
| `launcher` | the launcher for Windows |
| `server` | the server for playing online without Steam |
| `scripts` | building and packaging |

This is a port of [NUN5-Recomp](https://github.com/gmmelo127/NUN5-Recomp) by Samir Nuri to this game. Its Android, Linux and web versions are not part of this one: find them there.

## Licences

Made from NUN5-Recomp by Samir Nuri (MIT), GekkoNet (BSD 2-Clause), SDL2 and zlib (zlib), wgpu-native (MIT/Apache-2.0), Zig (MIT) and Python (PSF).
`pcsx2-gsrunner.exe` is a separate program made from PCSX2 (**GPL-3.0**): its source is PCSX2 at the revision in `build\native-un3\gsdx\SOURCE.txt` plus `patches\pcsx2-un3-all.patch`.
`steam_api64.dll` belongs to Valve and is passed on unchanged, as the Steamworks SDK licence allows.
Not connected with Bandai Namco, CyberConnect2, Valve or the owners of Naruto.
