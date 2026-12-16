#!/usr/bin/env bash
# Builds Flick.app and zips it.
#
#   apps/macos/bundle.sh <version> <output dir>
#
# Leaves <output dir>/Flick.app and <output dir>/Flick-mac.zip. SwiftPM builds a bare executable and a menu bar
# app has to be a bundle: start at login registers a bundle, not a file, and the permission prompts read their
# reasons from Info.plist. There is no Xcode project, on purpose: the package is plain text a CI runner can
# build, and this script is the whole of what Xcode would have added.
#
# The signature is ad hoc. Apple Silicon refuses to run unsigned code at all, so this is the least that
# launches; it is not a Developer ID and the app is not notarised, so Gatekeeper still has to be told to open
# it the first time. An ad hoc signature is also a different identity on every build, which is why macOS asks
# for each permission again after an update.
set -euo pipefail

version="${1:?usage: bundle.sh <version> <output dir>}"
out="${2:?usage: bundle.sh <version> <output dir>}"

# The version is written into Info.plist as it stands and comes from a tag name, which may hold anything a
# ref may: angle brackets included.
if [[ ! "$version" =~ ^[0-9]+\.[0-9]+\.[0-9]+(-[0-9A-Za-z.]+)?$ ]]; then
    echo "bundle.sh: '$version' is not a version like 1.0.0 or 1.0.0-rc.1" >&2
    exit 1
fi

mkdir -p "$out"
out="$(cd "$out" && pwd)"
cd "$(dirname "$0")"

# Both architectures in one file, so one download runs on an Intel Mac and an Apple Silicon one.
build=(swift build -c release --arch arm64 --arch x86_64 -Xswiftc -warnings-as-errors)
"${build[@]}"
bin="$("${build[@]}" --show-bin-path)"

app="$out/Flick.app"
rm -rf "$app"
mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources"
cp "$bin/Flick" "$app/Contents/MacOS/Flick"

# SwiftPM puts the app's and the core's resources (the IBM Plex fonts, the theme seeds) in <package>_<target>.bundle
# folders beside the executable; Bundle.module finds them in Contents/Resources.
for b in "$bin"/*.bundle; do
    if [ -d "$b" ]; then cp -R "$b" "$app/Contents/Resources/"; fi
done

# The icon is rendered in CI (step 1.4 of .agent/PLAN-macos.md) and committed as Resources/Flick.icns.
# Without it the build still works and the app wears the generic icon; the release job refuses that (11.1).
icon_key=""
if [ -f Resources/Flick.icns ]; then
    cp Resources/Flick.icns "$app/Contents/Resources/Flick.icns"
    icon_key="<key>CFBundleIconFile</key><string>Flick</string>"
else
    echo "bundle.sh: Resources/Flick.icns is missing; building with the generic icon" >&2
fi

# CFBundleVersion takes numbers only, so a prerelease suffix stays on the display version alone.
cat > "$app/Contents/Info.plist" <<PLIST
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
  <key>CFBundleName</key>
  <string>Flick</string>
  <key>CFBundleDisplayName</key>
  <string>Flick</string>
  <key>CFBundleIdentifier</key>
  <string>dev.akshitbansal.flick</string>
  $icon_key
  <key>CFBundleExecutable</key>
  <string>Flick</string>
  <key>CFBundlePackageType</key>
  <string>APPL</string>
  <key>CFBundleInfoDictionaryVersion</key>
  <string>6.0</string>
  <key>CFBundleShortVersionString</key>
  <string>$version</string>
  <key>CFBundleVersion</key>
  <string>${version%%-*}</string>
  <key>LSMinimumSystemVersion</key>
  <string>13.0</string>
  <key>LSUIElement</key>
  <true/>
  <key>NSDesktopFolderUsageDescription</key>
  <string>Flick indexes the names of the files on your Desktop so you can find and open them. It also saves your screenshots and recordings there when you pick it as the capture folder.</string>
  <key>NSDocumentsFolderUsageDescription</key>
  <string>Flick indexes the names of the files in Documents so you can find and open them. It also saves your screenshots and recordings there when you pick it as the capture folder.</string>
  <key>NSDownloadsFolderUsageDescription</key>
  <string>Flick indexes the names of the files in Downloads so you can find and open them. It also saves your screenshots and recordings there when you pick it as the capture folder.</string>
  <key>NSRemovableVolumesUsageDescription</key>
  <string>Flick indexes the names of the files on external drives so you can find and open them. It also saves your screenshots and recordings there when you pick it as the capture folder.</string>
  <key>NSAppleEventsUsageDescription</key>
  <string>Flick asks System Events and Finder to restart, shut down, sign out and empty the Trash.</string>
  <key>NSMicrophoneUsageDescription</key>
  <string>Flick records your microphone only when you choose a recording sound option that uses it.</string>
  <key>NSHighResolutionCapable</key>
  <true/>
</dict>
</plist>
PLIST
plutil -lint "$app/Contents/Info.plist"

codesign --force --sign - "$app"
codesign --verify --strict "$app"

# ditto rather than zip: it keeps the bundle's symlinks and extended attributes, which is what the signature
# was computed over.
rm -f "$out/Flick-mac.zip"
ditto -c -k --keepParent "$app" "$out/Flick-mac.zip"
echo "bundle: $out/Flick-mac.zip"
