#Requires -Version 7.0
<#
.SYNOPSIS
    LaboMax Unified Installer Builder
    Creates professional installation packages like Adobe products

.DESCRIPTION
    Builds multiple installer formats:
    - MSI (Windows Installer) - Enterprise deployment
    - MSIX (Modern Package) - Windows 10/11 Store-style
    - Portable ZIP - No installation required
    - Self-extracting EXE - Single file installer

.PARAMETER Version
    Product version (default: 1.0.0)

.PARAMETER Configuration
    Build configuration (default: Release)

.PARAMETER Formats
    Installer formats to build: All, MSI, MSIX, ZIP, EXE (default: All)

.PARAMETER Sign
    Sign packages with certificate

.EXAMPLE
    .\build-installer.ps1 -Version "1.2.0" -Formats MSI,MSIX
#>

param(
    [string]$Version = "1.0.0",
    [ValidateSet("Debug", "Release")]
    [string]$Configuration = "Release",
    [ValidateSet("All", "MSI", "MSIX", "ZIP", "EXE")]
    [string[]]$Formats = @("All"),
    [switch]$Sign,
    [string]$CertificatePath = ""
)

$ErrorActionPreference = "Stop"
$ProgressPreference = "SilentlyContinue"

# Colors
$colors = @{
    Title = "Cyan"
    Success = "Green"
    Warning = "Yellow"
    Error = "Red"
    Info = "White"
    Dim = "DarkGray"
}

function Write-Banner {
    Write-Host @"

  ██╗      █████╗ ██████╗  ██████╗ ███╗   ███╗ █████╗ ██╗  ██╗
  ██║     ██╔══██╗██╔══██╗██╔═══██╗████╗ ████║██╔══██╗╚██╗██╔╝
  ██║     ███████║██████╔╝██║   ██║██╔████╔██║███████║ ╚███╔╝
  ██║     ██╔══██║██╔══██╗██║   ██║██║╚██╔╝██║██╔══██║ ██╔██╗
  ███████╗██║  ██║██████╔╝╚██████╔╝██║ ╚═╝ ██║██║  ██║██╔╝ ██╗
  ╚══════╝╚═╝  ╚═╝╚═════╝  ╚═════╝ ╚═╝     ╚═╝╚═╝  ╚═╝╚═╝  ╚═╝

            Installer Builder v$Version
            ═══════════════════════════

"@ -ForegroundColor $colors.Title
}

function Write-Step {
    param([string]$Step, [string]$Message)
    Write-Host "[$Step] " -ForegroundColor $colors.Title -NoNewline
    Write-Host $Message -ForegroundColor $colors.Info
}

function Write-Success {
    param([string]$Message)
    Write-Host "  ✓ " -ForegroundColor $colors.Success -NoNewline
    Write-Host $Message -ForegroundColor $colors.Info
}

function Write-Warning {
    param([string]$Message)
    Write-Host "  ⚠ " -ForegroundColor $colors.Warning -NoNewline
    Write-Host $Message -ForegroundColor $colors.Info
}

# Start
Write-Banner

$ProjectRoot = $PSScriptRoot
$OutputDir = Join-Path $ProjectRoot "dist"
$PublishDir = Join-Path $ProjectRoot "publish"

# Create output directory
New-Item -ItemType Directory -Path $OutputDir -Force | Out-Null

# Determine formats to build
if ($Formats -contains "All") {
    $Formats = @("MSI", "MSIX", "ZIP", "EXE")
}

Write-Host "Configuration: $Configuration" -ForegroundColor $colors.Dim
Write-Host "Formats: $($Formats -join ', ')" -ForegroundColor $colors.Dim
Write-Host ""

# ============================================================================
# Step 1: Build Application
# ============================================================================
Write-Step "1/5" "Building LaboMax applications..."

$buildStart = Get-Date

# Clean previous builds
if (Test-Path $PublishDir) {
    Remove-Item -Path $PublishDir -Recurse -Force
}

