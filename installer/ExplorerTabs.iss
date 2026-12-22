; 由 scripts/package.ps1 调用 ISCC 编译（变量 MyAppVersion / MySourceDir / MyOutputDir 由脚本传入）。
; 仅 win-x64（其它架构只出 zip）。按用户安装（无需管理员）；卸载不删用户数据（%LOCALAPPDATA%\ExplorerTabs）。
; AppId 由 init.sh 为本项目生成，发布后不可再改（改了 = 升级时被当成另一个程序）；换新项目请重新生成，见 docs/02。
#ifndef MyAppVersion
  #error MyAppVersion is required (build with scripts/package.ps1)
#endif
#ifndef MySourceDir
  #define MySourceDir "..\.runtime\staging\app"
#endif
#ifndef MyOutputDir
  #define MyOutputDir "..\.runtime\staging\out"
#endif
#define MyAppName "ExplorerTabs"
#define MyAppExeName "ExplorerTabs.exe"

[Setup]
AppId={{6B1E3D2A-7C4F-4A8E-9B12-5D3F8A6C1E20}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
DefaultDirName={localappdata}\Programs\{#MyAppName}
DefaultGroupName={#MyAppName}
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
UsePreviousAppDir=yes
OutputDir={#MyOutputDir}
OutputBaseFilename={#MyAppName}_{#MyAppVersion}_win-x64-setup
SetupIconFile=..\assets\icons\explorer-tabs-a.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
; 不替用户强关正在运行的程序：升级前请先正常退出（sh manager.sh stop）。
CloseApplications=no
RestartApplications=no
VersionInfoVersion={#MyAppVersion}
VersionInfoProductName={#MyAppName}

[Languages]
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked

[Files]
Source: "{#MySourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{group}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{group}\{cm:UninstallProgram,{#MyAppName}}"; Filename: "{uninstallexe}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Run]
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#MyAppName}}"; Flags: nowait postinstall skipifsilent

; 故意没有 [UninstallDelete]：%LOCALAPPDATA%\ExplorerTabs 下的数据与日志在卸载后保留。
