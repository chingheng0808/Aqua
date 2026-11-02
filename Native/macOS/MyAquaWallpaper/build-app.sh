#!/bin/zsh
set -euo pipefail
cd "${0:A:h}"
swift build -c release
app="$PWD/dist/MyAquaWallpaper.app"
mkdir -p "$app/Contents/MacOS" "$app/Contents/Resources"
cp .build/release/MyAquaWallpaper "$app/Contents/MacOS/MyAquaWallpaper"
for resource in .build/release/*.bundle; do
    cp -R "$resource" "$app/Contents/Resources/"
done
cat > "$app/Contents/Info.plist" <<'PLIST'
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0"><dict>
<key>CFBundleIdentifier</key><string>com.myaqua.wallpaper</string>
<key>CFBundleName</key><string>MyAquaWallpaper</string>
<key>CFBundleDisplayName</key><string>MyAqua 桌面背景</string>
<key>CFBundleExecutable</key><string>MyAquaWallpaper</string>
<key>CFBundlePackageType</key><string>APPL</string>
<key>CFBundleShortVersionString</key><string>0.1.0</string>
<key>CFBundleVersion</key><string>1</string>
<key>LSMinimumSystemVersion</key><string>13.0</string>
<key>LSUIElement</key><true/>
<key>NSHighResolutionCapable</key><true/>
</dict></plist>
PLIST
codesign --force --sign - "$app"
print "已建立：$app"
print "開啟：open '$app'"
