#ifndef AppVersion
  #define AppVersion "1.0.0"
#endif
[Setup]
AppId=FlameSupport.Desktop
AppName=FlameDesk
AppVersion={#AppVersion}
AppPublisher=FlameDesk
DefaultDirName={localappdata}\Programs\FlameDesk
DefaultGroupName=FlameDesk
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir=..\installer-output
OutputBaseFilename=FlameDesk-Setup
SetupIconFile=..\app\FlameSupport.ico
UninstallDisplayIcon={app}\FlameDesk.exe
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
RestartApplications=no
VersionInfoVersion={#AppVersion}
VersionInfoProductName=FlameDesk
[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; GroupDescription: "Shortcuts:"
[Files]
Source: "..\publish\FlameDesk.exe"; DestDir: "{app}"; Flags: ignoreversion
; Refresh the old target on upgrades so pinned shortcuts still launch the current app.
Source: "..\publish\FlameDesk.exe"; DestDir: "{app}"; DestName: "FlameSupport.exe"; Flags: ignoreversion; Check: HasLegacyExecutable
[InstallDelete]
Type: files; Name: "{autoprograms}\FlameSupport.lnk"; Check: HasLegacyExecutable
Type: files; Name: "{autodesktop}\FlameSupport.lnk"; Check: HasLegacyExecutable
[Icons]
Name: "{autoprograms}\FlameDesk"; Filename: "{app}\FlameDesk.exe"
Name: "{autodesktop}\FlameDesk"; Filename: "{app}\FlameDesk.exe"; Tasks: desktopicon
[Run]
Filename: "{app}\FlameDesk.exe"; Description: "Launch FlameDesk"; Flags: nowait postinstall skipifsilent
[UninstallDelete]
Type: files; Name: "{app}\FlameSupport.exe.previous"
Type: files; Name: "{app}\FlameDesk.exe.previous"

[Code]
function HasLegacyExecutable: Boolean;
begin
  Result := FileExists(ExpandConstant('{app}\FlameSupport.exe'));
end;
