# Ultimate Ninja 3 for PC

This download contains **no game**. It builds the game on your own PC, from your own disc.

## You need

- Your own **US** disc of Naruto: Ultimate Ninja 3 (**SLUS-21727**) as an `.iso` file. Please do not ask for one or share one.
- Windows 10 or 11 (64-bit), a graphics card with DirectX 12 or Vulkan, a processor from about 2013 or newer (AVX2), and 4 GB of free space.

## Installing

1. Unpack the whole zip into a short path, for example `C:\UN3`.
2. Open `UN3Launcher.exe` and press **INSTALL**. Windows may warn about it, because it is not signed.
3. Choose your disc image. It takes about 5 to 30 minutes. If your virus scanner slows it down or stops it, allow the folder.
4. At the end the launcher makes its pictures from your own game, about 15 seconds. Then press **START**.

## Playing online

- Both players need the **same download**: the game only connects equal versions.
- *My own server*: one of you runs `build\server\un3-server.exe` (or **Run a server here** in the launcher) and opens UDP port 47733 in the router, or rents a small Linux machine and runs `server/deploy/install.sh` there.
- *Steam*: before you press INSTALL, download the Steamworks SDK from Valve (free, https://partner.steamgames.com/doc/sdk) and unpack it so that `third_party\steamworks\sdk\public` exists. If the game is already installed, delete the folder `build\native-un3\obj` first and then use *Install from a disc image* in SETTINGS again. Then both of you open Steam, each with your own account, and type the same room code.
- When you connect directly, the other player can see your internet address.

## If something goes wrong

Send the file `games\un3\last_run.log` (or `games\un3\install.log` when installing failed) and say what you were doing. Copy it before you start the game again.
**Never send `ps2run.exe`, the `generated` folder, the `launcher\art` folder or your disc image**: they contain the game or parts of it.

## Licences

Made from NUN5-Recomp by Samir Nuri (MIT), GekkoNet (BSD 2-Clause), SDL2 and zlib (zlib), wgpu-native (MIT/Apache-2.0), Zig (MIT) and Python (PSF).
`pcsx2-gsrunner.exe` is a separate program made from PCSX2 (**GPL-3.0**): its source is PCSX2 at the revision in `build\native-un3\gsdx\SOURCE.txt` plus `patches\pcsx2-un3-all.patch`.
Not connected with Bandai Namco, CyberConnect2, Valve or the owners of Naruto.