# Build all projects
$projects = @(
    "src\LaboMax.Core\LaboMax.Core.csproj",
    "src\LaboMax.UI\LaboMax.UI.csproj",
    "src\LaboMax.Worker\LaboMax.Worker.csproj",
    "src\LaboMax.Plugins.Host\LaboMax.Plugins.Host.csproj"
)

foreach ($proj in $projects) {
    $projName = [System.IO.Path]::GetFileNameWithoutExtension($proj)
    Write-Host "  Building $projName..." -ForegroundColor $colors.Dim

    dotnet publish (Join-Path $ProjectRoot $proj) `
        -c $Configuration `
        -r win-x64 `
        --self-contained true `
        -p:PublishSingleFile=false `
        -p:Version=$Version `
        -p:IncludeNativeLibrariesForSelfExtract=true `
        -o "$PublishDir\win-x64" `
        --nologo -v q

    if ($LASTEXITCODE -ne 0) {
        throw "Build failed for $projName"
    }
}

$buildTime = (Get-Date) - $buildStart
Write-Success "Build completed in $([math]::Round($buildTime.TotalSeconds, 1))s"

# ============================================================================
# Step 2: Generate Assets
# ============================================================================
Write-Step "2/5" "Generating visual assets..."

$LogoPath = Join-Path $ProjectRoot "Logo\Logo.png"
$AssetsDir = Join-Path $ProjectRoot "installer\assets"
New-Item -ItemType Directory -Path $AssetsDir -Force | Out-Null

if ((Test-Path $LogoPath) -and (Get-Command "magick" -ErrorAction SilentlyContinue)) {
    # Generate ICO
    $icoPath = Join-Path $AssetsDir "LaboMax.ico"
    magick convert $LogoPath -define icon:auto-resize=256,128,64,48,32,16 $icoPath 2>$null
    Write-Success "Generated LaboMax.ico"

    # Generate banner (493x58)
    $bannerPath = Join-Path $AssetsDir "banner.bmp"
    magick convert $LogoPath -resize 58x58 -background white -gravity West -extent 493x58 $bannerPath 2>$null
    Write-Success "Generated banner.bmp"

    # Generate dialog (493x312)
    $dialogPath = Join-Path $AssetsDir "dialog.bmp"
    magick convert $LogoPath -resize 200x200 -background white -gravity center -extent 493x312 $dialogPath 2>$null
    Write-Success "Generated dialog.bmp"
} else {
    Write-Warning "ImageMagick not found. Using placeholder assets."
    Write-Host "    Install: winget install ImageMagick.ImageMagick" -ForegroundColor $colors.Dim
}

