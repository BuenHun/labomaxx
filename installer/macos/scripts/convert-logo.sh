#!/bin/bash
# Logo Conversion Script for macOS Installer
# Converts Logo.png to ICNS format with all required sizes

set -e

SOURCE_LOGO="${1:-../../Logo.png}"
OUTPUT_DIR="${2:-.}"
ICONSET_DIR="$OUTPUT_DIR/LaboMax.iconset"
ICNS_PATH="$OUTPUT_DIR/LaboMax.icns"

echo "LaboMax Logo Conversion for macOS Installer"
echo "============================================"

# Check if source exists
if [ ! -f "$SOURCE_LOGO" ]; then
    echo "Error: Source logo not found: $SOURCE_LOGO"
    exit 1
fi

# Create iconset directory
rm -rf "$ICONSET_DIR"
mkdir -p "$ICONSET_DIR"

# Check for sips (macOS built-in)
if command -v sips &> /dev/null; then
    echo "Using sips for conversion..."

    # Generate all required sizes for macOS iconset
    # Standard sizes
    sips -z 16 16     "$SOURCE_LOGO" --out "$ICONSET_DIR/icon_16x16.png" > /dev/null
    sips -z 32 32     "$SOURCE_LOGO" --out "$ICONSET_DIR/icon_16x16@2x.png" > /dev/null
    sips -z 32 32     "$SOURCE_LOGO" --out "$ICONSET_DIR/icon_32x32.png" > /dev/null
    sips -z 64 64     "$SOURCE_LOGO" --out "$ICONSET_DIR/icon_32x32@2x.png" > /dev/null
    sips -z 128 128   "$SOURCE_LOGO" --out "$ICONSET_DIR/icon_128x128.png" > /dev/null
    sips -z 256 256   "$SOURCE_LOGO" --out "$ICONSET_DIR/icon_128x128@2x.png" > /dev/null
    sips -z 256 256   "$SOURCE_LOGO" --out "$ICONSET_DIR/icon_256x256.png" > /dev/null
    sips -z 512 512   "$SOURCE_LOGO" --out "$ICONSET_DIR/icon_256x256@2x.png" > /dev/null
    sips -z 512 512   "$SOURCE_LOGO" --out "$ICONSET_DIR/icon_512x512.png" > /dev/null
    sips -z 1024 1024 "$SOURCE_LOGO" --out "$ICONSET_DIR/icon_512x512@2x.png" > /dev/null

    echo "Generated iconset with all sizes"

    # Convert iconset to icns
    if command -v iconutil &> /dev/null; then
        iconutil -c icns "$ICONSET_DIR" -o "$ICNS_PATH"
        echo "Created: $ICNS_PATH"
    else
        echo "Warning: iconutil not available (not on macOS?)"
    fi

elif command -v magick &> /dev/null; then
    echo "Using ImageMagick for conversion..."

    # Generate sizes with ImageMagick
    for size in 16 32 64 128 256 512 1024; do
        magick convert "$SOURCE_LOGO" -resize ${size}x${size} "$ICONSET_DIR/icon_${size}x${size}.png"
    done

    # Create retina versions
    cp "$ICONSET_DIR/icon_32x32.png" "$ICONSET_DIR/icon_16x16@2x.png"
    cp "$ICONSET_DIR/icon_64x64.png" "$ICONSET_DIR/icon_32x32@2x.png"
    cp "$ICONSET_DIR/icon_256x256.png" "$ICONSET_DIR/icon_128x128@2x.png"
    cp "$ICONSET_DIR/icon_512x512.png" "$ICONSET_DIR/icon_256x256@2x.png"
    cp "$ICONSET_DIR/icon_1024x1024.png" "$ICONSET_DIR/icon_512x512@2x.png"

    # Rename standard sizes
    mv "$ICONSET_DIR/icon_16x16.png" "$ICONSET_DIR/icon_16x16.png" 2>/dev/null || true
    mv "$ICONSET_DIR/icon_32x32.png" "$ICONSET_DIR/icon_32x32.png" 2>/dev/null || true
    mv "$ICONSET_DIR/icon_128x128.png" "$ICONSET_DIR/icon_128x128.png" 2>/dev/null || true
    mv "$ICONSET_DIR/icon_256x256.png" "$ICONSET_DIR/icon_256x256.png" 2>/dev/null || true
    mv "$ICONSET_DIR/icon_512x512.png" "$ICONSET_DIR/icon_512x512.png" 2>/dev/null || true
    rm -f "$ICONSET_DIR/icon_64x64.png" "$ICONSET_DIR/icon_1024x1024.png"

    echo "Generated iconset"
else
    echo "Error: Neither sips nor ImageMagick found"
    exit 1
fi

# Create DMG background image
BACKGROUND_DIR="$OUTPUT_DIR/resources"
mkdir -p "$BACKGROUND_DIR"

if command -v magick &> /dev/null; then
    # Create 600x400 background with logo centered
    magick convert "$SOURCE_LOGO" \
        -resize 200x200 \
        -gravity center \
        -background '#f0f4f8' \
        -extent 600x400 \
        "$BACKGROUND_DIR/dmg-background.png"
    echo "Created: $BACKGROUND_DIR/dmg-background.png"
elif command -v sips &> /dev/null; then
    # Simple resize for background
    sips -z 200 200 "$SOURCE_LOGO" --out "$BACKGROUND_DIR/dmg-background.png" > /dev/null
    echo "Created: $BACKGROUND_DIR/dmg-background.png (basic)"
fi

# Copy logo to resources for installer
cp "$SOURCE_LOGO" "$BACKGROUND_DIR/logo.png"
echo "Copied: $BACKGROUND_DIR/logo.png"

# Create installer background
if command -v magick &> /dev/null; then
    magick convert "$SOURCE_LOGO" \
        -resize 80x80 \
        -gravity NorthWest \
        -background white \
        -extent 620x418 \
        "$BACKGROUND_DIR/installer-background.png"
    echo "Created: $BACKGROUND_DIR/installer-background.png"
fi

# Cleanup
rm -rf "$ICONSET_DIR"

echo ""
echo "Logo conversion completed!"
echo "=========================="
