#Requires -Version 5.1
<#
.SYNOPSIS
    Labomaxx 원라인 설치 스크립트

.DESCRIPTION
    PowerShell에서 한 줄로 설치:
    irm https://raw.githubusercontent.com/ppdx999/labomaxx/main/install.ps1 | iex

.EXAMPLE
    # 온라인 설치
    irm https://raw.githubusercontent.com/ppdx999/labomaxx/main/install.ps1 | iex

    # 로컬 설치
    .\install.ps1
#>

$ErrorActionPreference = "Stop"
$ProgressPreference = "SilentlyContinue"

$Version = "1.0.0"
$InstallDir = "$env:LOCALAPPDATA\Labomaxx"
$GithubRepo = "ppdx999/labomaxx"
$ReleaseUrl = "https://github.com/$GithubRepo/releases/latest/download"

# Colors
function Write-Step { param($msg) Write-Host "`n[>] $msg" -ForegroundColor Cyan }
function Write-OK { param($msg) Write-Host "[OK] $msg" -ForegroundColor Green }
function Write-Warn { param($msg) Write-Host "[!] $msg" -ForegroundColor Yellow }
function Write-Fail { param($msg) Write-Host "[X] $msg" -ForegroundColor Red }

# Banner
Write-Host ""
Write-Host "  _          _                                   " -ForegroundColor Blue
Write-Host " | |    __ _| |__   ___  _ __ ___   __ ___  ____ " -ForegroundColor Blue
Write-Host " | |   / _`` | '_ \ / _ \| '_ `` _ \ / _`` \ \/ /   " -ForegroundColor Blue
Write-Host " | |__| (_| | |_) | (_) | | | | | | (_| |>  <    " -ForegroundColor Blue
Write-Host " |_____\__,_|_.__/ \___/|_| |_| |_|\__,_/_/\_\   " -ForegroundColor Blue
Write-Host "                                          by Pedro" -ForegroundColor DarkGray
Write-Host ""
Write-Host "=============================================" -ForegroundColor White
Write-Host "     ONE-LINE INSTALLER v$Version" -ForegroundColor White
Write-Host "=============================================" -ForegroundColor White

# 1. Check/Install .NET
Write-Step "Checking .NET SDK..."
$dotnet = Get-Command dotnet -ErrorAction SilentlyContinue
if (-not $dotnet) {
    Write-Warn ".NET SDK not found. Installing..."
    try {
        winget install Microsoft.DotNet.SDK.8 --accept-package-agreements --accept-source-agreements -h
        $env:Path = [Environment]::GetEnvironmentVariable("Path","Machine") + ";" + [Environment]::GetEnvironmentVariable("Path","User")
        Write-OK ".NET SDK installed"
    } catch {
        Write-Fail "Please install .NET 8 SDK: https://dotnet.microsoft.com/download/dotnet/8.0"
        exit 1
    }
} else {
    Write-OK ".NET SDK found"
}

# 2. Check/Install Ollama
Write-Step "Checking Ollama..."
$ollama = Get-Command ollama -ErrorAction SilentlyContinue
if (-not $ollama) {
    Write-Warn "Ollama not found. Installing..."
    try {
        winget install Ollama.Ollama --accept-package-agreements --accept-source-agreements -h
        $env:Path = [Environment]::GetEnvironmentVariable("Path","Machine") + ";" + [Environment]::GetEnvironmentVariable("Path","User")
        Write-OK "Ollama installed"
    } catch {
        Write-Warn "Please install Ollama: https://ollama.com/download"
    }
} else {
    Write-OK "Ollama found"
}

# 3. Setup Ollama models
Write-Step "Setting up AI models..."
Start-Process "ollama" -ArgumentList "serve" -WindowStyle Hidden -ErrorAction SilentlyContinue
Start-Sleep -Seconds 2

$models = @("qwen2.5")
foreach ($model in $models) {
    Write-Host "  Pulling $model..." -ForegroundColor Yellow -NoNewline
    & ollama pull $model 2>$null
    Write-Host " done" -ForegroundColor Green
}

# 4. Install labomaxx CLI
Write-Step "Installing labomaxx CLI..."

# Create install directory
if (-not (Test-Path $InstallDir)) {
    New-Item -ItemType Directory -Path $InstallDir -Force | Out-Null
}

# Try to download from GitHub releases first
$zipPath = "$env:TEMP\labomaxx.zip"
$downloadSuccess = $false

try {
    $releaseInfo = Invoke-RestMethod "https://api.github.com/repos/$GithubRepo/releases/latest" -ErrorAction Stop
    $asset = $releaseInfo.assets | Where-Object { $_.name -like "*win-x64*" } | Select-Object -First 1

    if ($asset) {
        Write-Host "  Downloading from GitHub releases..." -ForegroundColor Yellow
        Invoke-WebRequest -Uri $asset.browser_download_url -OutFile $zipPath
        Expand-Archive -Path $zipPath -DestinationPath $InstallDir -Force
        Remove-Item $zipPath -ErrorAction SilentlyContinue
        $downloadSuccess = $true
    }
} catch {
    Write-Warn "GitHub release not found, building from source..."
}

# If no release, try to build from local source
if (-not $downloadSuccess) {
    $localSource = "C:\Users\Hun\Desktop\Labomaax"
    if (Test-Path $localSource) {
        Write-Host "  Building from local source..." -ForegroundColor Yellow
        Push-Location $localSource
        dotnet publish src/LaboMax.CLI -c Release -o $InstallDir --verbosity quiet
        Pop-Location
        $downloadSuccess = $true
    }
}

if (-not $downloadSuccess) {
    Write-Fail "Could not install labomaxx CLI"
    exit 1
}

Write-OK "CLI installed to: $InstallDir"

# 5. Add to PATH
$userPath = [Environment]::GetEnvironmentVariable("Path", "User")
if ($userPath -notlike "*$InstallDir*") {
    [Environment]::SetEnvironmentVariable("Path", "$userPath;$InstallDir", "User")
    $env:Path = "$env:Path;$InstallDir"
    Write-OK "Added to PATH"
}

# Done
Write-Host ""
Write-Host "=============================================" -ForegroundColor Green
Write-Host "         INSTALLATION COMPLETE!" -ForegroundColor Green
Write-Host "=============================================" -ForegroundColor Green
Write-Host ""
Write-Host "IMPORTANT: Restart your terminal!" -ForegroundColor Yellow
Write-Host ""
Write-Host "Then run:" -ForegroundColor Cyan
Write-Host '  labomaxx turbo "README 작성해줘"' -ForegroundColor White
Write-Host ""
Write-Host "Slash commands (type / in chat):" -ForegroundColor Cyan
Write-Host "  /help    - Show all commands" -ForegroundColor White
Write-Host "  /clear   - Clear screen" -ForegroundColor White
Write-Host "  /status  - Show status" -ForegroundColor White
Write-Host "  /exit    - Exit" -ForegroundColor White
Write-Host ""
