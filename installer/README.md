# 安装包 / 打包说明

三端各有一个脚本，都会调用 `dotnet publish` 并把产物放到仓库根的 `dist/` 目录。

| 平台 | 脚本 | 产物 |
| --- | --- | --- |
| Windows | `installer/windows/build-setup.ps1` | `dist/Paradrop-<版本>-win-x64-Setup.exe` |
| Linux | `installer/linux/build-deb.sh [amd64\|arm64\|all]` | `dist/paradrop_<版本>_amd64.deb`、`dist/paradrop_<版本>_arm64.deb` |
| macOS | `installer/macos/build-app.sh [osx-arm64\|osx-x64]` | `dist/Paradrop.app`、`dist/Paradrop-<版本>-macos-*.dmg` |

版本号统一取自 `paradrop.csproj` 里的 `<Version>1.0.0</Version>`，改版本只改这一处（或用参数临时覆盖）。

## 各步骤需要哪个系统

`dotnet publish` 可以**交叉编译**（在 Windows 上就能打出 linux-x64 / linux-arm64 / osx-* 的可执行文件），
但**生成安装包的那一步必须用目标系统的工具链**：

| 步骤 | 可以在哪执行 | 原因 |
| --- | --- | --- |
| `dotnet publish -r <rid>` | 任意装了 .NET 10 SDK 的系统（Windows / Linux / macOS 均可交叉发布） | 只是打包运行时与 IL，不需要目标系统 |
| 生成 `Setup.exe` | **必须在 Windows** | `ISCC.exe` 是 Windows 程序（Wine 下非官方支持，不建议） |
| 生成 `.deb` | **必须在 Linux 系环境**：原生 Linux、WSL / WSL2、Docker 里的 Debian/Ubuntu 均可 | 需要 `dpkg-deb`、`bash`、`du`、`grep -P` 等 |
| 生成 `.app` / `.dmg` | 打 dmg、签名、公证**必须在 macOS**（`.app` 本身只是个目录，脚本里的 `hdiutil` / `codesign` / `xattr` 决定了要在 macOS 上跑） | `hdiutil`、`codesign` 只有 macOS 提供 |

实践建议：

- 在 Windows 上把三个（或五个）RID 全部 `dotnet publish` 好，再按需切到对应系统 / WSL 只做打包这一步。
- 也可以拆成 CI 的三个 job（windows-latest / ubuntu-latest / macos-latest），各自 publish + 打包，最后汇总 `dist/`。
- 安装包脚本都把「发布」和「打包」分开支持了：`-SkipPublish`（Windows）与 `SKIP_PUBLISH=1`（Linux/macOS）可以只用已有发布产物重新打包。

安装包需要的应用图标已生成好并随仓库保存：

- `Assets/paradrop.ico` —— Windows exe 图标 + 安装程序图标
- `Assets/appicon.png` —— 窗口/任务栏图标
- `installer/macos/paradrop.icns` —— macOS 图标
- `installer/linux/icons/paradrop-*.png` —— Linux hicolor 图标（16~1024）

---

## Windows（Inno Setup）

1. 安装 Inno Setup 6.3+（只需一次）：

   ```powershell
   winget install -e --id JRSoftware.InnoSetup
   ```

2. 打包：

   ```powershell
   .\installer\windows\build-setup.ps1
   # 已经发布过、只想重新打安装包：
   .\installer\windows\build-setup.ps1 -SkipPublish
   # 临时指定版本号：
   .\installer\windows\build-setup.ps1 -Version 1.0.1
   ```

产出 `dist\Paradrop-1.0.0-win-x64-Setup.exe`（约 13 MB，含中文/英文安装界面）。

安装包行为：

- 默认装到 `C:\Program Files\Paradrop`（需要管理员权限；普通用户运行时可在 UAC 界面选「仅为我安装」，会装到 `%LocalAppData%\Programs\Paradrop`）
- 可勾选「创建桌面图标」（默认不勾）、「添加防火墙放行规则」（默认勾选）
- 防火墙规则包含：按程序放行 + `UDP 48565`（设备发现）+ `TCP 48600-48699`（传输），卸载时自动删除
- 提供标准卸载入口；`%AppData%\Paradrop`（设置与历史记录）卸载时**保留**

静默安装 / 卸载（便于分发或测试）：

```powershell
.\dist\Paradrop-1.0.0-win-x64-Setup.exe /VERYSILENT /CURRENTUSER /SUPPRESSMSGBOXES /NORESTART
& "$env:LocalAppData\Programs\Paradrop\unins000.exe" /VERYSILENT /SUPPRESSMSGBOXES
```

