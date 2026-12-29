#ifndef AppVersion
  #define AppVersion "1.0.0"
#endif
[Setup]
; Keep the original identity so upgrades reuse the existing uninstall entry.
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
UninstallDisplayName=FlameDesk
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
Name: "sessionservice"; Description: "Install or update the FlameDesk Windows session service (administrator approval required)"; GroupDescription: "Windows service:"; Flags: checkedonce
[Files]
Source: "..\installer-output\FlameDesk-Service-Setup.exe"; Flags: dontcopy
Source: "..\publish\FlameDesk.exe"; DestDir: "{app}"; Flags: ignoreversion
[Icons]
Name: "{autoprograms}\FlameDesk"; Filename: "{app}\FlameDesk.exe"
Name: "{autodesktop}\FlameDesk"; Filename: "{app}\FlameDesk.exe"; Tasks: desktopicon
[Run]
Filename: "{app}\FlameDesk.exe"; Description: "Launch FlameDesk"; Flags: nowait postinstall skipifsilent
[UninstallDelete]
Type: files; Name: "{app}\FlameSupport.exe.previous"
Type: files; Name: "{app}\FlameDesk.exe.previous"

[Code]
const
  RunKey = 'Software\Microsoft\Windows\CurrentVersion\Run';
  UninstallKey = 'Software\Microsoft\Windows\CurrentVersion\Uninstall\FlameSupport.Desktop_is1';

var
  Upgrading: Boolean;

function IsInstalledDirectory: Boolean;
var
  PreviousDir: String;
begin
  Result := RegQueryStringValue(HKCU, UninstallKey, 'Inno Setup: App Path', PreviousDir) and
    (CompareText(AddBackslash(PreviousDir), AddBackslash(ExpandConstant('{app}'))) = 0);
end;

procedure RegisterExtraCloseApplicationsResources;
begin
  if IsInstalledDirectory and FileExists(ExpandConstant('{app}\FlameSupport.exe')) then
    RegisterExtraCloseApplicationsResource(False, ExpandConstant('{app}\FlameSupport.exe'));
end;

procedure MigrateLegacyInstall;
var
  Command, OldExe: String;
begin
  { Only retire the previous executable after the new one and its shortcuts exist. }
  OldExe := ExpandConstant('{app}\FlameSupport.exe');
  if RegQueryStringValue(HKCU, RunKey, 'FlameDesk', Command) and
     (CompareText(Command, '"' + OldExe + '" --start-in-tray') = 0) then
    if not RegWriteStringValue(HKCU, RunKey, 'FlameDesk',
        '"' + ExpandConstant('{app}\FlameDesk.exe') + '" --start-in-tray') then
    begin
      Log('Could not update the existing startup entry. Keeping its previous target.');
      Exit;
    end;
  DeleteFile(ExpandConstant('{autoprograms}\FlameSupport.lnk'));
  DeleteFile(ExpandConstant('{autodesktop}\FlameSupport.lnk'));
  if FileExists(OldExe) and not DeleteFile(OldExe) then
    Log('Could not remove the previous FlameSupport executable.');
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  ExitCode: Integer;
begin
  if CurStep = ssInstall then Upgrading := IsInstalledDirectory;
  if CurStep <> ssPostInstall then Exit;
  if Upgrading then MigrateLegacyInstall;
  if not WizardIsTaskSelected('sessionservice') then Exit;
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
begin
  if CurUninstallStep <> usUninstall then
    Exit;
  if RegQueryStringValue(HKCU, RunKey, 'FlameDesk', Command) then
    if (CompareText(Command, '"' + ExpandConstant('{app}\FlameDesk.exe') + '" --start-in-tray') = 0) or
       (CompareText(Command, '"' + ExpandConstant('{app}\FlameSupport.exe') + '" --start-in-tray') = 0) then
      RegDeleteValue(HKCU, RunKey, 'FlameDesk');
end;
