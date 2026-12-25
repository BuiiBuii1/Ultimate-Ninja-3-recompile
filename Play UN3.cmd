@echo off
rem Naruto: Ultimate Ninja 3 at its original speed, drawn by the PCSX2-based graphics program
cd /d "%~dp0"
set "PS2_NO_RETIME=1"
set "PS2_GS_BACKEND=gsdx"
set "PS2_GS_BACKEND_BIN=%~dp0build\native-un3\gsdx\pcsx2-gsrunner.exe"
rem written by scripts\port_win.py
set /p ISO=<iso_path.txt
build\native-un3\ps2run.exe games\un3\disc\SLUS_217.27 --disc "%ISO%" --ntsc --window --memcard games\un3\memcard.ps2 > games\un3\last_run.log 2>&1