只改安装包界面文案 / 目录结构，改 `installer/windows/paradrop.iss`；
中文安装界面来自 `installer/windows/Languages/ChineseSimplified.isl`（Inno Setup 官方翻译）。

---

## Linux（.deb）

在 Linux（或 Windows 的 WSL Ubuntu）里执行，依赖 `dotnet` SDK 10 + `dpkg-deb`：

```bash
# 不传参数：按本机架构（x86_64 -> amd64，aarch64 -> arm64）
bash installer/linux/build-deb.sh
# 两种架构各打一个
bash installer/linux/build-deb.sh all
# 只打某一个
bash installer/linux/build-deb.sh amd64
bash installer/linux/build-deb.sh arm64
# 已经发布过，只重新打包
SKIP_PUBLISH=1 bash installer/linux/build-deb.sh all
```

两个架构是**分别打包**的，文件名和控制信息里的 `Architecture` 都不同：

| 架构 | 发布 RID | 产物 | `Architecture` |
| --- | --- | --- | --- |
| x64 | `linux-x64` | `dist/paradrop_1.0.0_amd64.deb` | `amd64` |
| ARM64 | `linux-arm64` | `dist/paradrop_1.0.0_arm64.deb` | `arm64` |

> 两个包不能混装：`amd64` 包里是 x86-64 的 ELF，`arm64` 包里是 aarch64 的 ELF。
> 打 `arm64` 包时脚本会自动 `dotnet publish -r linux-arm64`，在 x64 机器上交叉发布也不需要额外工具链。

安装 / 卸载：

```bash
sudo apt install ./dist/paradrop_1.0.0_amd64.deb   # 或 ./dist/paradrop_1.0.0_arm64.deb
sudo apt remove paradrop
```

包内容：

- `/opt/paradrop/paradrop` —— 自包含单文件可执行程序
- `/usr/bin/paradrop` —— 指向上面的软链接，终端里直接敲 `paradrop` 即可
- `/usr/share/applications/paradrop.desktop` —— 应用菜单入口（中英文名称）
- `/usr/share/icons/hicolor/*/apps/paradrop.png` —— 各尺寸图标
- `postinst` 会刷新图标缓存 / 桌面数据库

> 想在 WSL 里打包时注意：deb 的临时目录必须放在本地文件系统（脚本已使用 `/tmp`），
> 放在 `/mnt/e/...` 这类 Windows 挂载盘上会因目录权限是 777 被 `dpkg-deb` 拒绝。

其它发行版可先用 `dotnet publish -r linux-x64` 出的单文件，再自行打成 `.rpm` / AppImage。

---

## macOS（.app + .dmg）

必须在 macOS 上执行（`hdiutil`、`codesign` 只在 macOS 可用）：

```bash
# Apple 芯片（默认）
bash installer/macos/build-app.sh
# Intel
bash installer/macos/build-app.sh osx-x64
# 只生成 .app，不打 dmg
SKIP_DMG=1 bash installer/macos/build-app.sh
```

产出 `dist/Paradrop.app` 和 `dist/Paradrop-1.0.0-macos-arm64.dmg`。

未签名分发时用户首次打开会被 Gatekeeper 拦截，可提示用户：

- 右键 →「打开」→「打开」，或
- `xattr -cr /Applications/Paradrop.app`

正式分发建议签名 + 公证（需要 Apple Developer ID 证书）：

```bash
codesign --deep --force --options runtime --sign "Developer ID Application: Your Name (TEAMID)" dist/Paradrop.app
xcrun notarytool submit dist/Paradrop-1.0.0-macos-arm64.dmg --apple-id you@example.com --team-id TEAMID --password "app-specific-password" --wait
xcrun stapler staple dist/Paradrop-1.0.0-macos-arm64.dmg
```

macOS 15+ 首次运行会弹「允许查找本地网络设备」，需要用户允许，否则发现不到其它电脑。

---

## 打包常见问题

- **安装包体积比 exe 还小？** 正常，Inno Setup 用 LZMA2 再压缩了一遍。
- **想同时给 x64 / arm64 Windows 出包**：`paradrop.iss` 里 `ArchitecturesAllowed` 改成 `x64compatible arm64`，
  分别用 `-r win-x64` / `-r win-arm64` 发布后各打一次包（`OutputBaseFilename` 建议带 RID 区分）。
- **改了版本号后安装包还显示旧版本**：安装包版本来自 csproj，重新跑脚本即可；Windows 上卸载旧版后再装新版。
- **Linux 上打不开界面**：确认装了 X11 相关依赖（deb 的 `Depends` 已包含），无桌面环境的服务器可用 `xvfb-run`。
