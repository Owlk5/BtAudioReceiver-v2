@echo off
rem Double-click this file to build and start Bluetooth Audio Receiver.
rem It installs the .NET 10 SDK first if it is missing.
title Bluetooth Audio Receiver - setup
cd /d "%~dp0"

where dotnet >nul 2>nul
if errorlevel 1 goto install_sdk
dotnet --list-sdks | findstr /b "10." >nul
if errorlevel 1 goto install_sdk
goto build

:install_sdk
echo The .NET 10 SDK is needed. Installing it now (Windows may ask for permission)...
winget install --id Microsoft.DotNet.SDK.10 -e --accept-package-agreements --accept-source-agreements
if errorlevel 1 (
  echo.
  echo Could not install automatically. Download the ".NET 10 SDK" for Windows x64 from
  echo https://dotnet.microsoft.com/download/dotnet/10.0 , install it, then double-click Start.cmd again.
  pause
  exit /b 1
)
set "PATH=%ProgramFiles%\dotnet;%PATH%"

:build
echo.
echo Building the app (first time takes a minute)...
dotnet publish "src\BtAudioReceiver\BtAudioReceiver.csproj" -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o "artifacts\publish"
if errorlevel 1 (
  echo.
  echo BUILD FAILED. Copy the red error lines above and send them to Claude.
  pause
  exit /b 1
)

echo.
echo Done. Starting the app - look for the speaker icon in the system tray (bottom right).
echo Next time you can start it directly from: %cd%\artifacts\publish\BtAudioReceiver.exe
start "" "artifacts\publish\BtAudioReceiver.exe"
timeout /t 8
