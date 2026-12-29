#!/bin/bash
# Usage: macOS/build.sh [--app-only]
set -euo pipefail
cd "$(dirname "$0")"
version=$(sed -nE 's/.*AssemblyFileVersion\("([0-9]+\.[0-9]+\.[0-9]+)\.0"\).*/\1/p' ../src/Info.cs)
[[ -n "$version" ]] || { echo "无法读取 src/Info.cs 的 AssemblyFileVersion" >&2; exit 1; }
mkdir -p .build dist
scratch=$(mktemp -d "$PWD/.build/pack.XXXXXX")
trap 'rm -rf "$scratch"' EXIT
app="$scratch/Voluma.app"
icon="$scratch/Voluma.iconset"
mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources" "$icon"
args=(--arch arm64 --arch x86_64 -c release)
swift build "${args[@]}" --product Voluma
bin=$(swift build "${args[@]}" --show-bin-path)
install -m 755 "$bin/Voluma" "$app/Contents/MacOS/Voluma"
for arch in arm64 x86_64; do lipo "$app/Contents/MacOS/Voluma" -verify_arch "$arch"; done
sed "s/VERSION/$version/g" Resources/Info.plist > "$app/Contents/Info.plist"
plutil -lint "$app/Contents/Info.plist"
swift Resources/Icon.swift "$icon"
iconutil -c icns "$icon" -o "$app/Contents/Resources/Voluma.icns"

identity="${VOLUMA_SIGN_IDENTITY:--}"
profile="${VOLUMA_NOTARY_PROFILE:-}"
sign=(--force --options runtime --sign "$identity")
if [[ "$identity" != "-" ]]; then sign+=(--timestamp); fi
if [[ -n "$profile" && "$identity" == "-" ]]; then
    echo "公证需要指定 Developer ID Application 签名身份" >&2
    exit 1
fi
codesign "${sign[@]}" "$app"
codesign --verify --deep --strict --all-architectures "$app"
if [[ -e dist/Voluma.app ]]; then mv dist/Voluma.app "$scratch/previous.app"; fi
mv "$app" dist/Voluma.app
echo "Voluma $version → $PWD/dist/Voluma.app"
[[ "${1:-}" != "--app-only" ]] || exit 0

mkdir "$scratch/image"
ditto dist/Voluma.app "$scratch/image/Voluma.app"
ln -s /Applications "$scratch/image/Applications"
dmg="$scratch/Voluma.dmg"
hdiutil create -quiet -volname Voluma -srcfolder "$scratch/image" -fs HFS+ -format UDZO "$dmg"
if [[ "$identity" != "-" ]]; then codesign --timestamp --sign "$identity" "$dmg"; fi
if [[ -n "$profile" ]]; then
    xcrun notarytool submit "$dmg" --keychain-profile "$profile" --wait
    xcrun stapler staple "$dmg"
    xcrun stapler validate "$dmg"
fi
hdiutil verify -quiet "$dmg"
mv -f "$dmg" dist/Voluma.dmg
(cd dist && shasum -a 256 Voluma.dmg > Voluma.dmg.sha256)
echo "Voluma $version → $PWD/dist/Voluma.dmg"
