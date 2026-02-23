# LaboMax Windows Installer Build Script
# Requires: .NET SDK, WiX Toolset 4.0+

param(
    [string]$Configuration = "Release",
    [string]$Version = "1.0.0",
    [string]$OutputDir = ".\output"
)

$ErrorActionPreference = "Stop"

Write-Host "Building LaboMax Windows Installer v$Version" -ForegroundColor Cyan

# Paths
$ProjectRoot = (Get-Item $PSScriptRoot).Parent.Parent.FullName
$SrcDir = Join-Path $ProjectRoot "src"
$InstallerDir = $PSScriptRoot
$AssetsDir = Join-Path $InstallerDir "assets"
$BuildDir = Join-Path $ProjectRoot "publish\win-x64"

# Create output directory
if (-not (Test-Path $OutputDir)) {
    New-Item -ItemType Directory -Path $OutputDir | Out-Null
}

# Step 1: Build the application
Write-Host "`nStep 1: Building LaboMax..." -ForegroundColor Yellow

Push-Location $ProjectRoot
try {
    # Build Core service
    dotnet publish "$SrcDir\LaboMax.Core\LaboMax.Core.csproj" `
        -c $Configuration `
        -r win-x64 `
        --self-contained true `
        -p:PublishSingleFile=true `
        -p:Version=$Version `
        -o $BuildDir

    if ($LASTEXITCODE -ne 0) {
        throw "Build failed"
    }

    Write-Host "Build completed successfully" -ForegroundColor Green
}
finally {
    Pop-Location
}

# Step 2: Prepare assets
Write-Host "`nStep 2: Preparing assets..." -ForegroundColor Yellow

if (-not (Test-Path $AssetsDir)) {
    New-Item -ItemType Directory -Path $AssetsDir | Out-Null
}

# Create placeholder icon if not exists
$IconPath = Join-Path $AssetsDir "LaboMax.ico"
if (-not (Test-Path $IconPath)) {
    $LogoSource = Join-Path $ProjectRoot "Logo.png"
    if (Test-Path $LogoSource) {
        Write-Host "Converting logo to ICO format..."
        # Use ImageMagick if available, otherwise copy as placeholder
        if (Get-Command "magick" -ErrorAction SilentlyContinue) {
            magick convert $LogoSource -resize 256x256 $IconPath
        } else {
            Write-Host "Warning: ImageMagick not found. Using default icon." -ForegroundColor Yellow
        }
    }
}

# Create license RTF
$LicensePath = Join-Path $InstallerDir "license.rtf"
if (-not (Test-Path $LicensePath)) {
    $LicenseContent = @"
{\rtf1\ansi\deff0
{\fonttbl{\f0\fnil\fcharset0 Arial;}}
\viewkind4\uc1\pard\lang1033\f0\fs20

\b LaboMax End User License Agreement\b0\par
\par
Copyright (c) 2024 LaboMax Inc. All rights reserved.\par
\par
Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:\par
\par
The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.\par
\par
THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.\par
}
"@
    $LicenseContent | Out-File -FilePath $LicensePath -Encoding utf8
}

# Step 3: Build MSI with WiX
Write-Host "`nStep 3: Building MSI installer..." -ForegroundColor Yellow

$WxsFile = Join-Path $InstallerDir "LaboMax.wxs"
$MsiOutput = Join-Path $OutputDir "LaboMax-$Version-x64.msi"

# Check for WiX
if (-not (Get-Command "wix" -ErrorAction SilentlyContinue)) {
    Write-Host "Installing WiX Toolset..." -ForegroundColor Yellow
    dotnet tool install --global wix
}

# Build MSI
wix build $WxsFile `
    -d "ProjectDir=$InstallerDir\" `
    -d "BuildDir=$BuildDir\" `
    -d "Version=$Version" `
    -o $MsiOutput

if ($LASTEXITCODE -ne 0) {
    throw "MSI build failed"
}

Write-Host "MSI created: $MsiOutput" -ForegroundColor Green

# Step 4: Create portable ZIP
Write-Host "`nStep 4: Creating portable ZIP..." -ForegroundColor Yellow

$ZipOutput = Join-Path $OutputDir "LaboMax-$Version-win-x64-portable.zip"
Compress-Archive -Path "$BuildDir\*" -DestinationPath $ZipOutput -Force

Write-Host "ZIP created: $ZipOutput" -ForegroundColor Green

# Summary
Write-Host "`n================================" -ForegroundColor Cyan
Write-Host "Build completed successfully!" -ForegroundColor Green
Write-Host "Output files:" -ForegroundColor White
Write-Host "  MSI: $MsiOutput" -ForegroundColor Gray
Write-Host "  ZIP: $ZipOutput" -ForegroundColor Gray
Write-Host "================================" -ForegroundColor Cyan
