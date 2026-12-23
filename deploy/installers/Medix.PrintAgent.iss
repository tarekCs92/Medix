#ifndef AppVersion
  #define AppVersion "1.0.0"
#endif
#ifndef SourceDir
  #define SourceDir "..\out\print-agent"
#endif

[Setup]
AppId={{9E7C6A3F-4B25-4D0F-8B66-23A8F0C9D002}
AppName=Medix Print Agent
AppVersion={#AppVersion}
AppPublisher=Medix
DefaultDirName={autopf}\Medix\PrintAgent
DefaultGroupName=Medix Print Agent
OutputDir=..\out\installers
OutputBaseFilename=Medix-PrintAgent-Setup-{#AppVersion}
Compression=lzma2
SolidCompression=yes
ArchitecturesInstallIn64BitMode=x64compatible

[Tasks]
Name: "autostart"; Description: "Start Medix Print Agent automatically with Windows"; Flags: checkedonce
Name: "desktopicon"; Description: "Create a desktop shortcut"; Flags: unchecked

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\Medix Print Agent"; Filename: "{app}\Medix.PrintAgent.exe"
Name: "{autodesktop}\Medix Print Agent"; Filename: "{app}\Medix.PrintAgent.exe"; Tasks: desktopicon

[Registry]
Root: HKCU; Subkey: "Software\Microsoft\Windows\CurrentVersion\Run"; ValueType: string; ValueName: "MedixPrintAgent"; ValueData: """{app}\Medix.PrintAgent.exe"""; Flags: uninsdeletevalue; Tasks: autostart

[Run]
Filename: "{app}\Medix.PrintAgent.exe"; Description: "Launch Medix Print Agent"; Flags: nowait postinstall skipifsilent
