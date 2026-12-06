#!/usr/bin/env bash
# 构建 Paradrop 的 Debian / Ubuntu 安装包（.deb）
#
# 用法（在 Linux 上执行，或在 Windows 的 WSL 里执行）：
#   ./installer/linux/build-deb.sh              # 按本机架构（x86_64 -> x64，aarch64 -> arm64）
#   ./installer/linux/build-deb.sh x64          # 指定 x64（也接受 amd64 作为别名）
#   ./installer/linux/build-deb.sh arm64        # 指定 ARM64（如树莓派 / ARM 服务器）
#   ./installer/linux/build-deb.sh all          # 两种架构各打一个
#   VERSION=1.0.1 ./installer/linux/build-deb.sh
#   SKIP_PUBLISH=1 ./installer/linux/build-deb.sh all   # 已发布过，只重新打包
#
# 产物：dist/<APP_NAME>_<版本>_x64.deb、dist/<APP_NAME>_<版本>_arm64.deb
# 注意：文件名用 x64，但 deb 控制信息里的 Architecture 必须是 dpkg 的架构名（amd64 / arm64），
#       否则 `dpkg -i` / `apt install` 会拒装。
#
# 依赖：dotnet SDK 10、dpkg-deb（dpkg-dev 包）
#
# 改名：设环境变量 APP_NAME（同时用作 .deb 的 Package 名与文件名前缀，需小写、无空格），例如：
#   APP_NAME=airbridge bash installer/linux/build-deb.sh all
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd "$SCRIPT_DIR/../.." && pwd)"
DIST="$REPO_ROOT/dist"

APP_NAME="${APP_NAME:-paradrop}"

detect_host_arch() {
    case "$(uname -m)" in
        x86_64 | amd64) echo x64 ;;
        aarch64 | arm64) echo arm64 ;;
        *) echo unknown ;;
    esac
}

ARG="${1:-host}"
case "$ARG" in
    host | auto | "")
        HOST_ARCH="$(detect_host_arch)"
        if [ "$HOST_ARCH" = "unknown" ]; then
            echo "无法识别本机架构（$(uname -m)），请显式指定 x64 或 arm64" >&2
            exit 1
        fi
        ARCH_LIST="$HOST_ARCH"
        ;;
    all) ARCH_LIST="x64 arm64" ;;
    amd64 | x64) ARCH_LIST="x64" ;;
    arm64) ARCH_LIST="arm64" ;;
    *)
        echo "不支持的架构：$ARG（可用 x64 / arm64 / all，留空则按本机架构）" >&2
        exit 1
        ;;
    esac

case "$ARCH_LIST" in
    x64) echo "==> 目标架构：x64（linux-x64，deb 架构名 amd64）" ;;
    arm64) echo "==> 目标架构：arm64（linux-arm64）" ;;
    *) echo "==> 目标架构：x64 + arm64" ;;
esac

VERSION="${VERSION:-$(grep -oPm1 '(?<=<Version>)[^<]+' "$REPO_ROOT/paradrop.csproj")}"
VERSION="${VERSION:-1.0.0}"
echo "==> 版本：$VERSION"

