#!/bin/bash
set -euo pipefail
cd "$(dirname "$0")/.."
arch="${1:-$(uname -m)}"
case "$arch" in
    arm64) hash=6a18078b78f98a9797d723925574996a7bf87f6cc3012aee9efa1e9977a0edd0 ;;
    x64|x86_64) arch=x64; hash=dee6bbed20d2538dde7f4a854fc2ac400ad4a9adc5d75c2711aeecf37e7af1f5 ;;
    *) echo "Use arm64 or x64." >&2; exit 1 ;;
esac
version=3.0.5
output="$PWD/dist/macos-$arch"
app="$output/FLAC-Downloader.app"
mkdir -p "$output" "$PWD/build/macos"
archive="$PWD/build/macos/sockseek-$version-$arch.tar.gz"
if [ ! -f "$archive" ]; then
    curl --fail --location --retry 2 "https://github.com/fiso64/sockseek/releases/download/v$version/sockseek_${version}_osx-$arch.tar.gz" -o "$archive.tmp"
    mv "$archive.tmp" "$archive"
fi
echo "$hash  $archive" | shasum -a 256 -c -
mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources"
dotnet publish macos/FLAC-Downloader.Mac.csproj -c Release -r "osx-$arch" --self-contained true -o "$app/Contents/MacOS"
engine="$app/Contents/MacOS/engine"
mkdir -p "$engine"
tar -xzf "$archive" -C "$engine"
if [ ! -x "$engine/sockseek" ]; then
    echo "Expected executable is missing from the verified Sockseek archive." >&2
    exit 1
fi
cp macos/Info.plist "$app/Contents/Info.plist"
cp LICENSE THIRD-PARTY-NOTICES.md "$app/Contents/Resources/"
cp third-party/sockseek-3.0.5-source.zip "$app/Contents/Resources/"
cp macos/README.md "$app/Contents/Resources/"
if command -v sips >/dev/null && sips -s format icns src/app.ico --out "$app/Contents/Resources/AppIcon.icns" >/dev/null 2>&1; then
    /usr/libexec/PlistBuddy -c "Add :CFBundleIconFile string AppIcon" "$app/Contents/Info.plist"
fi
codesign --force --deep --sign - "$app"
echo "Built $app"
