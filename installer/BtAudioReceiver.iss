; Inno Setup 6 script. Build with ..\build.ps1 -Installer
; Per-user install (no admin prompt). Bluetooth needs no firewall rules and no Bonjour.

#define AppName "Bluetooth Audio Receiver"
#define AppVersion "0.1.0"
#define AppExe "BtAudioReceiver.exe"

[Setup]
AppId={{8C1F6A52-3E7B-4B2E-9C5D-6E0F2A9B4D11}
AppName={#AppName}
AppVersion={#AppVersion}
AppPublisher=BtAudioReceiver contributors
DefaultDirName={localappdata}\Programs\BtAudioReceiver
DisableProgramGroupPage=yes
DisableDirPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
OutputDir=..\artifacts
OutputBaseFilename=BtAudioReceiver-Setup-{#AppVersion}
UninstallDisplayIcon={app}\{#AppExe}
CloseApplications=yes
Compression=lzma2
SolidCompression=yes
WizardStyle=modern

[Tasks]
Name: "startup"; Description: "Start with Windows"; Flags: checkedonce

[Files]
Source: "..\artifacts\publish\{#AppExe}"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\LICENSE"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\THIRD-PARTY-NOTICES.md"; DestDir: "{app}"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"

[Registry]
; Same value the app writes from its "Start with Windows" menu item.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "BtAudioReceiver"; ValueData: """{app}\{#AppExe}"" --startup"; Tasks: startup; Flags: uninsdeletevalue

[Run]
Filename: "{app}\{#AppExe}"; Description: "Start {#AppName} now"; Flags: nowait postinstall skipifsilent

[UninstallRun]
Filename: "{sys}\taskkill.exe"; Parameters: "/IM {#AppExe} /F"; Flags: runhidden; RunOnceId: "StopApp"
Filename: "{sys}\reg.exe"; Parameters: "delete HKCU\Software\Microsoft\Windows\CurrentVersion\Run /v BtAudioReceiver /f"; Flags: runhidden; RunOnceId: "RemoveRunKey"
