# Ultimate Ninja 3 for PC

<a href="https://recomplauncher.com"><picture><source media="(prefers-color-scheme: dark)" srcset="https://recomplauncher.com/assets/press/launcher/badge-light.svg"><img alt="Get it on RecompLauncher" src="https://recomplauncher.com/assets/press/launcher/badge-dark.svg" height="48"></picture></a>

This download contains **no game**. It builds the game on your own PC, from your own disc.

## You need

- Your own **US** disc of Naruto: Ultimate Ninja 3 (**SLUS-21727**) as an `.iso` file. Please do not ask for one or share one.
- Windows 10 or 11 (64-bit), a graphics card with DirectX 12 or Vulkan, a processor from about 2013 or newer (AVX2), and 4 GB of free space.

## Installing

1. Unpack the whole zip into a short path, for example `C:\UN3`.
2. Open `UN3Launcher.exe` and press **INSTALL**. Windows may warn about it, because it is not signed.
3. Choose your disc image. It takes about 5 to 30 minutes. If your virus scanner slows it down or stops it, allow the folder.
4. At the end the launcher makes its pictures from your own game, about 15 seconds. Then press **START**.

## With RecompLauncher

Nothing here needs it, but the download works with it: it asks for your disc image, builds the game and shows the settings on its page. To play online, set **Play Opens** to **Online play** there. Your memory card, settings and logs are then in the `recompdata` folder.

## Playing online

- Both players need the **same download**: the game only connects equal versions.
- *My own server*: one of you runs `build\server\un3-server.exe` (or **Run a server here** in the launcher) and opens UDP port 47733 in the router, or rents a small Linux machine and runs `server/deploy/install.sh` there.
- *Steam*: nothing else to download. Both of you open Steam, each with your own account, choose **Steam** on the ONLINE page and type the same room code. Steam shows you as playing Spacewar, its test game. Tested in real matches. If the buttons feel slow and your friend is not far away, player 1 sets **Button delay** to **1 - quickest**.
- When you connect directly, the other player can see your internet address.

## If something goes wrong

Send the file `games\un3\last_run.log` (or `games\un3\install.log` when installing failed) and say what you were doing. Copy it before you start the game again.
**Never send `ps2run.exe`, the `generated` folder, the `launcher\art` folder or your disc image**: they contain the game or parts of it.

## Licences

Made from NUN5-Recomp by Samir Nuri (MIT), GekkoNet (BSD 2-Clause), SDL2 and zlib (zlib), wgpu-native (MIT/Apache-2.0), Zig (MIT) and Python (PSF).
`pcsx2-gsrunner.exe` is a separate program made from PCSX2 (**GPL-3.0**): its source is PCSX2 at the revision in `build\native-un3\gsdx\SOURCE.txt` plus `patches\pcsx2-un3-all.patch`.
`steam_api64.dll` belongs to Valve and is passed on unchanged, as the Steamworks SDK licence allows.
Not connected with Bandai Namco, CyberConnect2, Valve or the owners of Naruto.
