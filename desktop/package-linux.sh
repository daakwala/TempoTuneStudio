#!/bin/sh
# Builds the package for Ubuntu 22.04 or newer. Needs dpkg-deb, which Ubuntu has.
# FFmpeg decides how old the system may be: it needs glibc 2.35.
set -e
cd "$(dirname "$0")"
umask 022
out="artifacts/linux"
root="$out/package"
version="$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' App/App.csproj)"

rm -rf "$out"
mkdir -p "$root/DEBIAN" "$root/usr/bin" "$root/usr/lib" "$root/usr/share/applications" \
    "$root/usr/share/icons/hicolor/256x256/apps" "$root/usr/share/doc/tempotunestudio"
dotnet publish App -c Release -r linux-x64 --self-contained -p:DebugType=none -o "$out/TempoTuneStudio"
find "$out/TempoTuneStudio" -type f -exec chmod 644 {} +
chmod 755 "$out/TempoTuneStudio/TempoTuneStudio" "$out/TempoTuneStudio/createdump"

mv "$out/TempoTuneStudio" "$root/usr/lib/tempotunestudio"
ln -s ../lib/tempotunestudio/TempoTuneStudio "$root/usr/bin/tempotunestudio"
cp tempotunestudio.desktop "$root/usr/share/applications/"
cp App/Assets/logo.png "$root/usr/share/icons/hicolor/256x256/apps/tempotunestudio.png"
cp THIRD_PARTY.md "$root/usr/share/doc/tempotunestudio/copyright"
cat > "$root/DEBIAN/control" <<END
Package: tempotunestudio
Version: $version
Architecture: amd64
Maintainer: TempoTuneStudio <noreply@tempotunestudio.invalid>
Section: sound
Priority: optional
Installed-Size: $(du -sk "$root/usr" | cut -f1)
Depends: libc6 (>= 2.35), libstdc++6, libgcc-s1, libfontconfig1, libx11-6, libxext6, libxrandr2, libxi6, libxcursor1, libice6, libsm6, libudev1, libpulse0, libssl3t64 | libssl3, ca-certificates, xdg-utils
Recommends: xdg-desktop-portal
Description: Adjust pitch and tempo of any song or video
 Plays a video or audio file while you change its pitch and tempo, estimates
 the key of the song, and exports the result.
END
dpkg-deb --build --root-owner-group "$root" "artifacts/TempoTuneStudio-Ubuntu.deb"
