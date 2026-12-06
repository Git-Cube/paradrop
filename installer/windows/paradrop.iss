; Paradrop Windows 安装包脚本（Inno Setup 6.3+）
; 用法（先发布，再编译本脚本）：
;   dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true ^
;     -p:IncludeNativeLibrariesForSelfExtract=true -p:PublishTrimmed=true
;   "C:\Program Files (x86)\Inno Setup 6\ISCC.exe" installer\windows\paradrop.iss
; 也可以直接用 installer\windows\build-setup.ps1 一步完成。
;
; 改名字：直接改下面的 MyAppName（或由 build-setup.ps1 -AppName 传入），
; 会影响安装目录、开始菜单 / 桌面快捷方式名、卸载列表名与安装包文件名。
;
; 改默认安装目录：
;   - 由 build-setup.ps1 -DefaultDir "{autopf}\YourVendor\Paradrop" 传入
;   - 或直接改下面的 MyDefaultDirName（必须写完整的 Inno 目标，不能只写子目录名）
;   常用写法：
;     {autopf}\{MyAppName}                  安装到 Program Files（普通用户装时自动落到本地目录）
;     {autopf}\YourVendor\{MyAppName}       带厂商子目录
;     {localappdata}\Programs\{MyAppName}  固定装到当前用户目录
;     D:\Apps\{MyAppName}                   写死的绝对路径（慎用：没这个盘就装不上）
;   注意：发布后再改目录，老用户升级仍装回原路径（Inno 从注册表读旧路径），需先卸载再装。

#ifndef MyAppVersion
  #define MyAppVersion "1.0.0"
#endif

#ifndef MyAppName
  #define MyAppName "Paradrop"
#endif

#ifndef MyAppPublisher
  #define MyAppPublisher "Paradrop"
#endif

; 发布出来的可执行文件名是项目 AssemblyName（paradrop.csproj 未改则恒为 paradrop.exe）
#ifndef MyAppExeName
  #define MyAppExeName "paradrop.exe"
#endif

#ifndef MyPublishDir
  #define MyPublishDir "..\..\bin\Release\net10.0\win-x64\publish"
#endif

#ifndef MyOutputDir
  #define MyOutputDir "..\..\dist"
#endif

; 默认安装目录（可由 build-setup.ps1 -DefaultDir 覆盖）
#ifndef MyDefaultDirName
  ; 注意：这里要用 ISPP 定义 MyAppName 拼接，写成 "{autopf}\{#MyAppName}" 会被当成 Inno 常量而报错
  #define MyDefaultDirName "{autopf}\" + MyAppName
#endif

; AppId 不要跟着改名：保持同一个 GUID，改名后的新版本才能覆盖升级旧版。
; （仅测试用：可用 /DMyAppId={新的GUID} 编一个与正式版并存的包，见 installer/README.md）
#ifndef MyAppId
  #define MyAppId "6E4E6C1F-9A2D-4C7B-9D3E-5B1E8A7C2F10"
#endif

[Setup]
AppId={{{#MyAppId}}
AppName={#MyAppName}
AppVersion={#MyAppVersion}
AppVerName={#MyAppName} {#MyAppVersion}
AppPublisher={#MyAppPublisher}
VersionInfoVersion={#MyAppVersion}
VersionInfoProductName={#MyAppName}
VersionInfoDescription={#MyAppName} 安装程序
DefaultDirName={#MyDefaultDirName}
DefaultGroupName={#MyAppName}
AllowNoIcons=yes
DisableProgramGroupPage=yes
OutputDir={#MyOutputDir}
OutputBaseFilename={#MyAppName}_{#MyAppVersion}_win_x64_Setup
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
