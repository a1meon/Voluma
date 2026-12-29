#!/bin/bash
# Verify the copy inside the read-only image, including its Applications link.
set -euo pipefail
cd "$(dirname "$0")/dist"
shasum -a 256 -c Voluma.dmg.sha256
hdiutil verify -quiet Voluma.dmg
mountpoint=$(mktemp -d "$PWD/mount.XXXXXX")
mounted=0
cleanup() {
    if [[ $mounted == 1 ]]; then hdiutil detach -quiet "$mountpoint"; fi
    rmdir "$mountpoint"
}
trap cleanup EXIT
hdiutil attach -quiet -nobrowse -readonly -mountpoint "$mountpoint" Voluma.dmg
mounted=1
app="$mountpoint/Voluma.app"
[[ "$(readlink "$mountpoint/Applications")" == /Applications ]]
codesign --verify --deep --strict --all-architectures "$app"
plutil -lint "$app/Contents/Info.plist"
for arch in arm64 x86_64; do lipo "$app/Contents/MacOS/Voluma" -verify_arch "$arch"; done
cmp "$app/Contents/MacOS/Voluma" Voluma.app/Contents/MacOS/Voluma
cmp "$app/Contents/Info.plist" Voluma.app/Contents/Info.plist
[[ -s "$app/Contents/Resources/Voluma.icns" ]]
echo "已验证通用版应用、签名、图标、安装目录链接和校验和。"
