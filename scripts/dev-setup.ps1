#Requires -Version 7.0
#Requires -RunAsAdministrator

<#
.SYNOPSIS
    LaboMax 개발 환경 설정 스크립트

.DESCRIPTION
    개발에 필요한 모든 도구, 의존성, 환경을 자동으로 설정합니다.
    - .NET 8 SDK
    - Node.js (E2E 테스트용)
    - Playwright (Browser plugin automation)
    - FFmpeg (Media 플러그인용)
    - Ollama (로컬 LLM)
    - k6 (부하 테스트용)
    - Git hooks

.EXAMPLE
    .\dev-setup.ps1

.EXAMPLE
    .\dev-setup.ps1 -SkipOllama -SkipFFmpeg

.NOTES
    Author: LaboMax Team
    Version: 1.0.0
#>

param(
    [switch]$SkipDotNet,
    [switch]$SkipNode,
    [switch]$SkipPlaywright,
    [switch]$SkipFFmpeg,
    [switch]$SkipOllama,
    [switch]$SkipK6,
    [switch]$SkipGitHooks,
    [switch]$Force
)

$ErrorActionPreference = "Stop"
$ProgressPreference = "SilentlyContinue"

# =============================================================================
# Helper Functions
# =============================================================================

function Write-Step {
    param([string]$Message)
    Write-Host "`n[$((Get-Date).ToString('HH:mm:ss'))] " -ForegroundColor Gray -NoNewline
    Write-Host $Message -ForegroundColor Cyan
}

function Write-Success {
    param([string]$Message)
    Write-Host "  [OK] " -ForegroundColor Green -NoNewline
    Write-Host $Message
}

function Write-Warning {
    param([string]$Message)
    Write-Host "  [WARN] " -ForegroundColor Yellow -NoNewline
    Write-Host $Message
}

function Write-Error {
    param([string]$Message)
    Write-Host "  [ERROR] " -ForegroundColor Red -NoNewline
    Write-Host $Message
}

function Test-Command {
    param([string]$Command)
    $null = Get-Command $Command -ErrorAction SilentlyContinue
    return $?
}

function Install-WithWinget {
    param(
        [string]$PackageId,
        [string]$Name
    )

    if (Test-Command "winget") {
        Write-Host "  Installing $Name via winget..."
        winget install --id $PackageId --silent --accept-package-agreements --accept-source-agreements
        return $LASTEXITCODE -eq 0
    }
    return $false
}

