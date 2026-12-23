; Inno Setup script. Built by build-release.ps1, which passes AppVersion.
#ifndef AppVersion
  #error Run installer/build-release.ps1 instead of compiling this file directly.
#endif
#define AppName "HordeTray"
#define AppExe "HordeTray.exe"
#define AppUrl "https://github.com/Asemerald/HordeTray"
#define RunKey "Software\Microsoft\Windows\CurrentVersion\Run"

[Setup]
AppId={{7E0B7C52-5B0C-4C0E-9C39-2E1D7B4A6F18}
AppName={#AppName}
AppVersion={#AppVersion}
AppPublisher=Asemerald
AppPublisherURL={#AppUrl}
AppSupportURL={#AppUrl}/issues
AppUpdatesURL={#AppUrl}/releases
VersionInfoVersion={#AppVersion}
; Current user only: never asks for administrator rights.
PrivilegesRequired=lowest
DefaultDirName={autopf}\{#AppName}
DisableProgramGroupPage=yes
DisableDirPage=auto
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0
LicenseFile=..\LICENSE
SetupIconFile=..\src\HordeTray\app.ico
UninstallDisplayIcon={app}\{#AppExe}
WizardStyle=modern dynamic
; The exe is already compressed.
Compression=lzma2/fast
; An update closes the running HordeTray, which has nothing to save.
CloseApplications=force
RestartApplications=no
OutputDir=..\publish
OutputBaseFilename=HordeTray-Setup

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"
Name: "french"; MessagesFile: "compiler:Languages\French.isl"

[CustomMessages]
english.StartWithWindows=Start HordeTray with Windows
french.StartWithWindows=Lancer HordeTray au démarrage de Windows
english.CloseFirst=HordeTray is running. Exit it from its icon next to the clock, then choose Retry.
french.CloseFirst=HordeTray est ouvert. Quittez-le depuis son icône près de l'horloge, puis choisissez Réessayer.

[Tasks]
Name: "startup"; Description: "{cm:StartWithWindows}"; Flags: unchecked

[Files]
Source: "..\publish\{#AppExe}"; DestDir: "{app}"; Flags: ignoreversion
Source: "..\LICENSE"; DestDir: "{app}"; DestName: "LICENSE.txt"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\{#AppName}"; Filename: "{app}\{#AppExe}"

[Registry]
; Same value as "Start with Windows" in the tray menu, so that both always agree.
Root: HKCU; Subkey: "{#RunKey}"; ValueType: string; ValueName: "{#AppName}"; ValueData: """{app}\{#AppExe}"""; Tasks: startup
Root: HKCU; Subkey: "{#RunKey}"; ValueType: none; ValueName: "{#AppName}"; Flags: dontcreatekey uninsdeletevalue

[Run]
Filename: "{app}\{#AppExe}"; Description: "{cm:LaunchProgram,{#AppName}}"; Flags: nowait postinstall skipifsilent

[UninstallDelete]
; Leave no access token behind. settings.json stays, for a later reinstall.
Type: files; Name: "{userappdata}\{#AppName}\token.dat"

[Code]
function InitializeUninstall(): Boolean;
begin
  Result := True;
  while Result and CheckForMutexes('Local\HordeTray') do
    Result := SuppressibleMsgBox(CustomMessage('CloseFirst'), mbError, MB_RETRYCANCEL, IDCANCEL) = IDRETRY;
end;
