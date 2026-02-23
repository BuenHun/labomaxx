#!/bin/bash
# LaboMax macOS Installer Build Script
# Requires: Xcode Command Line Tools, .NET SDK

set -e

VERSION="${1:-1.0.0}"
CONFIGURATION="${2:-Release}"
OUTPUT_DIR="${3:-./output}"

echo "Building LaboMax macOS Installer v$VERSION"

# Paths
SCRIPT_DIR="$(cd "$(dirname "$0")" && pwd)"
PROJECT_ROOT="$(dirname "$(dirname "$SCRIPT_DIR")")"
SRC_DIR="$PROJECT_ROOT/src"
BUILD_DIR="$PROJECT_ROOT/publish/osx"
APP_NAME="LaboMax"
BUNDLE_ID="io.labomax.agent"

# Create output directory
mkdir -p "$OUTPUT_DIR"

# Step 1: Build for both architectures
echo ""
echo "Step 1: Building LaboMax for macOS..."

# Build for Apple Silicon (arm64)
echo "Building for arm64..."
dotnet publish "$SRC_DIR/LaboMax.Core/LaboMax.Core.csproj" \
    -c "$CONFIGURATION" \
    -r osx-arm64 \
    --self-contained true \
    -p:PublishSingleFile=true \
    -p:Version="$VERSION" \
    -o "$BUILD_DIR/arm64"

# Build for Intel (x64)
echo "Building for x64..."
dotnet publish "$SRC_DIR/LaboMax.Core/LaboMax.Core.csproj" \
    -c "$CONFIGURATION" \
    -r osx-x64 \
    --self-contained true \
    -p:PublishSingleFile=true \
    -p:Version="$VERSION" \
    -o "$BUILD_DIR/x64"

echo "Build completed successfully"

# Step 2: Create Universal Binary
echo ""
echo "Step 2: Creating Universal Binary..."

mkdir -p "$BUILD_DIR/universal"

# Create universal binary using lipo
if [ -f "$BUILD_DIR/arm64/LaboMax" ] && [ -f "$BUILD_DIR/x64/LaboMax" ]; then
    lipo -create \
        "$BUILD_DIR/arm64/LaboMax" \
        "$BUILD_DIR/x64/LaboMax" \
        -output "$BUILD_DIR/universal/LaboMax"
    echo "Universal binary created"
else
    # Fallback to arm64 if both aren't available
    cp "$BUILD_DIR/arm64/LaboMax" "$BUILD_DIR/universal/LaboMax" 2>/dev/null || \
    cp "$BUILD_DIR/x64/LaboMax" "$BUILD_DIR/universal/LaboMax"
    echo "Warning: Using single architecture binary"
fi

# Step 3: Create App Bundle
echo ""
echo "Step 3: Creating App Bundle..."

APP_BUNDLE="$BUILD_DIR/$APP_NAME.app"
rm -rf "$APP_BUNDLE"

# Create bundle structure
mkdir -p "$APP_BUNDLE/Contents/MacOS"
mkdir -p "$APP_BUNDLE/Contents/Resources"

# Copy executable
cp "$BUILD_DIR/universal/LaboMax" "$APP_BUNDLE/Contents/MacOS/$APP_NAME"
chmod +x "$APP_BUNDLE/Contents/MacOS/$APP_NAME"

# Copy resources
if [ -f "$PROJECT_ROOT/Logo.png" ]; then
    cp "$PROJECT_ROOT/Logo.png" "$APP_BUNDLE/Contents/Resources/AppIcon.png"
fi

# Create Info.plist
cat > "$APP_BUNDLE/Contents/Info.plist" << EOF
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
    <key>CFBundleName</key>
    <string>$APP_NAME</string>
    <key>CFBundleDisplayName</key>
    <string>LaboMax</string>
    <key>CFBundleIdentifier</key>
    <string>$BUNDLE_ID</string>
    <key>CFBundleVersion</key>
    <string>$VERSION</string>
    <key>CFBundleShortVersionString</key>
    <string>$VERSION</string>
    <key>CFBundlePackageType</key>
    <string>APPL</string>
    <key>CFBundleSignature</key>
    <string>????</string>
    <key>CFBundleExecutable</key>
    <string>$APP_NAME</string>
    <key>CFBundleIconFile</key>
    <string>AppIcon</string>
    <key>LSMinimumSystemVersion</key>
    <string>12.0</string>
    <key>LSApplicationCategoryType</key>
    <string>public.app-category.productivity</string>
    <key>NSHighResolutionCapable</key>
    <true/>
    <key>NSHumanReadableCopyright</key>
    <string>Copyright © 2024 LaboMax Inc. All rights reserved.</string>
    <key>LSUIElement</key>
    <false/>
    <key>NSPrincipalClass</key>
    <string>NSApplication</string>
