#Requires -Version 7.0

<#
.SYNOPSIS
    LaboMax 빌드 스크립트

.DESCRIPTION
    전체 솔루션을 빌드하고 선택적으로 테스트, 패키징, 설치 프로그램 생성을 수행합니다.

.PARAMETER Configuration
    빌드 구성 (Debug, Release)

.PARAMETER Runtime
    타겟 런타임 (win-x64, win-arm64, osx-x64, osx-arm64, linux-x64)

.PARAMETER Test
    빌드 후 테스트 실행

.PARAMETER Pack
    NuGet 패키지 생성

.PARAMETER Publish
    자체 포함 실행 파일 생성

.PARAMETER Installer
    설치 프로그램 생성

.PARAMETER Clean
    빌드 전 정리

.EXAMPLE
    .\build.ps1

.EXAMPLE
    .\build.ps1 -Configuration Release -Test -Publish

.EXAMPLE
    .\build.ps1 -Configuration Release -Installer

.NOTES
    Author: LaboMax Team
    Version: 1.0.0
#>

param(
    [ValidateSet("Debug", "Release")]
    [string]$Configuration = "Release",

    [ValidateSet("win-x64", "win-arm64", "osx-x64", "osx-arm64", "linux-x64")]
    [string]$Runtime = "win-x64",

    [switch]$Test,
    [switch]$Pack,
    [switch]$Publish,
    [switch]$Installer,
    [switch]$Clean,
    [switch]$Verbose
)

$ErrorActionPreference = "Stop"
$ProgressPreference = "SilentlyContinue"

# =============================================================================
# Configuration
# =============================================================================

$ScriptRoot = $PSScriptRoot
$SolutionRoot = Split-Path $ScriptRoot -Parent
$SolutionFile = Join-Path $SolutionRoot "LaboMax.sln"
$ArtifactsDir = Join-Path $SolutionRoot "artifacts"
$PublishDir = Join-Path $ArtifactsDir "publish" $Runtime
$PackagesDir = Join-Path $ArtifactsDir "packages"
$InstallerDir = Join-Path $ArtifactsDir "installer"

$Projects = @{
    Core = Join-Path $SolutionRoot "src" "LaboMax.Core" "LaboMax.Core.csproj"
    Worker = Join-Path $SolutionRoot "src" "LaboMax.Worker" "LaboMax.Worker.csproj"
    UI = Join-Path $SolutionRoot "src" "LaboMax.UI" "LaboMax.UI.csproj"
    PluginsHost = Join-Path $SolutionRoot "src" "LaboMax.Plugins.Host" "LaboMax.Plugins.Host.csproj"
    SDK = Join-Path $SolutionRoot "src" "LaboMax.SDK" "LaboMax.SDK.csproj"
}

# =============================================================================
# Helper Functions
# =============================================================================

function Write-Step {
    param([string]$Message)
    Write-Host "`n========================================" -ForegroundColor Cyan
    Write-Host " $Message" -ForegroundColor Cyan
    Write-Host "========================================" -ForegroundColor Cyan
}

function Write-Success {
    param([string]$Message)
    Write-Host "[OK] $Message" -ForegroundColor Green
}

function Write-Info {
    param([string]$Message)
    Write-Host "[INFO] $Message" -ForegroundColor Gray
}

function Invoke-BuildCommand {
    param(
        [string]$Command,
        [string]$Description
    )

    Write-Info $Description
    if ($Verbose) {
        Write-Host "  > $Command" -ForegroundColor DarkGray
    }

    $output = Invoke-Expression $Command 2>&1
    if ($LASTEXITCODE -ne 0) {
        Write-Host $output -ForegroundColor Red
        throw "Build command failed: $Description"
    }

    if ($Verbose) {
        Write-Host $output -ForegroundColor DarkGray
    }
}

function Get-Version {
    # Get version from Directory.Build.props or default
    $propsFile = Join-Path $SolutionRoot "Directory.Build.props"
    if (Test-Path $propsFile) {
        $xml = [xml](Get-Content $propsFile)
        $version = $xml.Project.PropertyGroup.Version
        if ($version) {
            return $version
        }
    }
    return "1.0.0"
}

