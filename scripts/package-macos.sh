#!/usr/bin/env bash
set -euo pipefail
stage=$1 dist=$2 name=$3 version=$4
app=$(dirname "$stage")/v2rayN.app
mkdir -p "$app/Contents/Resources"
cp "$stage/v2rayN.icns" "$app/Contents/Resources/AppIcon.icns"
mv "$stage" "$app/Contents/MacOS"
touch "$app/Contents/MacOS/NotStoreConfigHere.txt"
cat > "$app/Contents/Info.plist" <<EOF
<?xml version="1.0" encoding="UTF-8"?>
<plist version="1.0"><dict>
<key>CFBundleExecutable</key><string>v2rayN</string>
<key>CFBundleIdentifier</key><string>io.github.ypominai.v2rayn-qol-ru</string>
<key>CFBundleName</key><string>v2rayN QoL RU</string>
<key>CFBundleIconFile</key><string>AppIcon</string>
<key>CFBundlePackageType</key><string>APPL</string>
<key>CFBundleShortVersionString</key><string>$version</string>
<key>CFBundleVersion</key><string>$GITHUB_RUN_NUMBER</string>
</dict></plist>
EOF
plutil -lint "$app/Contents/Info.plist"
lipo -verify_arch arm64 "$app/Contents/MacOS/v2rayN"
codesign --force --deep --sign - "$app"
codesign --verify --deep --strict "$app"
ditto -c -k --keepParent "$app" "$dist/$name.zip"
hdiutil create -quiet -volname 'v2rayN QoL RU' -srcfolder "$app" -format UDZO "$dist/$name.dmg"
hdiutil verify "$dist/$name.dmg"
