<#
.SYNOPSIS
    Labomaxx 부트스트랩 - 어디서든 한 줄로 설치

.DESCRIPTION
    PowerShell에서 실행:
    iex (irm https://raw.githubusercontent.com/YOUR_REPO/labomaxx/main/bootstrap.ps1)

    또는 로컬에서:
    iex (gc C:\Users\Hun\Desktop\Labomaax\bootstrap.ps1 -Raw)
#>

$ErrorActionPreference = "Stop"

Write-Host ""
Write-Host "  _          _                                   " -ForegroundColor Blue
Write-Host " | |    __ _| |__   ___  _ __ ___   __ ___  ____ " -ForegroundColor Blue
Write-Host " | |   / _`` | '_ \ / _ \| '_ `` _ \ / _`` \ \/ /   " -ForegroundColor Blue
Write-Host " | |__| (_| | |_) | (_) | | | | | | (_| |>  <    " -ForegroundColor Blue
Write-Host " |_____\__,_|_.__/ \___/|_| |_| |_|\__,_/_/\_\   " -ForegroundColor Blue
Write-Host "                                          by Pedro" -ForegroundColor DarkGray
Write-Host ""

$InstallDir = "$env:LOCALAPPDATA\Labomaxx"
$RepoUrl = "https://github.com/user/labomaxx/releases/latest/download"  # GitHub 올린 후 수정

# scoop 있으면 scoop으로 설치
$scoop = Get-Command scoop -ErrorAction SilentlyContinue
if ($scoop) {
    Write-Host "[>] Installing via scoop..." -ForegroundColor Cyan
    # scoop bucket add labomaxx https://github.com/user/labomaxx-bucket
    # scoop install labomaxx
    # exit 0
}

# 직접 설치
Write-Host "[>] Installing labomaxx..." -ForegroundColor Cyan

# 설치 디렉토리 생성
if (-not (Test-Path $InstallDir)) {
    New-Item -ItemType Directory -Path $InstallDir -Force | Out-Null
}

# 의존성 확인
Write-Host "[1/4] Checking .NET SDK..." -ForegroundColor Yellow
$dotnet = Get-Command dotnet -ErrorAction SilentlyContinue
if (-not $dotnet) {
    Write-Host "Installing .NET 8 SDK..." -ForegroundColor Yellow
    winget install Microsoft.DotNet.SDK.8 --accept-package-agreements --accept-source-agreements -h
    $env:Path = [Environment]::GetEnvironmentVariable("Path","Machine") + ";" + [Environment]::GetEnvironmentVariable("Path","User")
}
Write-Host "[OK] .NET SDK ready" -ForegroundColor Green

Write-Host "[2/4] Checking Ollama..." -ForegroundColor Yellow
$ollama = Get-Command ollama -ErrorAction SilentlyContinue
if (-not $ollama) {
    Write-Host "Installing Ollama..." -ForegroundColor Yellow
    winget install Ollama.Ollama --accept-package-agreements --accept-source-agreements -h
    $env:Path = [Environment]::GetEnvironmentVariable("Path","Machine") + ";" + [Environment]::GetEnvironmentVariable("Path","User")
}
Write-Host "[OK] Ollama ready" -ForegroundColor Green

Write-Host "[3/4] Setting up models..." -ForegroundColor Yellow
Start-Process "ollama" -ArgumentList "serve" -WindowStyle Hidden -ErrorAction SilentlyContinue
Start-Sleep -Seconds 2
& ollama pull qwen2.5 2>$null
Write-Host "[OK] Models ready" -ForegroundColor Green

Write-Host "[4/4] Installing CLI..." -ForegroundColor Yellow

# GitHub Release에서 다운로드 (나중에 활성화)
# $zipUrl = "$RepoUrl/labomaxx-win-x64.zip"
# Invoke-WebRequest -Uri $zipUrl -OutFile "$env:TEMP\labomaxx.zip"
# Expand-Archive -Path "$env:TEMP\labomaxx.zip" -DestinationPath $InstallDir -Force

# 현재는 로컬 빌드
$projectRoot = "C:\Users\Hun\Desktop\Labomaax"
if (Test-Path $projectRoot) {
    Push-Location $projectRoot
    dotnet publish src/LaboMax.CLI -c Release -o $InstallDir --verbosity quiet
    Pop-Location
}

# PATH 추가
$userPath = [Environment]::GetEnvironmentVariable("Path", "User")
if ($userPath -notlike "*$InstallDir*") {
    [Environment]::SetEnvironmentVariable("Path", "$userPath;$InstallDir", "User")
    $env:Path = "$env:Path;$InstallDir"
}

Write-Host ""
Write-Host "=============================================" -ForegroundColor Green
Write-Host "         INSTALLATION COMPLETE!" -ForegroundColor Green
Write-Host "=============================================" -ForegroundColor Green
Write-Host ""
Write-Host "Restart your terminal, then run:" -ForegroundColor Yellow
Write-Host "  labomaxx turbo `"README 작성해줘`"" -ForegroundColor White
Write-Host ""
