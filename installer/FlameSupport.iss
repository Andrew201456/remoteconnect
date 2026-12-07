#ifndef AppVersion
  #define AppVersion "1.0.0"
#endif
[Setup]
AppId=FlameSupport.Desktop
AppName=FlameSupport
AppVersion={#AppVersion}
AppPublisher=FlameSupport
DefaultDirName={localappdata}\Programs\FlameSupport
DefaultGroupName=FlameSupport
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
OutputDir=..\installer-output
OutputBaseFilename=FlameSupport-Setup
SetupIconFile=..\app\FlameSupport.ico
UninstallDisplayIcon={app}\FlameSupport.exe
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
RestartApplications=no
VersionInfoVersion={#AppVersion}
VersionInfoProductName=FlameSupport
[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; GroupDescription: "Shortcuts:"
[Files]
Source: "..\publish\FlameSupport.exe"; DestDir: "{app}"; Flags: ignoreversion
[Icons]
Name: "{autoprograms}\FlameSupport"; Filename: "{app}\FlameSupport.exe"
Name: "{autodesktop}\FlameSupport"; Filename: "{app}\FlameSupport.exe"; Tasks: desktopicon
[Run]
Filename: "{app}\FlameSupport.exe"; Description: "Launch FlameSupport"; Flags: nowait postinstall skipifsilent
[UninstallDelete]
Type: files; Name: "{app}\FlameSupport.exe.previous"
