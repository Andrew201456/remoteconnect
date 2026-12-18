#ifndef AppVersion
  #define AppVersion "1.0.0"
#endif
[Setup]
AppId=FlameDesk.SessionService
AppName=FlameDesk Session Service
AppVersion={#AppVersion}
AppPublisher=FlameDesk
DefaultDirName={autopf}\FlameDesk Service
DisableDirPage=yes
UsePreviousAppDir=no
DisableProgramGroupPage=yes
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir=..\installer-output
OutputBaseFilename=FlameDesk-Service-Setup
SetupIconFile=..\app\FlameSupport.ico
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
VersionInfoVersion={#AppVersion}.0
VersionInfoTextVersion={#AppVersion}.0
VersionInfoProductVersion={#AppVersion}.0
VersionInfoProductName=FlameDesk Session Service
VersionInfoDescription=Optional local Windows session service for status and secure-desktop assistance
[Files]
Source: "..\service-publish\FlameDesk.Service.exe"; DestDir: "{app}"; Flags: ignoreversion
[Code]
const
  ServiceName = 'FlameDeskSessionService';
  ServiceKey = 'SYSTEM\CurrentControlSet\Services\FlameDeskSessionService';

function Sc(const Args: String; var ExitCode: Integer): Boolean;
begin
  Result := Exec(ExpandConstant('{sys}\sc.exe'), Args, '', SW_HIDE, ewWaitUntilTerminated, ExitCode);
end;

function StopExistingService(): Boolean;
var
  ExitCode: Integer;
begin
  Result := True;
  if not RegKeyExists(HKLM, ServiceKey) then Exit;
  Result := Exec(ExpandConstant('{sys}\WindowsPowerShell\v1.0\powershell.exe'),
    '-NoProfile -NonInteractive -Command "$ErrorActionPreference=''Stop''; $s=Get-Service -Name FlameDeskSessionService; if($s.Status -ne ''Stopped''){ Stop-Service -Name FlameDeskSessionService; $s.WaitForStatus(''Stopped'',[TimeSpan]::FromSeconds(20)) }"',
    '', SW_HIDE, ewWaitUntilTerminated, ExitCode) and (ExitCode = 0);
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := '';
  if not StopExistingService() then
    Result := 'Could not stop the FlameDesk Session Service. Close Services and try again.';
end;

procedure CurStepChanged(CurStep: TSetupStep);
var
  ExitCode: Integer;
  Args, Mode: String;
begin
  if CurStep <> ssPostInstall then Exit;
  if RegKeyExists(HKLM, ServiceKey) then Mode := 'config' else Mode := 'create';
  // SYSTEM is required to open the Winlogon secure desktop for UAC capture/input.
  Args := Mode + ' ' + ServiceName + ' binPath= "\"' + ExpandConstant('{app}\FlameDesk.Service.exe') + '\"" start= auto obj= "LocalSystem" DisplayName= "FlameDesk Session Service"';
  if not Sc(Args, ExitCode) or (ExitCode <> 0) then
    RaiseException('Could not register the Windows session service.');
  if not Sc('description ' + ServiceName + ' "Local Windows session status and optional secure-desktop assistance for UAC."', ExitCode) or (ExitCode <> 0) then
    RaiseException('Could not set the service description.');
  if not Sc('start ' + ServiceName, ExitCode) or (ExitCode <> 0) then
    RaiseException('Could not start the Windows session service.');
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  ExitCode: Integer;
begin
  if CurUninstallStep <> usUninstall then Exit;
  if not RegKeyExists(HKLM, ServiceKey) then Exit;
  if not StopExistingService() then
    RaiseException('Could not stop the Windows session service.');
  if not Sc('delete ' + ServiceName, ExitCode) or (ExitCode <> 0) then
    RaiseException('Could not remove the Windows session service.');
end;