build_one() {
    local arch="$1"
    local rid deb_arch
    case "$arch" in
        x64) rid="linux-x64"; deb_arch="amd64" ;;
        arm64) rid="linux-arm64"; deb_arch="arm64" ;;
        *) echo "内部错误：未知架构 $arch" >&2; exit 1 ;;
    esac

    local publish_dir="$REPO_ROOT/bin/Release/net10.0/$rid/publish"
    # 临时目录放在本地文件系统（/tmp）：Windows 盘挂载（/mnt/*）不支持 Unix 权限，
    # dpkg-deb 会因 DEBIAN 目录权限变成 777 而报错。
    local stage="${TMPDIR:-/tmp}/${APP_NAME}-deb/${APP_NAME}_${VERSION}_${arch}"

    echo
    echo "=== [$arch] 发布 $rid"
    if [ "${SKIP_PUBLISH:-0}" != "1" ]; then
        dotnet publish "$REPO_ROOT/paradrop.csproj" -c Release -r "$rid" \
            --self-contained true -p:PublishSingleFile=true \
            -p:IncludeNativeLibrariesForSelfExtract=true -p:PublishTrimmed=true
    fi
    if [ ! -f "$publish_dir/paradrop" ]; then
        echo "未找到 $publish_dir/paradrop，请先发布 $rid（去掉 SKIP_PUBLISH）" >&2
        exit 1
    fi

    echo "=== [$arch] 组织 deb 目录结构"
    rm -rf "$stage"
    install -d -m 0755 \
        "$stage/DEBIAN" \
        "$stage/opt/paradrop" \
        "$stage/usr/bin" \
        "$stage/usr/share/applications" \
        "$stage/usr/share/doc/paradrop"
    chmod 0755 "$stage/DEBIAN"

    install -m 0755 "$publish_dir/paradrop" "$stage/opt/paradrop/paradrop"
    ln -sf /opt/paradrop/paradrop "$stage/usr/bin/paradrop"
    install -m 0644 "$SCRIPT_DIR/paradrop.desktop" "$stage/usr/share/applications/paradrop.desktop"
    install -m 0644 "$REPO_ROOT/README.md" "$stage/usr/share/doc/paradrop/README.md"

    local size
    for size in 16 24 32 48 64 128 256 512 1024; do
        local icon="$SCRIPT_DIR/icons/paradrop-$size.png"
        [ -f "$icon" ] || continue
        install -d "$stage/usr/share/icons/hicolor/${size}x${size}/apps"
        install -m 0644 "$icon" "$stage/usr/share/icons/hicolor/${size}x${size}/apps/paradrop.png"
    done

    local installed_size
    installed_size=$(du -sk --exclude=DEBIAN "$stage" | cut -f1)

    cat > "$stage/DEBIAN/control" <<EOF
Package: $APP_NAME
Version: $VERSION
Section: net
Priority: optional
Architecture: $deb_arch
Installed-Size: $installed_size
Maintainer: Paradrop <paradrop@example.com>
Homepage: https://github.com/paradrop/paradrop
Depends: libx11-6, libice6, libsm6, libxext6, libxi6, libfontconfig1, libfreetype6, libglib2.0-0, zlib1g, libssl3 | libssl1.1, libicu | libicu74 | libicu72 | libicu70 | libicu67 | libicu66
Description: LAN file and text transfer tool
 Paradrop discovers other computers on the same LAN automatically and
 lets you send files and text with one click. No account, no server.
 .
 Features: UDP discovery, chat style UI, drag and drop file transfer,
 transfer history, Chinese / English UI, light / dark theme.
EOF

    cat > "$stage/DEBIAN/postinst" <<'EOF'
#!/bin/sh
set -e
if command -v gtk-update-icon-cache >/dev/null 2>&1; then
    gtk-update-icon-cache -q -t -f /usr/share/icons/hicolor || true
fi
if command -v update-desktop-database >/dev/null 2>&1; then
    update-desktop-database -q /usr/share/applications || true
fi
exit 0
EOF
    chmod 0755 "$stage/DEBIAN/postinst"

    cat > "$stage/DEBIAN/postrm" <<'EOF'
#!/bin/sh
set -e
if [ "$1" = "remove" ] || [ "$1" = "purge" ]; then
    if command -v gtk-update-icon-cache >/dev/null 2>&1; then
        gtk-update-icon-cache -q -t -f /usr/share/icons/hicolor || true
    fi
fi
exit 0
EOF
    chmod 0755 "$stage/DEBIAN/postrm"

    echo "=== [$arch] 打包"
    mkdir -p "$DIST"
    local out="$DIST/${APP_NAME}_${VERSION}_${arch}.deb"
    rm -f "$out"
    dpkg-deb --build --root-owner-group "$stage" "$out" >/dev/null
    rm -rf "$(dirname "$stage")"

    echo "完成：$out（$(du -h "$out" | cut -f1)）"
}

for arch in $ARCH_LIST; do
    build_one "$arch"
done

echo
echo "安装：sudo apt install $DIST/${APP_NAME}_${VERSION}_<x64|arm64>.deb"
echo "卸载：sudo apt remove $APP_NAME"
