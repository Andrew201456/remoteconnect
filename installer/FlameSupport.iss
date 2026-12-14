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
VersionInfoDescription=FlameDesk
[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; GroupDescription: "Shortcuts:"
Name: "sessionservice"; Description: "Install or update the FlameDesk Windows session service (administrator approval required)"; GroupDescription: "Windows service:"
[Files]
Source: "..\installer-output\FlameDesk-Service-Setup.exe"; Flags: dontcopy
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

procedure CurStepChanged(CurStep: TSetupStep);
var
  ExitCode: Integer;
begin
  if (CurStep <> ssPostInstall) or not WizardIsTaskSelected('sessionservice') then Exit;
  ExtractTemporaryFile('FlameDesk-Service-Setup.exe');
  { Keep the desktop app in the original user's profile. Only the separate,
    machine-wide service component requests administrator approval. }
  if not ShellExec('runas', ExpandConstant('{tmp}\FlameDesk-Service-Setup.exe'),
      '/VERYSILENT /SUPPRESSMSGBOXES /NORESTART', '', SW_SHOWNORMAL, ewWaitUntilTerminated, ExitCode) or (ExitCode <> 0) then
  begin
    Log('Windows session service setup did not complete.');
    if not WizardSilent then
      MsgBox('FlameDesk was installed. The Windows session service was not installed or updated. You can retry from Check for updates.', mbInformation, MB_OK);
  end;
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Command: String;
  RunKey: String;
begin
  if CurUninstallStep <> usUninstall then
    Exit;
  RunKey := 'Software\Microsoft\Windows\CurrentVersion\Run';
  if RegQueryStringValue(HKCU, RunKey, 'FlameDesk', Command) then
    if (CompareText(Command, '"' + ExpandConstant('{app}\FlameDesk.exe') + '" --start-in-tray') = 0) or
       (CompareText(Command, '"' + ExpandConstant('{app}\FlameSupport.exe') + '" --start-in-tray') = 0) then
      RegDeleteValue(HKCU, RunKey, 'FlameDesk');
end;
