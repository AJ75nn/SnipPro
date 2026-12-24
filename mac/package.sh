#!/bin/bash
# Makes dist/SnipPro-mac-<arch>.zip with SnipPro.app in it. It needs a Mac with the .NET SDK.
#   mac/package.sh arm64|x64 [version]
set -euo pipefail
cd "$(dirname "$0")"
arch=$1
version=${2:-1.0.0}
out=../dist/mac-$arch
app=$out/SnipPro.app/Contents
rm -rf "$out"
mkdir -p "$app/Resources" "$out/SnipPro.iconset"

dotnet publish SnipPro.Mac.csproj -c Release -r "osx-$arch" --self-contained -p:DebugType=none -p:Version="$version" -o "$app/MacOS"
sed "s/VERSION/$version/" Info.plist > "$app/Info.plist"
plutil -lint "$app/Info.plist"

for size in 16 32 128; do
  sips -z $size $size ../docs/img/icon.png --out "$out/SnipPro.iconset/icon_${size}x$size.png" > /dev/null
  sips -z $((size * 2)) $((size * 2)) ../docs/img/icon.png --out "$out/SnipPro.iconset/icon_${size}x$size@2x.png" > /dev/null
done
cp ../docs/img/icon.png "$out/SnipPro.iconset/icon_256x256.png"
iconutil -c icns "$out/SnipPro.iconset" -o "$app/Resources/SnipPro.icns"

# Signed without an Apple account: Macs with Apple silicon start nothing unsigned, but the user still has to allow the app once.
# The hardened runtime keeps other programs from loading their code into SnipPro, which may see the screen.
codesign --force --deep --options runtime --entitlements SnipPro.entitlements --sign - "$out/SnipPro.app"
codesign --verify --deep "$out/SnipPro.app"
ditto -c -k --keepParent "$out/SnipPro.app" "../dist/SnipPro-mac-$arch.zip"
