# Bluetooth Audio Receiver

A small Windows 11 tray app that makes your PC act as a **Bluetooth speaker for your iPhone**.
Whatever the iPhone plays (any app) comes out of the PC's speakers or headphones, with typical
Bluetooth delay (~0.1–0.25 s) instead of AirPlay's ~2 s.

Nothing is installed on the iPhone. Windows' own Bluetooth stack receives and decodes the audio
(A2DP sink, via the official `Windows.Media.Audio.AudioPlaybackConnection` API, Windows 10 2004+).
This app decides **which phones are allowed**, connects and reconnects them, and gives you a tray
menu for status, output device, volume and start-with-Windows.

## Download

**[Download BtAudioReceiver.exe](../../releases/latest/download/BtAudioReceiver.exe)** and double-click it. Nothing else is needed.
If Windows says "Windows protected your PC", click **More info → Run anyway** (the app isn't code-signed). Then follow [Setup](#setup) from step 2.

## What works and what doesn't

| | |
|---|---|
| ✅ Audio from any iPhone app | Music, YouTube, podcasts, games, system sounds |
| ✅ Low delay | Typically 100–250 ms. It depends on the PC's Bluetooth adapter and varies a little over time |
| ✅ Video lip sync | iOS compensates for the Bluetooth delay in most video apps |
| ✅ Only your iPhone | The phone must be paired (6-digit code shown on both screens) **and** allowed in this app. Other paired devices are ignored |
| ⚠️ Name shown on the iPhone | This is the **Windows PC name**. Windows doesn't allow spaces, so "My Pc" isn't possible. Use `My-Pc` or `MyPc` (see Setup) |
| ⚠️ Choosing the output device | Windows plays Bluetooth audio on the *default* output. The menu switches the Windows default, using an undocumented but long-stable Windows interface |
| ✅ Volume and mute affect only the iPhone | The app finds the iPhone's own audio stream (a recording device on some Windows builds, a volume-mixer entry on others) and changes only that. Other PC sounds stay as they are. The stream exists only while audio is playing |
| ⚠️ Quality | Bluetooth audio is lossy (SBC or AAC, negotiated by Windows). It's good, not lossless |
| ❌ Phone calls | Stay on the iPhone. Windows' receiver doesn't support the hands-free profile |
| ❌ Track name and artwork | Not exposed by this Windows API. Not implemented rather than faked |
| ❌ Zero latency | Bluetooth always adds some delay. For true zero delay, use a cable (iPhone USB-C audio adapter into the PC's line-in) |
| ❌ Range | Normal Bluetooth range (~10 m, less through walls) |

## Requirements

- Windows 11 (or Windows 10 2004+), x64.
- A Bluetooth adapter whose driver supports the A2DP *sink* role. Most built-in Intel and Realtek
  adapters do. To check, the free Microsoft Store app "Bluetooth Audio Receiver" uses the same Windows
  feature: if that app works, this one will too.
- To build: the [.NET 10 SDK](https://dotnet.microsoft.com/download). For the installer, also
  [Inno Setup 6](https://jrsoftware.org/isdl.php) (`winget install JRSoftware.InnoSetup`).

## Setup

1. **(Optional) Rename the PC** so the iPhone shows a nice name: *Settings → System → About →
   Rename this PC* → `My-Pc` → restart.
2. **Pair the iPhone once.** On the PC open *Settings → Bluetooth & devices* and leave that page open
   (Windows is only discoverable while it's open). On the iPhone open *Settings → Bluetooth*, tap the
   PC's name, and confirm that the 6-digit code matches on both screens.
3. **Run the app** (`BtAudioReceiver.exe`). Its window opens and shows your paired iPhone.
4. Click **Allow and connect** under your iPhone. The status turns green and audio from the iPhone plays on the PC.
5. **Next time**, click **Connect** in the window, or on the iPhone open Control Center → the audio-output
   icon on the music tile → pick the PC.

Closing the window keeps the receiver running in the tray: **left-click** the speaker icon near the clock
to reopen the window, or **right-click** it for a quick menu. When Windows starts the app at sign-in
(*Start with Windows*), it stays in the tray without opening the window.

Tray icon colours: **grey** = off or not set up, **blue** = ready (the iPhone can connect),
**green** = connected, **red** = Bluetooth is off or there's a problem.

## Build and run

**Easiest:** double-click `Start.cmd` in the repo folder. It installs the .NET 10 SDK if it's missing, builds the app, and starts it. After that, start `artifacts\publish\BtAudioReceiver.exe` directly.

Or, from a terminal:

From a PowerShell prompt in the repo folder:

```powershell
# Fast loop while developing (needs the .NET 10 SDK)
dotnet run --project src\BtAudioReceiver

# Release build: self-contained single exe in .\artifacts\publish
.\build.ps1

# Release build + installer: .\artifacts\BtAudioReceiver-Setup-0.1.0.exe
.\build.ps1 -Installer
```

**No local SDK?** Push the repo to GitHub. The included workflow (`.github/workflows/build.yml`) builds
the exe and the installer on a Windows runner. Download them from the run's *Artifacts* section.

The installer is per-user (no admin prompt), installs to `%LOCALAPPDATA%\Programs\BtAudioReceiver`,
and can register *Start with Windows*. Nothing else is needed: Bluetooth uses no network ports, so
there are **no firewall rules and no Bonjour**.

## Staged test plan

- **Stage 1 (prototype):** steps 2–4 of Setup → music plays from the PC → measure the delay using the
  method in [docs/TEST-CHECKLIST.md](docs/TEST-CHECKLIST.md).
- **Stage 2 (polish):** run the full [test checklist](docs/TEST-CHECKLIST.md): device switching,
  sleep/wake, out of range, restarts.

## Settings

Stored in `%APPDATA%\BtAudioReceiver\settings.json`. All of these are also in the tray menu.

| Setting | Default | Meaning |
|---|---|---|
| `AllowedDeviceIds` | empty | Phones allowed to stream to this PC |
| `AutoConnect` | on | Connect to allowed phones when the app starts and after the PC wakes |
| `AutoReconnect` | off | Reconnect up to 3 times if the stream drops. Off by default because disconnecting from the iPhone looks the same as a drop, so the PC would grab the phone back |
| `ReconnectAfterOutputSwitch` | on | Re-open the stream after you switch the output device in the menu, so the audio follows the new device |
| `ShowNotifications` | on | Connected and disconnected pop-ups |

*Start with Windows* is stored in `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`.

## Troubleshooting

Logs: tray menu → *Open log file* (`%LOCALAPPDATA%\BtAudioReceiver\log.txt`).

| Problem | Try |
|---|---|
| The tray menu says "No paired iPhone found" | Pair first (Setup step 2). The list only shows paired devices that can send audio |
| The iPhone doesn't list the PC as an audio output | Check that the app is running, *Receiver on* is ticked, and the iPhone is *allowed* (icon blue). Then tap the PC once in the iPhone's *Settings → Bluetooth* |
| "The iPhone did not answer" | iPhone Bluetooth is off, the phone is out of range, or it's busy with another Bluetooth audio device (AirPods, car). Disconnect that device and retry |
| "Windows denied the connection" | Another app (for example the Store "Bluetooth Audio Receiver") holds the same connection. Close it and retry |
| "Could not create an audio connection" | The adapter or driver may not support A2DP sink. Update the Bluetooth driver from the PC or adapter maker. Test with the Store app as described in Requirements |
| Sound plays on the wrong device | Tray → *Output device*. If audio doesn't move, Disconnect and Connect again |
| Stutters or dropouts | Move the phone closer. Keep the Bluetooth adapter away from USB 3 ports and hubs. Use 5 GHz Wi-Fi (2.4 GHz shares the band). Update the Bluetooth driver |
| iPhone volume buttons don't change the volume | Depends on the driver's support for absolute volume. Use the dial |
| Dial says "PRESS PLAY" while music is playing | The app couldn't find the iPhone's audio stream. Send the log: the line "iPhone audio not found" lists every stream it saw |
| Nothing after sleep | Wait ~5 s (the app rebuilds connections after wake). If it's still silent: *Receiver on* off and on, or Connect |
| Unpair and start over | *Settings → Bluetooth & devices* → the iPhone → *Remove device*, and on the iPhone *Forget This Device*. Then pair again |

## How it works

- `ConnectionManager.cs` watches paired A2DP sources (`DeviceWatcher` + `AudioPlaybackConnection.GetDeviceSelector()`).
  For each **allowed** phone it creates an `AudioPlaybackConnection` and calls `StartAsync()`, which enables
  the sink so the iPhone can connect. *Connect* calls `OpenAsync()`. *Disconnect* disposes the connection
  and re-enables it 1.5 s later. It also handles wake from sleep and a 15 s health check (Bluetooth
  radio state, watcher restart).
- `AudioOutput.cs` lists outputs and switches the Windows default device (`IPolicyConfig`). It finds the iPhone's recording endpoint (matched by device container ID, then by name) for iPhone-only volume, mute and the level meter (NAudio).
- `MainWindow.xaml` + `.cs` is the main window (WPF): status, Connect/Disconnect, output chips, settings.
- `VolumeDial.cs` is the volume dial: drag the ring, scroll or use arrow keys; the halo of bars pulses with the live output level.
- `TrayApp.cs` is the tray icon and menu, notifications and power events.

## Not verified yet

The code was written without a Windows machine, so the CI build is its first compile check. These need
confirming in the stage 1 test:

- that Windows' Bluetooth audio follows a default-device change mid-stream (otherwise the reconnect option handles it)
- that the iPhone volume buttons control the PC volume
- the actual delay with your adapter

## License

MIT (see [LICENSE](LICENSE)). Third-party components: [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
