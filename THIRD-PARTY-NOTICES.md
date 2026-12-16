# Third-party components

| Component | Used for | License | Shipped in the app? |
|---|---|---|---|
| .NET 10 runtime, WPF and Windows Forms | Runtime, main window (WPF), tray icon (WinForms) | MIT | Yes (self-contained build) |
| Windows SDK projections for .NET (C#/WinRT, `Microsoft.Windows.SDK.NET`) | Calling `AudioPlaybackConnection`, `DeviceWatcher`, `Radio` | MIT | Yes |
| [NAudio.Wasapi](https://github.com/naudio/NAudio) 2.2.1 | Listing output devices, endpoint volume and mute | MIT | Yes |
| [Inno Setup](https://jrsoftware.org/isinfo.php) 6 | Building the installer only | Inno Setup License (free, permissive) | No (build tool) |

The Bluetooth A2DP receiving, decoding and playback are done by Windows itself. No Apple code,
keys or reverse-engineered protocols are used.
