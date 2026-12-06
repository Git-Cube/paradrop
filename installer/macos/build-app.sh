#!/usr/bin/env bash
# 构建 Paradrop 的 macOS 安装包（.app + .dmg）
#
# 用法（在 macOS 上执行）：
#   ./installer/macos/build-app.sh                # 默认 osx-arm64（Apple 芯片）
#   ./installer/macos/build-app.sh osx-x64        # Intel
#   VERSION=1.0.1 ./installer/macos/build-app.sh
#   SKIP_DMG=1 ./installer/macos/build-app.sh     # 只要 .app
#
# 说明：
#   - 单文件可执行程序放进 Paradrop.app/Contents/MacOS/，需要 chmod +x
#   - 未签名的 .app 首次打开会被 Gatekeeper 拦截，用户需在「系统设置 > 隐私与安全性」放行，
#     或手动执行：xattr -cr /Applications/Paradrop.app
#   - 正式分发建议用 Apple Developer ID 签名并公证（见 README）
#
# 改名：设环境变量 APP_NAME（默认 Paradrop），会同时改 .app 目录名、dmg 文件名，
#       并把 Info.plist 里的 CFBundleName / CFBundleDisplayName / CFBundleExecutable 一并改成它：
#   APP_NAME=AirBridge ./installer/macos/build-app.sh
set -euo pipefail

SCRIPT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
REPO_ROOT="$(cd "$SCRIPT_DIR/../.." && pwd)"

APP_NAME="${APP_NAME:-Paradrop}"

RID="${1:-osx-arm64}"
case "$RID" in
    osx-arm64) ARCH_LABEL="macos-arm64" ;;
    osx-x64)   ARCH_LABEL="macos-x64" ;;
    *) echo "不支持的 RID：$RID（可用 osx-arm64 / osx-x64）" >&2; exit 1 ;;
esac

VERSION="${VERSION:-$(grep -oE '<Version>[^<]+' "$REPO_ROOT/paradrop.csproj" | head -1 | sed 's/<Version>//')}"
VERSION="${VERSION:-1.0.0}"

PUBLISH_DIR="$REPO_ROOT/bin/Release/net10.0/$RID/publish"
DIST="$REPO_ROOT/dist"
APP="$DIST/$APP_NAME.app"

echo "==> 发布 $RID（版本 $VERSION）"
dotnet publish "$REPO_ROOT/paradrop.csproj" -c Release -r "$RID" \
    --self-contained true -p:PublishSingleFile=true \
    -p:IncludeNativeLibrariesForSelfExtract=true -p:PublishTrimmed=true

[ -f "$PUBLISH_DIR/paradrop" ] || { echo "未找到 $PUBLISH_DIR/paradrop" >&2; exit 1; }

echo "==> 组装 $APP_NAME.app"
rm -rf "$APP"
mkdir -p "$APP/Contents/MacOS" "$APP/Contents/Resources"
install -m 0755 "$PUBLISH_DIR/paradrop" "$APP/Contents/MacOS/$APP_NAME"
install -m 0644 "$SCRIPT_DIR/paradrop.icns" "$APP/Contents/Resources/paradrop.icns"
sed -e "s/__VERSION__/$VERSION/g" -e "s|<string>Paradrop</string>|<string>$APP_NAME</string>|g" \
    "$SCRIPT_DIR/Info.plist" > "$APP/Contents/Info.plist"
printf 'APPL????' > "$APP/Contents/PkgInfo"

# 去掉扩展隔离属性；有签名证书时可换成正式签名
xattr -cr "$APP" 2>/dev/null || true
codesign --force --deep --sign - "$APP" >/dev/null 2>&1 || echo "（无 codesign，跳过临时签名）"

if [ "${SKIP_DMG:-0}" != "1" ]; then
    echo "==> 打包 dmg"
    DMG="$DIST/$APP_NAME-${VERSION}-${ARCH_LABEL}.dmg"
    rm -f "$DMG"
    hdiutil create -volname "Paradrop" -srcfolder "$APP" -ov -quiet -format UDZO "$DMG"
    echo "完成：$DMG"
fi

echo "完成：$APP"