</dict>
</plist>
EOF

echo "App bundle created: $APP_BUNDLE"

# Step 4: Code Sign (if certificate available)
echo ""
echo "Step 4: Code Signing..."

SIGNING_IDENTITY="${SIGNING_IDENTITY:-}"
if [ -n "$SIGNING_IDENTITY" ]; then
    codesign --force --deep --sign "$SIGNING_IDENTITY" \
        --options runtime \
        --entitlements "$SCRIPT_DIR/entitlements.plist" \
        "$APP_BUNDLE"
    echo "Code signed with: $SIGNING_IDENTITY"
else
    echo "Warning: No signing identity provided. Skipping code signing."
    echo "Set SIGNING_IDENTITY environment variable to sign the app."
fi

# Step 5: Create PKG Installer
echo ""
echo "Step 5: Creating PKG Installer..."

PKG_OUTPUT="$OUTPUT_DIR/LaboMax-$VERSION-macOS.pkg"

pkgbuild --root "$BUILD_DIR" \
    --component-plist "$SCRIPT_DIR/component.plist" \
    --identifier "$BUNDLE_ID" \
    --version "$VERSION" \
    --install-location "/Applications" \
    --scripts "$SCRIPT_DIR/scripts" \
    "$PKG_OUTPUT.component"

# Create distribution
cat > "$BUILD_DIR/distribution.xml" << EOF
<?xml version="1.0" encoding="utf-8"?>
<installer-gui-script minSpecVersion="2">
    <title>LaboMax</title>
    <organization>io.labomax</organization>
    <domains enable_localSystem="true"/>
    <options customize="never" require-scripts="true" rootVolumeOnly="true"/>
    <welcome file="welcome.html"/>
    <license file="license.html"/>
    <conclusion file="conclusion.html"/>
    <pkg-ref id="$BUNDLE_ID"/>
    <choices-outline>
        <line choice="default">
            <line choice="$BUNDLE_ID"/>
        </line>
    </choices-outline>
    <choice id="default"/>
    <choice id="$BUNDLE_ID" visible="false">
        <pkg-ref id="$BUNDLE_ID"/>
    </choice>
    <pkg-ref id="$BUNDLE_ID" version="$VERSION" onConclusion="none">LaboMax-$VERSION-macOS.pkg.component</pkg-ref>
</installer-gui-script>
EOF

productbuild --distribution "$BUILD_DIR/distribution.xml" \
    --resources "$SCRIPT_DIR/resources" \
    --package-path "$OUTPUT_DIR" \
    "$PKG_OUTPUT"

rm -f "$PKG_OUTPUT.component"

echo "PKG created: $PKG_OUTPUT"

# Step 6: Create DMG
echo ""
echo "Step 6: Creating DMG..."

DMG_OUTPUT="$OUTPUT_DIR/LaboMax-$VERSION-macOS.dmg"
DMG_TEMP="$BUILD_DIR/dmg_temp"

rm -rf "$DMG_TEMP"
mkdir -p "$DMG_TEMP"
cp -R "$APP_BUNDLE" "$DMG_TEMP/"

# Create Applications symlink
ln -s /Applications "$DMG_TEMP/Applications"

# Create DMG
hdiutil create -volname "LaboMax" \
    -srcfolder "$DMG_TEMP" \
    -ov -format UDZO \
    "$DMG_OUTPUT"

rm -rf "$DMG_TEMP"

echo "DMG created: $DMG_OUTPUT"

# Summary
echo ""
echo "================================"
echo "Build completed successfully!"
echo "Output files:"
echo "  PKG: $PKG_OUTPUT"
echo "  DMG: $DMG_OUTPUT"
echo "================================"
