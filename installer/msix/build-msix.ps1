# LaboMax MSIX Package Build Script
# Creates modern Windows App Package for Windows 10/11
# Requires: Windows SDK, .NET SDK

param(
    [string]$Configuration = "Release",
    [string]$Version = "1.0.0.0",
    [string]$OutputDir = ".\output",
    [switch]$Sign = $false,
    [string]$CertificatePath = "",
    [string]$CertificatePassword = ""
)

$ErrorActionPreference = "Stop"
$ProgressPreference = "SilentlyContinue"

Write-Host @"
╔══════════════════════════════════════════════════════════════╗
║            LaboMax MSIX Package Builder                       ║
║            Version: $Version                                  ║
╚══════════════════════════════════════════════════════════════╝
"@ -ForegroundColor Cyan

# Paths
$ScriptDir = $PSScriptRoot
$ProjectRoot = (Get-Item $ScriptDir).Parent.Parent.FullName
$SrcDir = Join-Path $ProjectRoot "src"
$AssetsDir = Join-Path $ScriptDir "Assets"
$BuildDir = Join-Path $ProjectRoot "publish\msix"

# Create directories
@($OutputDir, $AssetsDir, $BuildDir) | ForEach-Object {
    if (-not (Test-Path $_)) {
        New-Item -ItemType Directory -Path $_ -Force | Out-Null
    }
}

# Step 1: Generate Assets from Logo
Write-Host "`n[1/5] Generating visual assets..." -ForegroundColor Yellow

$LogoSource = Join-Path $ProjectRoot "Logo\Logo.png"
if (Test-Path $LogoSource) {
    $sizes = @(
        @{Name="Square44x44Logo"; Size=44},
        @{Name="Square71x71Logo"; Size=71},
        @{Name="Square150x150Logo"; Size=150},
        @{Name="Square310x310Logo"; Size=310},
        @{Name="Wide310x150Logo"; Width=310; Height=150},
        @{Name="StoreLogo"; Size=50},
        @{Name="SplashScreen"; Width=620; Height=300},
        @{Name="FileIcon"; Size=64}
    )

    if (Get-Command "magick" -ErrorAction SilentlyContinue) {
        foreach ($asset in $sizes) {
            $outPath = Join-Path $AssetsDir "$($asset.Name).png"
            if ($asset.Size) {
                magick convert $LogoSource -resize "$($asset.Size)x$($asset.Size)" -background transparent -gravity center -extent "$($asset.Size)x$($asset.Size)" $outPath
            } else {
                magick convert $LogoSource -resize "$($asset.Width)x$($asset.Height)" -background "#1E3A5F" -gravity center -extent "$($asset.Width)x$($asset.Height)" $outPath
            }
            Write-Host "  Created: $($asset.Name).png" -ForegroundColor Gray
        }
        Write-Host "  Assets generated successfully" -ForegroundColor Green
    } else {
        Write-Host "  Warning: ImageMagick not found. Please install it or provide assets manually." -ForegroundColor Yellow
        Write-Host "  Install with: winget install ImageMagick.ImageMagick" -ForegroundColor Gray
    }
} else {
    Write-Host "  Warning: Logo.png not found at $LogoSource" -ForegroundColor Yellow
}

# Step 2: Build Applications
Write-Host "`n[2/5] Building applications..." -ForegroundColor Yellow

$projects = @(
    @{Name="LaboMax.Core"; Path="$SrcDir\LaboMax.Core\LaboMax.Core.csproj"},
    @{Name="LaboMax.UI"; Path="$SrcDir\LaboMax.UI\LaboMax.UI.csproj"},
    @{Name="LaboMax.Worker"; Path="$SrcDir\LaboMax.Worker\LaboMax.Worker.csproj"}
)

foreach ($project in $projects) {
    Write-Host "  Building $($project.Name)..." -ForegroundColor Gray

    dotnet publish $project.Path `
        -c $Configuration `
        -r win-x64 `
        --self-contained true `
        -p:PublishSingleFile=false `
        -p:Version=$Version `
        -p:WindowsPackageType=None `
        -o "$BuildDir\$($project.Name)" `
        --nologo -v q

    if ($LASTEXITCODE -ne 0) {
        throw "Failed to build $($project.Name)"
    }
}
Write-Host "  Build completed" -ForegroundColor Green

# Step 3: Prepare Package Structure
Write-Host "`n[3/5] Preparing package structure..." -ForegroundColor Yellow

$PackageDir = Join-Path $BuildDir "package"
if (Test-Path $PackageDir) {
    Remove-Item -Path $PackageDir -Recurse -Force
}
New-Item -ItemType Directory -Path $PackageDir | Out-Null

# Copy files
Copy-Item -Path "$BuildDir\LaboMax.Core\*" -Destination $PackageDir -Recurse
Copy-Item -Path "$BuildDir\LaboMax.UI\*" -Destination $PackageDir -Recurse -Force
Copy-Item -Path "$BuildDir\LaboMax.Worker\*" -Destination $PackageDir -Recurse -Force

