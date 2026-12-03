# Paradrop · 局域网文件与文本互传

一个局域网「空投」工具的实现：同一网段内的主机启动后自动互相发现，可直接互发文件与文本，
无需账号、服务端或任何手工配置。

- 语言 / 框架：C# 13 / .NET 10、Avalonia 12（Fluent2 主题）
- 界面：手写 MVVM（不依赖第三方 MVVM 库），中英文文案与浅色 / 深色主题可运行时切换
- 网络：UDP 广播发现 + TCP 自定义帧协议（`PDP1` 魔数 + 单行 JSON 头 + 原始字节）
- 目标平台：Windows（主要开发平台）、Linux（x64 / arm64，X11）、macOS（arm64 / x64）
- 版本：`1.0.0`（见 `paradrop.csproj` 的 `<Version>`）

## 目录

- [功能概览](#功能概览)
- [开发环境](#开发环境)
- [构建与运行](#构建与运行)
- [无界面自检](#无界面自检)
- [发布与打包](#发布与打包)
- [代码结构](#代码结构)
- [关键实现说明](#关键实现说明)
- [通信协议](#通信协议)
- [本地数据与配置](#本地数据与配置)
- [平台注意事项](#平台注意事项)
- [已知限制](#已知限制)
- [开发约定](#开发约定)

## 功能概览

| 模块 | 实现要点 |
| --- | --- |
| 自动发现 | `DiscoveryService` 每 2 s 向 `255.255.255.255` 及各网卡定向广播地址发送 JSON 信标；5 s 未收到即从列表移除；`DeviceId` 持久化避免重启后出现重复设备 |
| 聊天式界面 | 左侧在线设备（未读角标、关闭会话），右侧消息气泡 + 输入区；`Enter` 发送、`Ctrl+Enter` 换行（Tunnel 事件处理） |
| 发送文件 | 拖拽或文件选择器多选，发送前二次确认；进度、成功/失败状态渲染在消息卡片上 |
| 接收 | `TransferServer` 在 `48600-48699` 中自动选空闲端口；文件名清洗 + 同名去重（`名称 (1).扩展名`） |
| 会话历史 | `HistoryStore` 持久化最近 100 条；打开会话回填该设备最近 6 条（正序） |
| 设置 | 窗口内浮层：设备名、接收目录、语言、主题；立即生效并写入 `settings.json` |
| 错误反馈 | 统一的底部临时提示条（`ShowToast`），高于所有浮层，避免错误静默 |

## 开发环境

- [.NET 10 SDK](https://dotnet.microsoft.com/download)（本项目在 `10.0.404` 上验证）
- Windows 打包：Inno Setup 6.3+（`winget install -e --id JRSoftware.InnoSetup`）
- Linux 打包：`dpkg-deb`（`apt install dpkg-dev`）
- macOS 打包：`hdiutil` / `codesign`（macOS 自带）

## 构建与运行

```powershell
dotnet build                 # Debug（含 Avalonia 诊断工具包）
dotnet build -c Release      # Release
dotnet run                   # 运行调试
```

注意事项：

- **Debug 产物被占用会导致 `MSB3027` / `MSB3021`**：正在运行 `paradrop.exe` 时无法覆盖，先退出程序或用 `-c Release` 验证。
- 跨平台发布需要 NuGet 能拉取对应 RID 的运行时包（`Microsoft.NETCore.App.Runtime.<rid>`）。
- 项目启用了 `PublishTrimmed`，新增反射式序列化 / 动态加载代码后需重新检查 `IL2026` / `IL3050`（见[开发约定](#开发约定)）。

## 无界面自检

`Diagnostics/SelfTest.cs` 在进程内跑完整的收发链路，用于修改网络层后快速回归：

```powershell
dotnet run -- --selftest
# 结果同时写入 %TEMP%\paradrop-selftest.log；退出码 0 表示全部通过
```

覆盖内容：

1. 启动 `TransferServer`（使用独立免费端口，避免与正在运行的程序冲突）
2. 文本发送 → 接收内容逐字节比对
3. 文件发送 → 接收进度事件、落盘字节一致性
4. 同名文件二次发送 → 自动重命名
5. `DiscoveryService` 绑定独立 UDP 端口，接收伪造信标并校验解析结果

## 发布与打包

### 单文件发布

产物在 `bin\Release\net10.0\<rid>\publish\`，目录内只有一个可执行文件：

```powershell
# 自包含（目标机器无需 .NET 运行时）
dotnet publish -c Release -r win-x64     --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:PublishTrimmed=true
dotnet publish -c Release -r linux-x64   --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:PublishTrimmed=true
dotnet publish -c Release -r linux-arm64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:PublishTrimmed=true
dotnet publish -c Release -r osx-arm64   --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:PublishTrimmed=true
dotnet publish -c Release -r osx-x64     --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:PublishTrimmed=true

# 框架依赖（体积小，需要目标机安装 .NET 10 运行时）
dotnet publish -c Release -r linux-x64 --self-contained false -p:PublishSingleFile=true
```

- `IncludeNativeLibrariesForSelfExtract=true` 把 Avalonia / Skia 原生库打进单文件（首次运行解压到临时目录），Linux / macOS 必加。
- 体积：win-x64 裁剪后约 41 MB，未裁剪约 104 MB；可加 `-p:EnableCompressionInSingleFile=true` 进一步压缩（启动略慢）。
- 发布目录不含 `.pdb`：`CopyOutputSymbolsToPublishDirectory=false` + `RemovePdbFromPublish` 目标。

### 安装包

三端脚本都在 `installer/`，版本号统一取自 `paradrop.csproj`，产物输出到 `dist/`。
签名、公证、静默安装参数等细节见 **[installer/README.md](installer/README.md)**。

`dotnet publish` 可以交叉编译，但**打安装包这步必须在对应系统上做**：

| 产物 | 执行环境 |
| --- | --- |
| `Setup.exe` | Windows（`ISCC.exe` 是 Windows 程序） |
| `.deb` | Linux / WSL2 / 容器里的 Debian·Ubuntu（需要 `dpkg-deb`） |
| `.app` / `.dmg` | macOS（`hdiutil`、`codesign`） |

```powershell
.\installer\windows\build-setup.ps1              # Windows → dist\Paradrop-<版本>-win-x64-Setup.exe
```

```bash
bash installer/linux/build-deb.sh               # Linux，按本机架构
bash installer/linux/build-deb.sh all           # → dist/paradrop_<版本>_amd64.deb + _arm64.deb
bash installer/macos/build-app.sh               # macOS → dist/Paradrop.app、dist/Paradrop-<版本>-macos-*.dmg
```

| 平台 | 产物 | 说明 |
| --- | --- | --- |
| Windows | `Paradrop-<版本>-win-x64-Setup.exe` | Inno Setup；安装到 Program Files，注册防火墙规则（UDP 48565 + TCP 48600-48699），卸载时清理规则 |
| Linux | `paradrop_<版本>_amd64.deb` / `_arm64.deb` | 按架构分别打包，`Architecture` 字段相应为 `amd64` / `arm64`；装到 `/opt/paradrop`，附 `/usr/bin/paradrop` 软链、`.desktop`、hicolor 图标 |
| macOS | `Paradrop.app` / `Paradrop-<版本>-macos-*.dmg` | 手工组装 app bundle（`Contents/MacOS` + `Info.plist` + `.icns`），可选 `codesign` / `notarytool` |

图标资源：`Assets/paradrop.ico`（exe 与安装程序）、`Assets/appicon.png`（窗口图标）、
`installer/macos/paradrop.icns`、`installer/linux/icons/*.png`（16~1024）。

## 代码结构

```
Models/         Peer、BeaconMessage、传输事件、HistoryRecord
Services/       DiscoveryService     UDP 发现（信标广播 / 接收 / 过期清理）
                TransferServer      TCP 接收端（监听、帧解析、落盘）
                TransferClient      TCP 发送端（文本 / 文件、进度回调）
                StreamUtil          读行、拷贝并回报进度、文件名清洗
                Protocol            端口 / 魔数 / 大小上限等常量
                HistoryStore        历史记录（最多 100 条，倒序保存）
                AppConfig           配置读写（settings.json）
                Localization        中英文文案（资源字典 + Loc.T/F）
                ThemeService        主题（Default / Light / Dark）
                NetworkInfo         本机 IPv4 / 主机名
                JsonContext         源生成 JSON 上下文（裁剪安全）
ViewModels/     MainViewModel       会话、设备、历史、浮层、提示条等全部状态
                ChatMessage / PeerItem / HistoryItemViewModel
Helpers/        ObservableObject、RelayCommand / AsyncRelayCommand
Diagnostics/    SelfTest             --selftest 入口
installer/      三端打包脚本、图标、Inno Setup 中文语言文件
Assets/         界面图标（复制 / 文件夹 / 关闭）与应用图标
docs/           截图
App.axaml(.cs)  主题资源、样式、启动初始化（读配置 → 初始化语言 → 应用主题 → 建窗口）
MainWindow.axaml(.cs)  主界面布局 + 拖拽 / 剪贴板 / 快捷键等 code-behind
```

## 关键实现说明

**线程模型**

- 网络层（UDP 接收、TCP 收发、过期清理）跑在后台 `Task` 上，`MainViewModel` 中所有 UI 状态变更通过
  `Dispatcher.UIThread.Post` 回到 UI 线程；事件回调里不直接触碰集合。

**会话与消息**

- `Peers`（`ObservableCollection<PeerItem>`）按 `Id` 去重；同一 `DeviceId` 再次广播只刷新地址 / 时间。
- `Messages` 只保存当前会话，切换设备时由 `LoadConversation` 重建；`_pendingFiles` 用传输 ID 关联
  进度事件与消息卡片。
- 未选中设备时收到的消息计入该设备的 `UnreadCount`。

**取消与错误**

- 发送端使用 `CancellationToken` + 超时；失败原因（超时、对端拒绝、连接中断）写入 `ChatMessage.Status`。
- 全局只用一个提示条（`ShowToast`，`DispatcherTimer` 自动隐藏），文案键集中在 `Localization`。

**浮层层级**

- 设置 / 发送确认 / 清空确认 / 历史记录都是同一个根 `Grid` 内的 `Border`（不另开窗口），
  提示条放在最后，因此任何浮层打开时仍然可见。

**裁剪适配**

- 所有 JSON 都通过 `ProtocolJsonContext` / `ConfigJsonContext`（`JsonSerializerContext` 源生成），
  因此 `PublishTrimmed=true` 可以做到 0 警告。

## 通信协议

**发现（UDP, 端口 48565）**

- 每 2 s 广播一次，目标为 `255.255.255.255` 以及各网卡的定向广播地址；5 s 未收到信标即下线。
- 载荷为单行 JSON：

  ```json
  {"app":"paradrop","v":1,"id":"<实例ID>","name":"<设备名>","port":48600,"os":"Win32NT"}
  ```

**传输（TCP, 端口 48600-48699 中自动选一个）**

```
[4 字节魔数 "PDP1"]
[单行 JSON 头]
[原始数据: 文本为 UTF-8 字节 / 文件为文件内容]
[单行 JSON 响应]
```

请求头：

```json
{"type":"text|file","senderId":"<发送方实例ID>","sender":"<设备名>","fileName":"<文件名>","size":123}
```

响应：

```json
{"ok":true,"savedPath":"<接收端保存路径>"}
{"ok":false,"error":"<错误信息>"}
```

- `senderId` 与信标中的 `id` 相同，接收端据此把消息归入对应会话。
- 常量（端口范围、魔数、16 MB 文本上限、头长度上限）统一定义在 `Services/Protocol.cs`。

| 端口 | 协议 | 用途 |
| --- | --- | --- |
| 48565 | UDP 广播 | 设备发现 |
| 48600-48699 | TCP | 文件 / 文本传输 |

## 本地数据与配置

| 路径 | 内容 |
| --- | --- |
| `%AppData%\Paradrop\settings.json` | `DeviceName`、`DeviceId`、`ReceiveDirectory`、`Language`、`Theme` |
| `%AppData%\Paradrop\history.json` | `Records[]`（最多 100 条，最新在前） |
| `%UserProfile%\Downloads\Paradrop` | 默认接收目录（可在设置中修改） |

- Linux / macOS 下 `%AppData%` 对应 `~/.config`，默认接收目录为 `~/Downloads/Paradrop`。
- JSON 使用源生成上下文，属性名为 PascalCase；文件损坏时静默回退到默认值（不影响启动）。
- `DeviceId` 首次启动生成并持久化；`LocalId` 与其一致，用于过滤自身广播。

## 平台注意事项

**Windows**

- 首次运行会触发防火墙询问；开发时若发现不到设备，先检查是否有历史拦截规则（`netsh advfirewall firewall show rule name=all`）。
- 安装包会注册按程序 + 按端口的放行规则，卸载时删除。

**Linux（X11）**

- 默认使用软件渲染（`X11PlatformOptions.RenderingMode = Software`），规避部分环境下
  「界面只在鼠标移动时刷新」的问题。
- 可用环境变量覆盖：`PARADROP_X11_RENDER=glx|egl|software`、`PARADROP_X11_UI_RENDER=1`、`PARADROP_X11_NO_XSHM=1`。
- 需要 X11 / fontconfig 等系统库（deb 的 `Depends` 已声明）。

**macOS**

- macOS 15+ 首次运行需要用户允许「查找本地网络设备」，否则收不到任何广播。
- 未签名包需 `xattr -cr Paradrop.app` 或右键「打开」；正式分发建议 `codesign` + `notarytool`（命令见 installer 文档）。

## 已知限制

- 仅支持同一 IPv4 网段内的广播发现，不支持跨网段、VPN、NAT 穿透。
- 传输为明文 TCP，无加密与认证，仅适用于可信内网。
- 历史记录上限 100 条；会话消息只在内存中保留本次运行内容，重启后由历史回填最近 6 条。
- Windows 为唯一完整验证平台；Linux / macOS 只做了基本功能验证（含 WSL 下 deb 打包验证）。

## 开发约定

- 改动后至少跑一次 `dotnet build -c Release`（0 警告）与 `dotnet run -- --selftest`。
- 网络层改动请同步更新 `Diagnostics/SelfTest.cs` 的断言。
- 新增文案一律加在 `Services/Localization.cs` 的 `zh` 与 `en` 两套字典中（键必须成对出现），
  界面上用 `{DynamicResource Str.X}`，代码里用 `Loc.T` / `Loc.F`。
- 颜色 / 圆角等视觉常量放 `App.axaml` 的 `ThemeDictionaries`，不要在 XAML 里写死颜色（主题切换依赖它）。
- 新增依赖反射的库时先验证裁剪：`PublishTrimmed=true` 发布必须 0 警告。

## English summary

Paradrop is a LAN file & text transfer tool built with C# (.NET 10) and Avalonia. Peers are discovered
via UDP broadcast (48565); transfers use a `PDP1`-framed TCP protocol (48600-48699) with a single-line
JSON header. The UI is a hand-rolled MVVM chat client with persisted history, Chinese/English
localization and light/dark themes. Build with `dotnet build` / `dotnet run`, regression-test with
`dotnet run -- --selftest`, and package with the scripts under `installer/`.
