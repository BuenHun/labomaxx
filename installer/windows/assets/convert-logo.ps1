# Logo Conversion Script for Windows Installer
# Converts Logo.png to ICO format with multiple sizes

param(
    [string]$SourceLogo = "..\..\Logo.png",
    [string]$OutputDir = "."
)

$ErrorActionPreference = "Stop"

Write-Host "LaboMax Logo Conversion for Windows Installer" -ForegroundColor Cyan

# Output paths
$IcoPath = Join-Path $OutputDir "LaboMax.ico"
$BmpBannerPath = Join-Path $OutputDir "banner.bmp"
$BmpDialogPath = Join-Path $OutputDir "dialog.bmp"

# Check if ImageMagick is available
$magickAvailable = Get-Command "magick" -ErrorAction SilentlyContinue

if ($magickAvailable) {
    Write-Host "Using ImageMagick for conversion..." -ForegroundColor Green

    # Create ICO with multiple sizes (16, 32, 48, 64, 128, 256)
    magick convert $SourceLogo `
        -background transparent `
        '(' -clone 0 -resize 16x16 ')' `
        '(' -clone 0 -resize 32x32 ')' `
        '(' -clone 0 -resize 48x48 ')' `
        '(' -clone 0 -resize 64x64 ')' `
        '(' -clone 0 -resize 128x128 ')' `
        '(' -clone 0 -resize 256x256 ')' `
        -delete 0 `
        $IcoPath

    Write-Host "Created: $IcoPath" -ForegroundColor Green

    # Create WiX banner (493x58)
    magick convert $SourceLogo `
        -resize 58x58 `
        -gravity West `
        -extent 493x58 `
        -background white `
        $BmpBannerPath

    Write-Host "Created: $BmpBannerPath" -ForegroundColor Green

    # Create WiX dialog background (493x312)
    magick convert $SourceLogo `
        -resize 200x200 `
        -gravity Center `
        -extent 493x312 `
        -background white `
        $BmpDialogPath

    Write-Host "Created: $BmpDialogPath" -ForegroundColor Green
}
else {
    Write-Host "ImageMagick not found. Using .NET for basic conversion..." -ForegroundColor Yellow

    # Use .NET System.Drawing for basic ICO creation
    Add-Type -AssemblyName System.Drawing

    $sourceImage = [System.Drawing.Image]::FromFile((Resolve-Path $SourceLogo))

    # Create ICO file manually
    $sizes = @(16, 32, 48, 256)
    $iconData = New-Object System.IO.MemoryStream
    $writer = New-Object System.IO.BinaryWriter($iconData)

    # ICO header
    $writer.Write([Int16]0)      # Reserved
    $writer.Write([Int16]1)      # Type (1 = ICO)
    $writer.Write([Int16]$sizes.Count) # Number of images

    $imageDataOffset = 6 + ($sizes.Count * 16) # Header + directory entries
    $imageDataList = @()

    foreach ($size in $sizes) {
        $bitmap = New-Object System.Drawing.Bitmap($sourceImage, $size, $size)
        $ms = New-Object System.IO.MemoryStream
        $bitmap.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
        $imageBytes = $ms.ToArray()
        $imageDataList += ,$imageBytes

        # Directory entry
        $writer.Write([Byte]$(if ($size -eq 256) { 0 } else { $size })) # Width
        $writer.Write([Byte]$(if ($size -eq 256) { 0 } else { $size })) # Height
        $writer.Write([Byte]0)   # Color palette
        $writer.Write([Byte]0)   # Reserved
        $writer.Write([Int16]1)  # Color planes
        $writer.Write([Int16]32) # Bits per pixel
        $writer.Write([Int32]$imageBytes.Length) # Size
        $writer.Write([Int32]$imageDataOffset)   # Offset

        $imageDataOffset += $imageBytes.Length

        $bitmap.Dispose()
        $ms.Dispose()
    }

    # Write image data
    foreach ($imageBytes in $imageDataList) {
        $writer.Write($imageBytes)
    }

    $writer.Flush()
    [System.IO.File]::WriteAllBytes($IcoPath, $iconData.ToArray())

    $writer.Dispose()
    $iconData.Dispose()
    $sourceImage.Dispose()

    Write-Host "Created: $IcoPath (basic)" -ForegroundColor Green
    Write-Host "Note: Install ImageMagick for better quality banners" -ForegroundColor Yellow
}

Write-Host "`nLogo conversion completed!" -ForegroundColor Cyan
