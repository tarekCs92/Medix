#ifndef AppVersion
  #define AppVersion "1.0.0"
#endif
#ifndef SourceDir
  #define SourceDir "..\out\edge"
#endif

[Setup]
AppId={{8D6B5F2E-3A14-4C9E-9A55-12F7E9B8C001}
AppName=Medix Core Edge Server
AppVersion={#AppVersion}
AppPublisher=Medix
DefaultDirName=C:\Medix\Edge
DefaultGroupName=Medix Core
OutputDir=..\out\installers
OutputBaseFilename=Medix-Edge-Setup-{#AppVersion}
Compression=lzma2
SolidCompression=yes
PrivilegesRequired=admin
ArchitecturesInstallIn64BitMode=x64compatible

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\appsettings.Edge.template.json"; DestDir: "{app}\deploy"; Flags: ignoreversion
Source: "..\install-edge.ps1"; DestDir: "{app}\deploy"; Flags: ignoreversion
Source: "..\uninstall-edge.ps1"; DestDir: "{app}\deploy"; Flags: ignoreversion
Source: "..\apply-update.ps1"; DestDir: "{app}\deploy"; Flags: ignoreversion

[Run]
Filename: "powershell.exe"; Parameters: "-NoProfile -ExecutionPolicy Bypass -File ""{app}\deploy\install-edge.ps1"" -InstallDir ""{app}"""; Flags: runhidden waituntilterminated; StatusMsg: "Registering Medix Edge Windows Service..."

[UninstallRun]
Filename: "powershell.exe"; Parameters: "-NoProfile -ExecutionPolicy Bypass -File ""{app}\deploy\uninstall-edge.ps1"""; Flags: runhidden waituntilterminated; RunOnceId: "RemoveMedixEdgeService"
