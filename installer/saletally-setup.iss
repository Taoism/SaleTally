; SaleTally installer (Inno Setup 6). Built by build-release.ps1
#ifndef AppVersion
  #define AppVersion "0.1.0"
#endif
[Setup]
; keep this AppId: new versions then upgrade the installed one
AppId={{CE79B8A7-50CE-4722-83C9-516DE8954E50}
AppName=SaleTally
AppVersion={#AppVersion}
AppPublisher=Taoism
VersionInfoVersion={#AppVersion}
DefaultDirName={autopf}\SaleTally
DisableProgramGroupPage=yes
DisableDirPage=auto
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
WizardStyle=modern
SetupIconFile=..\src\SaleTally\Assets\saletally.ico
UninstallDisplayIcon={app}\SaleTally.exe
OutputBaseFilename=SaleTally-{#AppVersion}-setup
Compression=lzma2/max
SolidCompression=yes
CloseApplications=yes

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"

[Files]
Source: "..\publish\win-x64\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs

[Icons]
Name: "{autoprograms}\SaleTally"; Filename: "{app}\SaleTally.exe"
Name: "{autodesktop}\SaleTally"; Filename: "{app}\SaleTally.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\SaleTally.exe"; Description: "{cm:LaunchProgram,SaleTally}"; Flags: nowait postinstall skipifsilent
