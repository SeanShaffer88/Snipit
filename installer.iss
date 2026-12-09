; SUPERSEDED — Snipit is packaged by CrimsonInstall since the switch
; recorded in CHANGELOG.md [Unreleased]: see packaging/installer.toml
; and packaging/build-setup.ps1. This file is kept for reference only;
; the release workflow no longer runs it.
;
; Snipit installer — Inno Setup (per-user, x64).
; Packages the self-contained publish output (dist/files) with the bundled
; ffmpeg, into one Setup.exe. Mirrors the former SeanPak release shape:
; Snipit.exe + desktop/start-menu shortcuts + Start at login.
;
; Version and output filename are kept in this file alongside
; Directory.Build.props; bumped per release.

[Setup]
; Stable, unique, never changes for this app.
AppId={{3114132b-886c-4c1f-9e39-8d9cd4fa970d}}
AppName=Snipit
AppVersion=0.40.0
AppPublisher=Sean Shaffer
AppPublisherURL=https://github.com/SeanShaffer88/Snipit
DefaultDirName={localappdata}\Programs\Snipit
DefaultGroupName=Snipit
PrivilegesRequired=lowest
ArchitecturesInstallIn64BitMode=x64
OutputDir=dist-installer
OutputBaseFilename=Snipit-0.40.0-Setup
SetupIconFile=assets\icon.ico

[Files]
; Everything the self-contained publish produces, ffmpeg included.
Source: "dist\files\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{autodesktop}\Snipit"; Filename: "{app}\Snipit.exe"
Name: "{group}\Snipit"; Filename: "{app}\Snipit.exe"

[Registry]
; Start at login = HKCU Run key, owned by the app (it toggles the same key).
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "Snipit"; ValueData: """{app}\Snipit.exe"""; Flags: uninsdeletevalue
; The installed-copy detection key the app reads (StartAtLogin), in the same form SeanPak's uninstaller wrote.
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Uninstall\Snipit"; ValueType: string; ValueName: "InstallLocation"; ValueData: "{app}"; Flags: uninsdeletevalue