function Install-WithChoco {
    param(
        [string]$PackageName,
        [string]$Name
    )

    if (Test-Command "choco") {
        Write-Host "  Installing $Name via chocolatey..."
        choco install $PackageName -y
        return $LASTEXITCODE -eq 0
    }
    return $false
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

       Development Environment Setup
       Version 1.0.0

"@ -ForegroundColor Cyan

# =============================================================================
# Pre-checks
# =============================================================================

Write-Step "Checking prerequisites..."

# Check if running as admin
$isAdmin = ([Security.Principal.WindowsPrincipal] [Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $isAdmin) {
    Write-Error "This script must be run as Administrator"
    exit 1
}

# Check winget or choco
$hasWinget = Test-Command "winget"
$hasChoco = Test-Command "choco"

if (-not $hasWinget -and -not $hasChoco) {
    Write-Warning "Neither winget nor chocolatey found. Some installations may fail."
}

# =============================================================================
# .NET SDK
# =============================================================================

if (-not $SkipDotNet) {
    Write-Step "Checking .NET SDK..."

    $dotnetVersion = $null
    if (Test-Command "dotnet") {
        $dotnetVersion = (dotnet --list-sdks | Select-String "^8\." | Select-Object -First 1)
    }

    if ($dotnetVersion -or (-not $Force)) {
        Write-Success ".NET 8 SDK is already installed"
    } else {
        Write-Host "  Installing .NET 8 SDK..."
        if ($hasWinget) {
            Install-WithWinget "Microsoft.DotNet.SDK.8" ".NET 8 SDK"
        } elseif ($hasChoco) {
            Install-WithChoco "dotnet-8.0-sdk" ".NET 8 SDK"
        } else {
            Write-Warning "Please install .NET 8 SDK manually from https://dot.net"
        }
    }
}

# =============================================================================
# Node.js (for Playwright)
# =============================================================================

if (-not $SkipNode) {
    Write-Step "Checking Node.js..."

    if ((Test-Command "node") -and (-not $Force)) {
        $nodeVersion = node --version
        Write-Success "Node.js $nodeVersion is already installed"
    } else {
        Write-Host "  Installing Node.js LTS..."
        if ($hasWinget) {
            Install-WithWinget "OpenJS.NodeJS.LTS" "Node.js"
        } elseif ($hasChoco) {
            Install-WithChoco "nodejs-lts" "Node.js"
        } else {
            Write-Warning "Please install Node.js manually from https://nodejs.org"
        }
    }
}

# =============================================================================
# Playwright (used by Browser plugin)
# =============================================================================

if (-not $SkipPlaywright) {
    Write-Step "Installing Playwright browsers..."

    $playwrightPath = Join-Path $PSScriptRoot ".." "tests" "LaboMax.Tests.E2E"
    if (Test-Path $playwrightPath) {
        Push-Location $playwrightPath
        try {
            dotnet build
            $env:PLAYWRIGHT_BROWSERS_PATH = Join-Path $env:USERPROFILE ".cache" "ms-playwright"
            pwsh -Command "dotnet tool restore; dotnet playwright install"
            Write-Success "Playwright browsers installed"
        } catch {
            Write-Warning "Failed to install Playwright browsers: $_"
        } finally {
            Pop-Location
        }
    } else {
        Write-Warning "E2E test project not found. Skipping Playwright setup."
    }
}

# =============================================================================
# FFmpeg
# =============================================================================

if (-not $SkipFFmpeg) {
    Write-Step "Checking FFmpeg..."

    if ((Test-Command "ffmpeg") -and (-not $Force)) {
        $ffmpegVersion = (ffmpeg -version | Select-Object -First 1)
        Write-Success "FFmpeg is already installed"
    } else {
        Write-Host "  Installing FFmpeg..."
        if ($hasWinget) {
            Install-WithWinget "Gyan.FFmpeg" "FFmpeg"
        } elseif ($hasChoco) {
            Install-WithChoco "ffmpeg" "FFmpeg"
        } else {
            Write-Warning "Please install FFmpeg manually from https://ffmpeg.org"
        }
    }
}

# =============================================================================
# Ollama (Local LLM)
# =============================================================================

if (-not $SkipOllama) {
    Write-Step "Checking Ollama..."

    if ((Test-Command "ollama") -and (-not $Force)) {
        Write-Success "Ollama is already installed"
    } else {
        Write-Host "  Installing Ollama..."
        if ($hasWinget) {
            Install-WithWinget "Ollama.Ollama" "Ollama"
        } else {
            Write-Warning "Please install Ollama manually from https://ollama.ai"
        }
    }

    # Pull default model
    if (Test-Command "ollama") {
        Write-Host "  Pulling default model (llama3.2)..."
        try {
            ollama pull llama3.2
            Write-Success "Default model pulled"
        } catch {
            Write-Warning "Failed to pull model. You can do this later with: ollama pull llama3.2"
        }
    }
}

# =============================================================================
# k6 (Load Testing)
# =============================================================================

if (-not $SkipK6) {
    Write-Step "Checking k6..."

    if ((Test-Command "k6") -and (-not $Force)) {
        Write-Success "k6 is already installed"
    } else {
        Write-Host "  Installing k6..."
        if ($hasWinget) {
            Install-WithWinget "k6.k6" "k6"
        } elseif ($hasChoco) {
            Install-WithChoco "k6" "k6"
        } else {
            Write-Warning "Please install k6 manually from https://k6.io"
        }
    }
}

# =============================================================================
# Git Hooks
# =============================================================================

if (-not $SkipGitHooks) {
    Write-Step "Setting up Git hooks..."

    $gitHooksPath = Join-Path $PSScriptRoot ".." ".git" "hooks"
    if (Test-Path (Join-Path $PSScriptRoot ".." ".git")) {
        # Pre-commit hook
        $preCommitHook = @"
#!/bin/sh
# LaboMax Pre-commit Hook

echo "Running pre-commit checks..."

# Run dotnet format check
dotnet format --verify-no-changes --verbosity quiet
if [ `$? -ne 0 ]; then
    echo "Code formatting issues detected. Run 'dotnet format' to fix."
    exit 1
fi

# Run tests
dotnet test --no-build --verbosity quiet
if [ `$? -ne 0 ]; then
    echo "Tests failed. Please fix before committing."
    exit 1
fi

echo "Pre-commit checks passed!"
"@
        $preCommitPath = Join-Path $gitHooksPath "pre-commit"
        Set-Content -Path $preCommitPath -Value $preCommitHook -Force
        Write-Success "Pre-commit hook installed"
    } else {
        Write-Warning "Not a git repository. Skipping hooks setup."
    }
}

# =============================================================================
# NuGet Restore
# =============================================================================

Write-Step "Restoring NuGet packages..."

$solutionPath = Join-Path $PSScriptRoot ".." "LaboMax.sln"
if (Test-Path $solutionPath) {
    Push-Location (Join-Path $PSScriptRoot "..")
    try {
        dotnet restore
        Write-Success "NuGet packages restored"
    } catch {
        Write-Warning "Failed to restore packages: $_"
    } finally {
        Pop-Location
    }
} else {
    Write-Warning "Solution file not found"
}

# =============================================================================
# Create Local Directories
# =============================================================================

Write-Step "Creating local directories..."

$directories = @(
    (Join-Path $env:LOCALAPPDATA "LaboMax" "logs"),
    (Join-Path $env:LOCALAPPDATA "LaboMax" "data"),
    (Join-Path $env:LOCALAPPDATA "LaboMax" "plugins"),
    (Join-Path $env:LOCALAPPDATA "LaboMax" "secrets"),
    (Join-Path $env:TEMP "LaboMax")
)

foreach ($dir in $directories) {
    if (-not (Test-Path $dir)) {
        New-Item -ItemType Directory -Path $dir -Force | Out-Null
        Write-Success "Created: $dir"
    }
}

# =============================================================================
# Environment Variables
# =============================================================================

Write-Step "Setting environment variables..."

$envVars = @{
    "LABOMAX_ENV" = "Development"
    "LABOMAX_LOG_LEVEL" = "Debug"
}

foreach ($key in $envVars.Keys) {
    [Environment]::SetEnvironmentVariable($key, $envVars[$key], "User")
    Write-Success "Set $key = $($envVars[$key])"
}

# =============================================================================
# Summary
# =============================================================================

Write-Host @"

============================================================
  Development Environment Setup Complete!
============================================================

Next Steps:
  1. Open solution in Visual Studio or VS Code
  2. Build the solution: dotnet build
  3. Run tests: dotnet test
  4. Start Core service: dotnet run --project src/LaboMax.Core
  5. Start UI: dotnet run --project src/LaboMax.UI

Useful Commands:
  - dotnet format          # Format code
  - dotnet test            # Run all tests
  - ollama run llama3.2    # Test local LLM
  - k6 run tests/LaboMax.Tests.Load/load-test.js  # Load test

Documentation:
  - docs/architecture/     # Architecture docs
  - docs/adr/              # Decision records
  - docs/openapi.yaml      # API specification

"@ -ForegroundColor Green
