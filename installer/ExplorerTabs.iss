; ExplorerTabs per-user installer (Inno Setup 6).
; Build with: ISCC.exe /DMyVersion=<x.y.z> /DSourceDir=<unpack dir> /DOutputDir=<release dir> installer\ExplorerTabs.iss

#ifndef MyVersion
  #define MyVersion "0.0.0"
#endif
#ifndef SourceDir
  #define SourceDir "..\dist\release\unpack"
#endif
#ifndef OutputDir
  #define OutputDir "..\dist\release"
#endif

[Setup]
AppId={{6B1E3D2A-7C4F-4A8E-9B12-5D3F8A6C1E20}
AppName=ExplorerTabs
AppVersion={#MyVersion}
AppVerName=ExplorerTabs {#MyVersion}
AppPublisher=ExplorerTabs
DefaultDirName={localappdata}\Programs\ExplorerTabs
DefaultGroupName=ExplorerTabs
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
OutputDir={#OutputDir}
OutputBaseFilename=ExplorerTabs_{#MyVersion}_x64-setup
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
UninstallDisplayIcon={app}\ExplorerTabs.exe
SetupIconFile=..\assets\icons\explorer-tabs-a.ico
VersionInfoVersion={#MyVersion}.0

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "创建桌面快捷方式"; GroupDescription: "附加任务："; Flags: unchecked

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\ExplorerTabs"; Filename: "{app}\ExplorerTabs.exe"
Name: "{group}\卸载 ExplorerTabs"; Filename: "{uninstallexe}"
Name: "{userdesktop}\ExplorerTabs"; Filename: "{app}\ExplorerTabs.exe"; Tasks: desktopicon

[Run]
Filename: "{app}\ExplorerTabs.exe"; Description: "启动 ExplorerTabs"; Flags: nowait postinstall skipifsilent

[UninstallDelete]
; User data lives in %LOCALAPPDATA%\ExplorerTabHost and is intentionally kept.
