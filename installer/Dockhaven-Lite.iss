#ifndef LiteExe
  #define LiteExe "..\lite\target\legacy\release\dockhaven-lite.exe"
#endif
#ifndef LiteOutput
  #define LiteOutput "..\lite\target\installer"
#endif

[Setup]
AppId={{4DF57B34-B5AF-4A42-BA85-C44A88C5C3EE}
AppName=Dockhaven Lite
AppVersion=1.2.0
AppVerName=Dockhaven Lite 1.2.0
DefaultDirName={localappdata}\Programs\Dockhaven Lite
DefaultGroupName=Dockhaven Lite
DisableProgramGroupPage=yes
UninstallDisplayIcon={app}\dockhaven-lite.exe
OutputDir={#LiteOutput}
OutputBaseFilename=Dockhaven-Lite-Setup-1.2.0-x64
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
MinVersion=6.1sp1
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
CloseApplications=yes
RestartApplications=no

[Files]
Source: "{#LiteExe}"; DestDir: "{app}"; DestName: "dockhaven-lite.exe"; Flags: ignoreversion

[Tasks]
Name: "desktopicon"; Description: "Create a desktop shortcut"; Flags: unchecked

[Icons]
Name: "{group}\Dockhaven Lite"; Filename: "{app}\dockhaven-lite.exe"
Name: "{userdesktop}\Dockhaven Lite"; Filename: "{app}\dockhaven-lite.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\dockhaven-lite.exe"; Description: "Launch Dockhaven Lite"; Flags: nowait postinstall skipifsilent