# =============================================================================
# Banner
# =============================================================================

Write-Host @"

  _          _           __  __
 | |    __ _| |__   ___ |  \/  | __ ___  __
 | |   / _` | '_ \ / _ \| |\/| |/ _` \ \/ /
 | |__| (_| | |_) | (_) | |  | | (_| |>  <
 |_____\__,_|_.__/ \___/|_|  |_|\__,_/_/\_\

       Build Script v1.0.0

"@ -ForegroundColor Cyan

$version = Get-Version
Write-Host "Configuration: $Configuration" -ForegroundColor White
Write-Host "Runtime:       $Runtime" -ForegroundColor White
Write-Host "Version:       $version" -ForegroundColor White
Write-Host ""

# =============================================================================
# Clean
# =============================================================================

if ($Clean) {
    Write-Step "Cleaning..."

    if (Test-Path $ArtifactsDir) {
        Remove-Item $ArtifactsDir -Recurse -Force
        Write-Success "Removed artifacts directory"
    }

    Invoke-BuildCommand "dotnet clean `"$SolutionFile`" -c $Configuration --nologo -v q" "Cleaning solution"
    Write-Success "Clean completed"
}

# =============================================================================
# Restore
# =============================================================================

Write-Step "Restoring NuGet packages..."

Invoke-BuildCommand "dotnet restore `"$SolutionFile`" --nologo" "Restoring packages"
Write-Success "Restore completed"

# =============================================================================
# Build
# =============================================================================

Write-Step "Building solution..."

$buildArgs = @(
    "build"
    "`"$SolutionFile`""
    "-c $Configuration"
    "--no-restore"
    "--nologo"
    "-p:Version=$version"
)

if (-not $Verbose) {
    $buildArgs += "-v q"
}

Invoke-BuildCommand ($buildArgs -join " ") "Building all projects"
Write-Success "Build completed"

# =============================================================================
# Test
# =============================================================================

if ($Test) {
    Write-Step "Running tests..."

    # Unit tests
    Write-Info "Running unit tests..."
    $unitTestProject = Join-Path $SolutionRoot "tests" "LaboMax.Tests.Unit" "LaboMax.Tests.Unit.csproj"
    if (Test-Path $unitTestProject) {
        Invoke-BuildCommand "dotnet test `"$unitTestProject`" -c $Configuration --no-build --nologo -v q" "Unit tests"
        Write-Success "Unit tests passed"
    }

    # Integration tests
    Write-Info "Running integration tests..."
    $integrationTestProject = Join-Path $SolutionRoot "tests" "LaboMax.Tests.Integration" "LaboMax.Tests.Integration.csproj"
    if (Test-Path $integrationTestProject) {
        Invoke-BuildCommand "dotnet test `"$integrationTestProject`" -c $Configuration --no-build --nologo -v q" "Integration tests"
        Write-Success "Integration tests passed"
    }

    # Chaos tests
    Write-Info "Running chaos tests..."
    $chaosTestProject = Join-Path $SolutionRoot "tests" "LaboMax.Tests.Chaos" "LaboMax.Tests.Chaos.csproj"
    if (Test-Path $chaosTestProject) {
        Invoke-BuildCommand "dotnet test `"$chaosTestProject`" -c $Configuration --no-build --nologo -v q" "Chaos tests"
        Write-Success "Chaos tests passed"
    }

    Write-Success "All tests passed"
}

# =============================================================================
# Pack
# =============================================================================

if ($Pack) {
    Write-Step "Creating NuGet packages..."

    New-Item -ItemType Directory -Path $PackagesDir -Force | Out-Null

    # Pack SDK
    Write-Info "Packing LaboMax.SDK..."
    Invoke-BuildCommand "dotnet pack `"$($Projects.SDK)`" -c $Configuration --no-build -o `"$PackagesDir`" --nologo -v q" "Packing SDK"

    Write-Success "NuGet packages created in $PackagesDir"
}

# =============================================================================
# Publish
# =============================================================================

if ($Publish) {
    Write-Step "Publishing applications..."

    New-Item -ItemType Directory -Path $PublishDir -Force | Out-Null

    # Publish Core
    Write-Info "Publishing LaboMax.Core..."
    $corePublishDir = Join-Path $PublishDir "Core"
    Invoke-BuildCommand "dotnet publish `"$($Projects.Core)`" -c $Configuration -r $Runtime --self-contained -o `"$corePublishDir`" --nologo -v q" "Publishing Core"

    # Publish Worker
    Write-Info "Publishing LaboMax.Worker..."
    $workerPublishDir = Join-Path $PublishDir "Worker"
    Invoke-BuildCommand "dotnet publish `"$($Projects.Worker)`" -c $Configuration -r $Runtime --self-contained -o `"$workerPublishDir`" --nologo -v q" "Publishing Worker"

    # Publish UI
    Write-Info "Publishing LaboMax.UI..."
    $uiPublishDir = Join-Path $PublishDir "UI"
    Invoke-BuildCommand "dotnet publish `"$($Projects.UI)`" -c $Configuration -r $Runtime --self-contained -o `"$uiPublishDir`" --nologo -v q" "Publishing UI"

    # Publish Plugins Host
    Write-Info "Publishing LaboMax.Plugins.Host..."
    $hostPublishDir = Join-Path $PublishDir "PluginsHost"
    Invoke-BuildCommand "dotnet publish `"$($Projects.PluginsHost)`" -c $Configuration -r $Runtime --self-contained -o `"$hostPublishDir`" --nologo -v q" "Publishing Plugins Host"

    Write-Success "Applications published to $PublishDir"
}

# =============================================================================
# Installer
# =============================================================================

if ($Installer) {
    Write-Step "Building installer..."

    # Ensure published first
    if (-not $Publish) {
        Write-Info "Publishing applications first..."
        & $PSCommandPath -Configuration $Configuration -Runtime $Runtime -Publish
    }

    New-Item -ItemType Directory -Path $InstallerDir -Force | Out-Null

    if ($Runtime -like "win-*") {
        # Windows installer (WiX)
        $wixScript = Join-Path $SolutionRoot "installer" "windows" "build-installer.ps1"
        if (Test-Path $wixScript) {
            Write-Info "Building Windows installer..."
            Push-Location (Split-Path $wixScript -Parent)
            try {
                & $wixScript -PublishDir $PublishDir -OutputDir $InstallerDir -Version $version
                Write-Success "Windows installer created"
            } finally {
                Pop-Location
            }
        } else {
            Write-Warning "Windows installer script not found"
        }
    } elseif ($Runtime -like "osx-*") {
        # macOS installer
        $macScript = Join-Path $SolutionRoot "installer" "macos" "build-installer.sh"
        if (Test-Path $macScript) {
            Write-Info "Building macOS installer..."
            & bash $macScript $PublishDir $InstallerDir $version
            Write-Success "macOS installer created"
        }
    }

    Write-Success "Installer created in $InstallerDir"
}

# =============================================================================
# Summary
# =============================================================================

Write-Host @"

============================================================
  Build Summary
============================================================
  Configuration: $Configuration
  Runtime:       $Runtime
  Version:       $version

  Outputs:
"@ -ForegroundColor Green

if (Test-Path $ArtifactsDir) {
    $items = Get-ChildItem $ArtifactsDir -Recurse -File | Where-Object { $_.Extension -in ".exe", ".dll", ".nupkg", ".msi", ".pkg" }
    foreach ($item in $items | Select-Object -First 20) {
        $relativePath = $item.FullName.Substring($ArtifactsDir.Length + 1)
        $size = "{0:N2} MB" -f ($item.Length / 1MB)
        Write-Host "  - $relativePath ($size)" -ForegroundColor White
    }
    if ($items.Count -gt 20) {
        Write-Host "  ... and $($items.Count - 20) more files" -ForegroundColor Gray
    }
}

Write-Host @"

============================================================
  Build completed successfully!
============================================================
"@ -ForegroundColor Green
