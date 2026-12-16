# Paradrop · 局域网文件与文本互传

用 C# / .NET 10 + Avalonia 写的局域网「空投」工具：同一网段内自动互相发现，一键互发文件、文件夹与文本，
无需账号、服务端或手工配置。当前版本 **1.1.1**。

## 特性

- **自动发现**：UDP 广播信标（每 2 s）自动出现在在线设备列表，5 s 无信标即下线
- **单实例**：重复启动会唤醒已运行的窗口并退出
- **发送文件 / 文件夹**：拖拽或选择器多选，发送前确认，带进度；文件夹保留子目录与空目录
- **发送文本**：`Enter` 发送、`Ctrl+Enter` 换行，气泡旁可一键复制
- **接收**：存到接收目录（默认 `下载\Paradrop`），同名自动重命名
- **历史记录**：本地保留最近 100 条，可勾选删除、复制文本、打开目录
- **设置**：设备名、接收目录、中英文、浅色/深色主题、**网络接口**（只在一个局域网内发现与通信），即时生效并持久化

技术栈：Avalonia 12（Fluent2）+ 手写 MVVM + 源生成 JSON（裁剪安全）+ UDP/TCP 自定义协议。

## 更新记录

### v1.1.1

- 修复：发现端口被系统占用/保留时无法发现设备——改用候选端口（48565 / 48575 / 48585 / 49565）依次退让
- 新增：设置里的「网络接口」——选定网卡即只在该局域网内发现与通信，只接受同网段对端；「自动」跟随默认出口网卡
- 修复：双网卡时对端地址来回跳——记录全部来源地址，连接时逐个尝试

### v1.1.0

- 新增：单实例限制（唤醒已有窗口）、文件夹传输（`type=dir`）、`--selftest` 文件夹用例
- 新增：版本号可见（设置浮层底部「版本 x.y.z」+ 窗口标题后缀），取自 csproj 的 `<Version>`
- 变更：事件与历史增加 `IsFolder`；确认文案改为「N 个项目」；端口段不可用时退回系统分配
- 修复：历史 / 会话 / 确认列表的滚动条不再压住内容
- 打包：产物统一为 `名字_版本_平台_架构`（架构标签用 `x64` / `arm64`），脚本支持 `-AppName` / `-DefaultDir` / `APP_NAME`

### v1.0.0

- 首个版本：自动发现、文本/文件互传、聊天式界面、历史、中英文与深浅色主题、三端安装包

## 构建与运行

```powershell
dotnet build -c Release        # Debug 产物被占用时会报 MSB3027，验证建议用 Release
dotnet run
dotnet run -- --selftest       # 无界面自检：文本 / 文件 / 文件夹 / 同名重命名 / UDP 发现
```

## 发布与打包

单文件发布（`-r` 换成 `linux-x64` / `linux-arm64` / `osx-arm64` / `osx-x64` 即可）：

```powershell
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:PublishTrimmed=true
```

- 自包含：目标机不需要装 .NET 运行时；win-x64 裁剪后约 41 MB
- Linux / macOS 必须加 `IncludeNativeLibrariesForSelfExtract`（把 Skia 等原生库打进单文件）
- 新增反射式序列化/动态加载后需复查 `IL2026` / `IL3050`，裁剪发布应为 0 警告

安装包（产物在 `dist/`，细节与签名/公证见 [installer/README.md](installer/README.md)）：

```powershell
.\installer\windows\build-setup.ps1          # → dist\Paradrop_<版本>_win_x64_Setup.exe
```

```bash
bash installer/linux/build-deb.sh all        # → dist/paradrop_<版本>_x64.deb / _arm64.deb
bash installer/macos/build-app.sh            # → dist/Paradrop.app、dist/Paradrop-<版本>-macos-*.dmg
```

打包必须在对应系统上执行（`Setup.exe` 要 Windows、`.deb` 要 Linux/WSL、`.dmg` 要 macOS），
`dotnet publish` 则可交叉编译。产品名、默认安装目录、deb 包名都可通过脚本参数改。

## 通信协议

