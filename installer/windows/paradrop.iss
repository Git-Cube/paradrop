; Paradrop Windows 安装包脚本（Inno Setup 6.3+）
; 用法（先发布，再编译本脚本）：
;   dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true ^
;     -p:IncludeNativeLibrariesForSelfExtract=true -p:PublishTrimmed=true
;   "C:\Program Files (x86)\Inno Setup 6\ISCC.exe" installer\windows\paradrop.iss
; 也可以直接用 installer\windows\build-setup.ps1 一步完成。

#ifndef MyAppVersion
  #define MyAppVersion "1.0.0"
#endif

#ifndef MyPublishDir
  #define MyPublishDir "..\..\bin\Release\net10.0\win-x64\publish"
#endif

#ifndef MyOutputDir
  #define MyOutputDir "..\..\dist"
#endif

#define MyAppName "Paradrop"
#define MyAppPublisher "Paradrop"
#define MyAppExeName "paradrop.exe"
#define MyAppId "6E4E6C1F-9A2D-4C7B-9D3E-5B1E8A7C2F10"

[Setup]
AppId={{{#MyAppId}}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
VersionInfoVersion={#MyAppVersion}
VersionInfoProductName={#MyAppName}
VersionInfoDescription={#MyAppName} 安装程序
DefaultDirName={autopf}\{#MyAppName}
DefaultGroupName={#MyAppName}
AllowNoIcons=yes
DisableProgramGroupPage=yes
OutputDir={#MyOutputDir}
OutputBaseFilename=Paradrop-{#MyAppVersion}-win-x64-Setup
SetupIconFile=..\..\Assets\paradrop.ico
UninstallDisplayIcon={app}\{#MyAppExeName}
UninstallDisplayName={#MyAppName}
Compression=lzma2/max
SolidCompression=yes
WizardStyle=modern
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
; 安装到 Program Files 并写入防火墙规则需要管理员权限；
; 也允许普通用户装到自己的目录（静默安装可用 /CURRENTUSER 覆盖）
PrivilegesRequired=admin
PrivilegesRequiredOverridesAllowed=dialog commandline
MinVersion=10.0

[Languages]
; ChineseSimplified.isl 来自 Inno Setup 官方翻译（Files/Languages），随仓库一起分发
Name: "chinesesimplified"; MessagesFile: "Languages\ChineseSimplified.isl"
Name: "english"; MessagesFile: "compiler:Default.isl"

[Tasks]
Name: "desktopicon"; Description: "{cm:CreateDesktopIcon}"; GroupDescription: "{cm:AdditionalIcons}"; Flags: unchecked
Name: "firewall"; Description: "添加 Windows 防火墙放行规则（推荐，避免对方发现不到本机）"; GroupDescription: "网络设置："; Flags: checkedonce

[Files]
Source: "{#MyPublishDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs
Source: "..\..\README.md"; DestDir: "{app}"; DestName: "README.md"; Flags: ignoreversion

[Icons]
Name: "{autoprograms}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"
Name: "{autodesktop}\{#MyAppName}"; Filename: "{app}\{#MyAppExeName}"; Tasks: desktopicon

[Run]
; 按程序放行 + 按端口放行：UDP 48565 用于设备发现，TCP 48600-48699 用于传输
Filename: "{sys}\netsh.exe"; Parameters: "advfirewall firewall add rule name=""Paradrop"" dir=in action=allow program=""{app}\{#MyAppExeName}"" enable=yes profile=any"; Flags: runhidden; Tasks: firewall
Filename: "{sys}\netsh.exe"; Parameters: "advfirewall firewall add rule name=""Paradrop UDP 48565"" dir=in action=allow protocol=UDP localport=48565 program=""{app}\{#MyAppExeName}"" enable=yes profile=any"; Flags: runhidden; Tasks: firewall
Filename: "{sys}\netsh.exe"; Parameters: "advfirewall firewall add rule name=""Paradrop TCP 48600-48699"" dir=in action=allow protocol=TCP localport=48600-48699 program=""{app}\{#MyAppExeName}"" enable=yes profile=any"; Flags: runhidden; Tasks: firewall
Filename: "{app}\{#MyAppExeName}"; Description: "{cm:LaunchProgram,{#MyAppName}}"; Flags: nowait postinstall skipifsilent

[UninstallRun]
Filename: "{sys}\netsh.exe"; Parameters: "advfirewall firewall delete rule name=""Paradrop"""; Flags: runhidden; RunOnceId: "DelFwRule"
Filename: "{sys}\netsh.exe"; Parameters: "advfirewall firewall delete rule name=""Paradrop UDP 48565"""; Flags: runhidden; RunOnceId: "DelFwRuleUdp"
Filename: "{sys}\netsh.exe"; Parameters: "advfirewall firewall delete rule name=""Paradrop TCP 48600-48699"""; Flags: runhidden; RunOnceId: "DelFwRuleTcp"

; 注意：用户配置（%AppData%\Paradrop 下的 settings.json / history.json）卸载时保留，
; 如需彻底清理请手动删除该目录。
