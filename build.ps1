# Builds BtAudioReceiver.exe (self-contained, single file) into .\artifacts\publish
# and, with -Installer, the Inno Setup installer into .\artifacts.
#
#   .\build.ps1              # just the app
#   .\build.ps1 -Installer   # app + installer (needs Inno Setup 6)
param([switch]$Installer)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$publish = Join-Path $root 'artifacts\publish'

dotnet publish (Join-Path $root 'src\BtAudioReceiver\BtAudioReceiver.csproj') `
    -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true `
    -o $publish
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed' }
Write-Host "App: $publish\BtAudioReceiver.exe"

if ($Installer) {
    $iscc = @(
        "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
        "$env:ProgramFiles\Inno Setup 6\ISCC.exe",
        "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
    ) | Where-Object { Test-Path $_ } | Select-Object -First 1
    if (-not $iscc) { throw 'Inno Setup 6 not found. Install it with: winget install JRSoftware.InnoSetup' }
    & $iscc (Join-Path $root 'installer\BtAudioReceiver.iss')
    if ($LASTEXITCODE -ne 0) { throw 'Inno Setup failed' }
}