# Copy manifest and assets
Copy-Item -Path (Join-Path $ScriptDir "Package.appxmanifest") -Destination $PackageDir
if (Test-Path $AssetsDir) {
    $packageAssetsDir = Join-Path $PackageDir "Assets"
    New-Item -ItemType Directory -Path $packageAssetsDir -Force | Out-Null
    Copy-Item -Path "$AssetsDir\*" -Destination $packageAssetsDir -Force
}

Write-Host "  Package structure ready" -ForegroundColor Green

# Step 4: Create MSIX Package
Write-Host "`n[4/5] Creating MSIX package..." -ForegroundColor Yellow

$MsixPath = Join-Path $OutputDir "LaboMax-$Version-x64.msix"

# Find makeappx
$SdkPath = Get-ChildItem "C:\Program Files (x86)\Windows Kits\10\bin\*\x64\makeappx.exe" -ErrorAction SilentlyContinue |
           Sort-Object { [version]($_.Directory.Parent.Name) } -Descending |
           Select-Object -First 1

if (-not $SdkPath) {
    Write-Host "  Windows SDK not found. Installing via winget..." -ForegroundColor Yellow
    winget install Microsoft.WindowsSDK --silent
    $SdkPath = Get-ChildItem "C:\Program Files (x86)\Windows Kits\10\bin\*\x64\makeappx.exe" |
               Sort-Object { [version]($_.Directory.Parent.Name) } -Descending |
               Select-Object -First 1
}

if ($SdkPath) {
    & $SdkPath.FullName pack /d $PackageDir /p $MsixPath /o

    if ($LASTEXITCODE -eq 0) {
        Write-Host "  MSIX package created: $MsixPath" -ForegroundColor Green
    } else {
        throw "Failed to create MSIX package"
    }
} else {
    Write-Host "  Error: makeappx.exe not found. Please install Windows SDK." -ForegroundColor Red
    Write-Host "  Download: https://developer.microsoft.com/windows/downloads/windows-sdk/" -ForegroundColor Gray
    exit 1
}

# Step 5: Sign Package (Optional)
if ($Sign -and $CertificatePath) {
    Write-Host "`n[5/5] Signing package..." -ForegroundColor Yellow

    $SignToolPath = Get-ChildItem "C:\Program Files (x86)\Windows Kits\10\bin\*\x64\signtool.exe" |
                    Sort-Object { [version]($_.Directory.Parent.Name) } -Descending |
                    Select-Object -First 1

    if ($SignToolPath) {
        $signArgs = @(
            "sign",
            "/fd", "SHA256",
            "/f", $CertificatePath
        )

        if ($CertificatePassword) {
            $signArgs += @("/p", $CertificatePassword)
        }

        $signArgs += $MsixPath

        & $SignToolPath.FullName @signArgs

        if ($LASTEXITCODE -eq 0) {
            Write-Host "  Package signed successfully" -ForegroundColor Green
        } else {
            Write-Host "  Warning: Signing failed" -ForegroundColor Yellow
        }
    }
} else {
    Write-Host "`n[5/5] Skipping signing (use -Sign to enable)" -ForegroundColor Gray
}

# Create App Installer for auto-updates
Write-Host "`n[Bonus] Creating App Installer..." -ForegroundColor Yellow

$AppInstallerContent = @"
<?xml version="1.0" encoding="utf-8"?>
<AppInstaller
    xmlns="http://schemas.microsoft.com/appx/appinstaller/2018"
    Version="$Version"
    Uri="https://releases.labomax.io/LaboMax.appinstaller">

    <MainPackage
        Name="LaboMax.Agent"
        Publisher="CN=LaboMax Inc., O=LaboMax Inc., C=US"
        Version="$Version"
        ProcessorArchitecture="x64"
        Uri="https://releases.labomax.io/LaboMax-$Version-x64.msix" />

    <UpdateSettings>
        <OnLaunch HoursBetweenUpdateChecks="12" ShowPrompt="true" UpdateBlocksActivation="false" />
        <AutomaticBackgroundTask />
        <ForceUpdateFromAnyVersion>false</ForceUpdateFromAnyVersion>
    </UpdateSettings>
</AppInstaller>
"@

$AppInstallerPath = Join-Path $OutputDir "LaboMax.appinstaller"
$AppInstallerContent | Out-File -FilePath $AppInstallerPath -Encoding utf8
Write-Host "  App Installer created: $AppInstallerPath" -ForegroundColor Green

# Summary
Write-Host @"

╔══════════════════════════════════════════════════════════════╗
║                    Build Complete!                            ║
╠══════════════════════════════════════════════════════════════╣
║  Output Files:                                                ║
║    MSIX:          $MsixPath
║    AppInstaller:  $AppInstallerPath
║                                                               ║
║  Installation:                                                ║
║    1. Double-click the MSIX file to install                  ║
║    2. Or use: Add-AppxPackage -Path "$MsixPath"              ║
║                                                               ║
║  For Store submission:                                        ║
║    Create .msixupload bundle for Microsoft Store             ║
╚══════════════════════════════════════════════════════════════╝
"@ -ForegroundColor Cyan
