#!/bin/sh
# Builds TempoTuneStudio.app and puts it in a disk image. Run on a Mac.
# Usage: ./package-mac.sh osx-arm64 (Apple chip) or ./package-mac.sh osx-x64 (Intel)
set -e
cd "$(dirname "$0")"
target="$1"
out="artifacts/$target"
app="$out/image/TempoTuneStudio.app"

rm -rf "$out"
mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources"
dotnet publish App -c Release -r "$target" --self-contained -p:DebugType=none -o "$app/Contents/MacOS"
cp Info.plist "$app/Contents/"
cp icon.icns "$app/Contents/Resources/"
ln -s /Applications "$out/image/Applications"

# Not a real signature, but Macs with an Apple chip refuse to start an app without any
codesign --force --deep --sign - "$app"
codesign --verify --deep "$app"
hdiutil create -quiet -volname TempoTuneStudio -srcfolder "$out/image" -format UDZO \
    "artifacts/TempoTuneStudio-$target.dmg"
