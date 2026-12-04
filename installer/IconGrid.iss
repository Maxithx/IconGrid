#define MyAppName "IconGrid"
#ifndef MyAppVersion
  #define MyAppVersion "0.7.0-beta.7"
#endif
#ifndef MyAppFileVersion
  #define MyAppFileVersion "0.7.0.7"
#endif
#define MyAppPublisher "Maxithx"
#define MyAppURL "https://github.com/Maxithx/IconGrid"
#define MyAppExeName "IconGrid.exe"

[Setup]
AppId={{7A4B9C2E-3D5F-4E6A-9B1C-2D3E4F5A6B7C}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
AppPublisherURL={#MyAppURL}
AppSupportURL={#MyAppURL}
AppUpdatesURL={#MyAppURL}
VersionInfoVersion={#MyAppFileVersion}
VersionInfoProductName={#MyAppName}
VersionInfoDescription={#MyAppName} installer
DefaultDirName={autopf}\{#MyAppName}
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.17763
OutputDir=..\.local-state\installer\output
OutputBaseFilename=IconGrid-{#MyAppVersion}-Setup
SetupIconFile=..\Assets\dlb-icon.ico
WizardSmallImageFile=wizard-small.png
UninstallDisplayIcon={app}\{#MyAppExeName}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
LicenseFile=..\LICENSE
CloseApplications=yes
RestartApplications=no
AppMutex=Local\IconGrid.Launcher.SingleInstance
UsePreviousAppDir=yes
AllowNoIcons=yes
SetupLogging=yes

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "..\.local-state\installer\publish\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs; Excludes: "*.pdb"
Source: "icongrid-fps-setup.ps1"; DestDir: "{app}\Tools"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; WorkingDir: "{app}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; WorkingDir: "{app}"; Tasks: desktopicon

[Run]
; FPS/ETW setup: adds the installing user to "Performance Log Users" (SID S-1-5-32-559)
; and verifies ETW access with an elevated probe. IconGrid starts its FPS agent
; elevated, so FPS works right away and no sign-out is required when the probe
; succeeds. The second entry repeats the idempotent setup and shows the result to
; the user; it is skipped for silent installs.
Filename: "{sys}\WindowsPowerShell\v1.0\powershell.exe"; Parameters: "-NoProfile -ExecutionPolicy Bypass -File ""{app}\Tools\icongrid-fps-setup.ps1"" -Action Install -ExePath ""{app}\IconGrid.exe"""; Flags: runhidden waituntilterminated; StatusMsg: "Configuring FPS access (Performance Log Users + ETW test)..."
Filename: "{sys}\WindowsPowerShell\v1.0\powershell.exe"; Parameters: "-NoProfile -ExecutionPolicy Bypass -File ""{app}\Tools\icongrid-fps-setup.ps1"" -Action Install -ExePath ""{app}\IconGrid.exe"" -ShowResult"; Flags: runhidden waituntilterminated skipifsilent
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#StringChange(MyAppName, '&', '&&')}}"; Flags: nowait postinstall skipifsilent

[UninstallRun]
; Remove the user from "Performance Log Users" again so a later fresh install
; starts from a clean state. Runs before the app files are removed.
Filename: "{sys}\WindowsPowerShell\v1.0\powershell.exe"; Parameters: "-NoProfile -ExecutionPolicy Bypass -File ""{app}\Tools\icongrid-fps-setup.ps1"" -Action Uninstall"; Flags: runhidden waituntilterminated skipifdoesntexist; RunOnceId: "IconGridFpsSetupRemove"