**发现（UDP，候选端口 48565 / 48575 / 48585 / 49565）**：每 2 s 向 `255.255.255.255` 及各网卡定向广播地址 **× 全部候选端口** 广播信标；
本机按顺序绑定第一个可用端口作为接收端口（首选 48565，被系统保留时依次退让；全不可用时只能发不能收并提示）。
设置里选定「网络接口」后，信标只从该网卡发出（发送 socket 绑定该网卡 IP，目标同时含该网段定向广播与 `255.255.255.255`），
且只接受同网段的对端；「自动」则跟随默认出口网卡（始终只用一个局域网，“本机地址”与设备列表永远在同一网段）。
同一设备有多个来源地址时，首选地址按「连接成功过 → 同网段 → 保持原值」稳定选择，不会来回跳。单行 JSON：

```json
{"app":"paradrop","v":1,"id":"<实例ID>","name":"<设备名>","port":48600,"os":"Win32NT"}
```

**传输（TCP 48600-48699，自动选空闲端口）**：

```
[4 字节魔数 "PDP1"][单行 JSON 头][数据][单行 JSON 响应]
```

```json
// 请求头
{"type":"text|file|dir","senderId":"<实例ID>","sender":"<设备名>","fileName":"<名称>","size":123}
// 响应
{"ok":true,"savedPath":"<保存路径>"}   {"ok":false,"error":"<原因>"}
```

文件夹（`type=dir`）在头之后跟条目流（小端序），文件大小为 `-1` 表示空目录，路径长度 `0` 表示结束：

```
[路径长度 int32][相对路径 UTF-8][大小 int64][内容]
```

| 端口 | 协议 | 用途 |
| --- | --- | --- |
| 48565（候选 48575 / 48585 / 49565） | UDP 广播 | 设备发现（首选 48565，被系统保留时依次退让） |
| 48600-48699 | TCP | 文件 / 文件夹 / 文本传输（整段不可用时退回系统分配端口） |
| 48566 | TCP 回环 | 单实例唤醒（仅 `127.0.0.1`） |

接收端会清洗文件名与相对路径（拒绝 `..`、盘符），重名文件/目录自动加 `(1)`。

## 项目结构

```
Models/         Peer、传输事件、HistoryRecord
Services/       发现、收发（含文件夹流）、历史、配置、本地化、主题、单实例、协议常量
ViewModels/     MainViewModel、ChatMessage、PeerItem、HistoryItemViewModel
Helpers/        ObservableObject、RelayCommand
Diagnostics/    SelfTest（--selftest）
installer/      三端打包脚本与图标
docs/           截图
```

## 已知限制

- 仅支持同一 IPv4 网段的广播发现，不支持跨网段 / VPN / NAT 穿透
- 传输是明文 TCP，无加密与认证，仅限可信内网
- 文件夹会跳过符号链接，不保留时间戳与权限；单条文本上限 16 MB
- 主要验证平台是 Windows；Linux（X11 软件渲染）与 macOS 只做了基本验证

## 平台备注

- **Linux**：默认软件渲染（规避 X11 下「鼠标移动才刷新」），可用 `PARADROP_X11_RENDER=glx|egl|software` 覆盖
- **macOS**：15+ 首次运行需允许「查找本地网络设备」；未签名包用 `xattr -cr Paradrop.app` 放行
- **Windows**：若 `48600-48699` 或 `48565` 落在 Hyper-V / WSL / Docker 的端口排除段里，传输端口退回系统分配、
  发现端口退让到候选端口（48575 / 48585 / 49565）；两者全不可用时可 `net stop winnat && net start winnat` 重置保留块
- **Windows 直连网线 ↔ 单向发现**：没有网关的直连网卡会被 Windows 判成「未识别的网络」→ **公用网络**，
  而防火墙入站规则只放行「专用网络」，对方发来的 UDP 信标被丢弃（自己发的信标能出去，所以表现为只有对端能看到本机）。
  把该网卡改成专用网络即可（管理员 PowerShell），或改用图形界面：设置 → 网络和 Internet → 以太网 → 属性 → 网络配置文件 → 专用网络：

  ```powershell
  Set-NetConnectionProfile -InterfaceAlias "以太网" -NetworkCategory Private
  ```

## 开发约定

- 改动后跑一次 `dotnet build -c Release` 与 `dotnet run -- --selftest`
- 文案必须同时加到 `Localization.cs` 的 `zh` / `en`；颜色放 `App.axaml` 的主题字典，别在 XAML 里写死
- 网络层改动同步更新 `Diagnostics/SelfTest.cs` 的断言
