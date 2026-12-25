@echo off
cd /d "%~dp0.."
set F=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319
set OUT=%~1
if "%OUT%"=="" set OUT=UN3Launcher.exe
set ICON=%~2
if "%ICON%"=="" set ICON=launcher\art\icon.ico
if not exist "%ICON%" set ICON=launcher\plain.ico
%F%\csc.exe /nologo /target:winexe /optimize+ /out:%OUT% /win32icon:%ICON% /resource:launcher\Launcher.xaml,Launcher.xaml /r:%F%\WPF\PresentationFramework.dll /r:%F%\WPF\PresentationCore.dll /r:%F%\WPF\WindowsBase.dll /r:System.Xaml.dll /r:System.Core.dll launcher\Native.cs launcher\Launcher.cs launcher\Art.cs
