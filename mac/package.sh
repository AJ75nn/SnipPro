#!/bin/bash
# Makes dist/SnipPro-mac-<arch>.zip with SnipPro.app in it. It needs a Mac with the .NET SDK.
#   mac/package.sh arm64|x64 [version]
set -euo pipefail
cd "$(dirname "$0")"
arch=$1
case "$arch" in arm64|x64) ;; *) echo "Expected arm64 or x64" >&2; exit 1 ;; esac
version=${2:-$(dotnet msbuild SnipPro.Mac.csproj -getProperty:Version -nologo)}
[[ "$version" =~ ^[0-9]+\.[0-9]+\.[0-9]+$ ]] || exit 1
out=../dist/mac-$arch
app=$out/SnipPro.app/Contents
rm -rf "$out"
mkdir -p "$app/Resources" "$out/SnipPro.iconset"

dotnet publish SnipPro.Mac.csproj -c Release -r "osx-$arch" --self-contained -p:DebugType=none -p:Version="$version" -o "$app/MacOS"
clang -O2 -Wall -Werror -arch "${arch/x64/x86_64}" -mmacosx-version-min=14.0 start.c -o "$app/MacOS/SnipPro"
clang -O2 -Wall -Werror -fobjc-arc -arch "${arch/x64/x86_64}" -mmacosx-version-min=14.0 recognize.m -framework Vision -framework Foundation -o "$app/MacOS/SnipProVision"
lipo "$app/MacOS/SnipProVision" -verify_arch "${arch/x64/x86_64}"
sed "s/VERSION/$version/" Info.plist > "$app/Info.plist"
plutil -lint "$app/Info.plist"
test "$(plutil -extract CFBundleShortVersionString raw "$app/Info.plist")" = "$version"
lipo "$app/MacOS/SnipPro" -verify_arch "${arch/x64/x86_64}"

for size in 16 32 128; do
  sips -z $size $size ../docs/img/icon.png --out "$out/SnipPro.iconset/icon_${size}x$size.png" > /dev/null
  sips -z $((size * 2)) $((size * 2)) ../docs/img/icon.png --out "$out/SnipPro.iconset/icon_${size}x$size@2x.png" > /dev/null
done
cp ../docs/img/icon.png "$out/SnipPro.iconset/icon_256x256.png"
iconutil -c icns "$out/SnipPro.iconset" -o "$app/Resources/SnipPro.icns"

# Signed without an Apple account: Macs with Apple silicon start nothing unsigned, but the user still has to allow the app once.
# The hardened runtime makes macOS ignore the variables that load other libraries into a program. start.c does the same for those of .NET.
# shortcut: libraries of others are still allowed, until there is an Apple account to sign with and the entitlement for them can go.
codesign --force --deep --options runtime --entitlements SnipPro.entitlements --sign - "$out/SnipPro.app"
codesign --verify --deep "$out/SnipPro.app"
ditto -c -k --keepParent "$out/SnipPro.app" "../dist/SnipPro-mac-$arch.zip"
unzip -tq "../dist/SnipPro-mac-$arch.zip"
