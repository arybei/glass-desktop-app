#!/bin/bash
# Builds the iPhone app on a Mac with Xcode: ios/build.sh → ios/out/GlassDesktop.ipa (not signed; the installer signs it with your Apple ID) and a simulator version.
set -e; cd "$(dirname "$0")"; rm -rf out; mkdir -p out/icons; swift icon.swift out/icons
make() { # sdk app
  xcodebuild -project GlassDesktop.xcodeproj -alltargets -configuration Release -sdk "$1" -arch arm64 ONLY_ACTIVE_ARCH=NO SYMROOT="$PWD/out/build-$1" OBJROOT="$PWD/out/obj-$1" build > "out/$1.log" 2>&1 || { grep -E "rror:" "out/$1.log" | sort -u | head -30; return 1; }
  mkdir -p "$(dirname "$2")"; cp -R "out/build-$1/Release-$1/GlassDesktop.app" "$2"; cp out/icons/*.png "$2/"; mkdir -p "$2/PlugIns"; cp -R "out/build-$1/Release-$1/Broadcast.appex" "$2/PlugIns/"; P=/usr/libexec/PlistBuddy
  $P -c "Add :CFBundleIcons dict" -c "Add :CFBundleIcons:CFBundlePrimaryIcon dict" -c "Add :CFBundleIcons:CFBundlePrimaryIcon:CFBundleIconFiles array" "$2/Info.plist"
  for i in Icon60 Icon40 Icon29; do $P -c "Add :CFBundleIcons:CFBundlePrimaryIcon:CFBundleIconFiles: string $i" "$2/Info.plist"; done
  # Without this file Shortcuts does not see the action.
  grep -q SendLoginCode "$2/Metadata.appintents/extract.actionsdata" || { echo "error: the shortcut action is missing"; return 1; }
}
make iphoneos out/Payload/GlassDesktop.app & a=$!
make iphonesimulator out/Simulator/GlassDesktop.app & b=$!
wait $a; wait $b
(cd out && zip -qr GlassDesktop.ipa Payload); ls -l out/GlassDesktop.ipa