# ============================================================================
# Step 3: Build MSI
# ============================================================================
if ($Formats -contains "MSI") {
    Write-Step "3/5" "Building MSI installer..."

    $msiScript = Join-Path $ProjectRoot "installer\windows\build-installer.ps1"
    if (Test-Path $msiScript) {
        & $msiScript -Configuration $Configuration -Version $Version -OutputDir $OutputDir
        if ($LASTEXITCODE -eq 0) {
            Write-Success "MSI created: LaboMax-$Version-x64.msi"
        }
    } else {
        # Fallback: Create using WiX directly
        if (Get-Command "wix" -ErrorAction SilentlyContinue) {
            $wxsPath = Join-Path $ProjectRoot "installer\windows\LaboMax.wxs"
            $msiPath = Join-Path $OutputDir "LaboMax-$Version-x64.msi"

            wix build $wxsPath `
                -d "ProjectDir=$(Join-Path $ProjectRoot 'installer\windows')\" `
                -d "BuildDir=$PublishDir\win-x64\" `
                -d "Version=$Version" `
                -o $msiPath 2>$null

            if ($LASTEXITCODE -eq 0) {
                Write-Success "MSI created: LaboMax-$Version-x64.msi"
            } else {
                Write-Warning "MSI build failed. Install WiX: dotnet tool install --global wix"
            }
        } else {
            Write-Warning "WiX Toolset not found. Skipping MSI."
        }
    }
} else {
    Write-Host "[3/5] Skipping MSI..." -ForegroundColor $colors.Dim
}

# ============================================================================
# Step 4: Build MSIX
# ============================================================================
if ($Formats -contains "MSIX") {
    Write-Step "4/5" "Building MSIX package..."

    $msixScript = Join-Path $ProjectRoot "installer\msix\build-msix.ps1"
    if (Test-Path $msixScript) {
        & $msixScript -Configuration $Configuration -Version "$Version.0" -OutputDir $OutputDir
        Write-Success "MSIX created: LaboMax-$Version.0-x64.msix"
    } else {
        Write-Warning "MSIX build script not found"
    }
} else {
    Write-Host "[4/5] Skipping MSIX..." -ForegroundColor $colors.Dim
}

# ============================================================================
# Step 5: Create ZIP and EXE
# ============================================================================
Write-Step "5/5" "Creating portable packages..."

if ($Formats -contains "ZIP") {
    $zipPath = Join-Path $OutputDir "LaboMax-$Version-win-x64-portable.zip"
    Compress-Archive -Path "$PublishDir\win-x64\*" -DestinationPath $zipPath -Force
    Write-Success "ZIP created: LaboMax-$Version-win-x64-portable.zip"
}

if ($Formats -contains "EXE") {
    # Create self-extracting EXE using 7-Zip SFX if available
    $7zPath = "C:\Program Files\7-Zip\7z.exe"
    if (Test-Path $7zPath) {
        $sfxPath = Join-Path $OutputDir "LaboMax-$Version-x64-Setup.exe"
        $tempArchive = Join-Path $env:TEMP "labomax-temp.7z"

        # Create 7z archive
        & $7zPath a -t7z $tempArchive "$PublishDir\win-x64\*" -mx=9 | Out-Null

        # Create config for SFX
        $sfxConfig = @"
;!@Install@!UTF-8!
Title="LaboMax Setup"
BeginPrompt="Do you want to install LaboMax?"
RunProgram="LaboMax.UI.exe"
;!@InstallEnd@!
"@
        $configPath = Join-Path $env:TEMP "sfx-config.txt"
        $sfxConfig | Out-File -FilePath $configPath -Encoding utf8

        # Combine SFX module + config + archive
        $sfxModule = "C:\Program Files\7-Zip\7z.sfx"
        if (Test-Path $sfxModule) {
            cmd /c copy /b "$sfxModule" + "$configPath" + "$tempArchive" "$sfxPath" | Out-Null
            Write-Success "EXE created: LaboMax-$Version-x64-Setup.exe"
        }

        # Cleanup
        Remove-Item -Path $tempArchive, $configPath -Force -ErrorAction SilentlyContinue
    } else {
        Write-Warning "7-Zip not found. Skipping EXE."
    }
}

# ============================================================================
# Summary
# ============================================================================
$totalTime = (Get-Date) - $buildStart

Write-Host ""
Write-Host "═══════════════════════════════════════════════════════════════" -ForegroundColor $colors.Title
Write-Host "                     BUILD COMPLETE                            " -ForegroundColor $colors.Success
Write-Host "═══════════════════════════════════════════════════════════════" -ForegroundColor $colors.Title
Write-Host ""
Write-Host "  Output Directory: $OutputDir" -ForegroundColor $colors.Info
Write-Host "  Total Time: $([math]::Round($totalTime.TotalSeconds, 1)) seconds" -ForegroundColor $colors.Info
Write-Host ""

# List created files
Write-Host "  Created Files:" -ForegroundColor $colors.Info
Get-ChildItem $OutputDir -File | ForEach-Object {
    $size = [math]::Round($_.Length / 1MB, 2)
    Write-Host "    • $($_.Name) ($size MB)" -ForegroundColor $colors.Dim
}

Write-Host ""
Write-Host "═══════════════════════════════════════════════════════════════" -ForegroundColor $colors.Title
