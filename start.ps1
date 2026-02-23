<#
.SYNOPSIS
    Labomaxx 원클릭 실행 스크립트
.DESCRIPTION
    이 스크립트 하나로 모든 준비와 실행이 자동으로 진행됩니다.
    - Ollama 설치 확인 및 모델 다운로드
    - 프로젝트 빌드
    - Core 서버 시작
    - CLI 실행
.EXAMPLE
    .\start.ps1           # 대화형 모드
    .\start.ps1 -Goal "README 작성"  # 특정 목표로 실행
#>

param(
    [string]$Goal = "",
    [switch]$SkipBuild,
    [switch]$ServerOnly,
    [switch]$CliOnly
)

$ErrorActionPreference = "Stop"
$ProjectRoot = $PSScriptRoot
$CoreProject = "$ProjectRoot\src\LaboMax.Core"
$CliProject = "$ProjectRoot\src\LaboMax.CLI"

# 색상 출력 함수
function Write-Step { param($msg) Write-Host "`n[$([char]0x2192)] $msg" -ForegroundColor Cyan }
function Write-Success { param($msg) Write-Host "[OK] $msg" -ForegroundColor Green }
function Write-Warning { param($msg) Write-Host "[!] $msg" -ForegroundColor Yellow }
function Write-Error { param($msg) Write-Host "[X] $msg" -ForegroundColor Red }

# 배너 출력
function Show-Banner {
    Write-Host ""
    Write-Host "  _          _                                   " -ForegroundColor Blue
    Write-Host " | |    __ _| |__   ___  _ __ ___   __ ___  ____ " -ForegroundColor Blue
    Write-Host " | |   / _`` | '_ \ / _ \| '_ `` _ \ / _`` \ \/ /   " -ForegroundColor Blue
    Write-Host " | |__| (_| | |_) | (_) | | | | | | (_| |>  <    " -ForegroundColor Blue
    Write-Host " |_____\__,_|_.__/ \___/|_| |_| |_|\__,_/_/\_\   " -ForegroundColor Blue
    Write-Host "                                          by Pedro" -ForegroundColor DarkGray
    Write-Host ""
}

# .NET SDK 확인
function Test-DotNet {
    Write-Step "Checking .NET SDK..."
    try {
        $version = dotnet --version
        if ($version -match "^8\.") {
            Write-Success ".NET 8 SDK found: $version"
            return $true
        } else {
            Write-Warning ".NET $version found, but .NET 8 is recommended"
            return $true
        }
    } catch {
        Write-Error ".NET SDK not found!"
        Write-Host "Install from: https://dotnet.microsoft.com/download/dotnet/8.0" -ForegroundColor Yellow
        return $false
    }
}

# Ollama 확인 및 설치
function Test-Ollama {
    Write-Step "Checking Ollama..."

    $ollamaPath = Get-Command ollama -ErrorAction SilentlyContinue
    if ($ollamaPath) {
        Write-Success "Ollama found at: $($ollamaPath.Source)"
        return $true
    }

    Write-Warning "Ollama not found. Attempting to install..."

    # winget으로 설치 시도
    try {
        $winget = Get-Command winget -ErrorAction SilentlyContinue
        if ($winget) {
            Write-Host "Installing Ollama via winget..." -ForegroundColor Yellow
            winget install Ollama.Ollama --accept-package-agreements --accept-source-agreements

            # PATH 새로고침
            $env:Path = [System.Environment]::GetEnvironmentVariable("Path","Machine") + ";" + [System.Environment]::GetEnvironmentVariable("Path","User")

            Write-Success "Ollama installed successfully"
            return $true
        }
    } catch {
        Write-Warning "winget installation failed"
    }

    Write-Error "Please install Ollama manually from: https://ollama.com/download"
    return $false
}

# Ollama 서비스 시작 및 모델 확인
function Start-OllamaAndModels {
    Write-Step "Starting Ollama service..."

    # Ollama 서비스가 실행 중인지 확인
    try {
        $response = Invoke-RestMethod -Uri "http://localhost:11434/api/tags" -Method Get -TimeoutSec 2 -ErrorAction SilentlyContinue
        Write-Success "Ollama service is running"
    } catch {
        Write-Host "Starting Ollama..." -ForegroundColor Yellow
        Start-Process "ollama" -ArgumentList "serve" -WindowStyle Hidden
        Start-Sleep -Seconds 3
    }

    # 필요한 모델 확인 및 다운로드
    $requiredModels = @("qwen2.5", "nomic-embed-text")

    try {
        $response = Invoke-RestMethod -Uri "http://localhost:11434/api/tags" -Method Get -TimeoutSec 5
        $installedModels = $response.models | ForEach-Object { $_.name -replace ":latest", "" }
    } catch {
        $installedModels = @()
    }

    foreach ($model in $requiredModels) {
        if ($installedModels -contains $model) {
            Write-Success "Model '$model' is ready"
        } else {
            Write-Host "Downloading model '$model'... (this may take a few minutes)" -ForegroundColor Yellow
            & ollama pull $model
            if ($LASTEXITCODE -eq 0) {
                Write-Success "Model '$model' downloaded"
            } else {
                Write-Warning "Failed to download '$model', continuing anyway..."
            }
        }
    }
}

# 프로젝트 빌드
function Build-Project {
    if ($SkipBuild) {
        Write-Step "Skipping build (--SkipBuild)"
        return $true
    }

    Write-Step "Building project..."
    Push-Location $ProjectRoot

    try {
        $output = dotnet build LaboMax.sln -c Release --verbosity quiet 2>&1
        if ($LASTEXITCODE -eq 0) {
            Write-Success "Build successful"
            return $true
        } else {
            Write-Error "Build failed"
            Write-Host $output -ForegroundColor Red
            return $false
        }
    } finally {
        Pop-Location
    }
}

# Core 서버 시작
function Start-CoreServer {
    Write-Step "Starting Core server..."

    # 이미 실행 중인지 확인
    try {
        $response = Invoke-RestMethod -Uri "http://localhost:5000/health" -Method Get -TimeoutSec 2 -ErrorAction SilentlyContinue
        Write-Success "Core server is already running"
        return $true
    } catch {
        # 서버 시작
        Write-Host "Launching Core server..." -ForegroundColor Yellow

        $pinfo = New-Object System.Diagnostics.ProcessStartInfo
        $pinfo.FileName = "dotnet"
        $pinfo.Arguments = "run --project `"$CoreProject`" --no-build -c Release"
        $pinfo.WorkingDirectory = $ProjectRoot
        $pinfo.UseShellExecute = $false
        $pinfo.CreateNoWindow = $true
        $pinfo.RedirectStandardOutput = $true
        $pinfo.RedirectStandardError = $true

        $process = [System.Diagnostics.Process]::Start($pinfo)

        # 서버 준비 대기 (최대 30초)
        Write-Host "Waiting for server to be ready..." -ForegroundColor Yellow
        $maxWait = 30
        $waited = 0

        while ($waited -lt $maxWait) {
            Start-Sleep -Seconds 1
            $waited++

            try {
                $response = Invoke-RestMethod -Uri "http://localhost:5000/health" -Method Get -TimeoutSec 1 -ErrorAction SilentlyContinue
                Write-Success "Core server is ready! (http://localhost:5000)"
                return $true
            } catch {
                Write-Host "." -NoNewline -ForegroundColor DarkGray
            }
        }

        Write-Warning "Server startup timeout, but continuing..."
        return $true
    }
}

# CLI 실행
function Start-Cli {
    Write-Step "Starting CLI..."
    Write-Host ""

    Push-Location $ProjectRoot

    try {
        if ($Goal) {
            Write-Host "Executing goal: $Goal" -ForegroundColor Cyan
            & dotnet run --project $CliProject --no-build -c Release -- run $Goal
        } else {
            & dotnet run --project $CliProject --no-build -c Release -- run
        }
    } finally {
        Pop-Location
    }
}

# 메인 실행
function Main {
    Show-Banner

    Write-Host "Labomaxx One-Click Launcher" -ForegroundColor White
    Write-Host "===========================" -ForegroundColor DarkGray

    # 1. .NET 확인
    if (-not (Test-DotNet)) {
        exit 1
    }

    # CLI만 모드
    if ($CliOnly) {
        Start-Cli
        exit 0
    }

    # 2. Ollama 확인
    if (-not (Test-Ollama)) {
        exit 1
    }

    # 3. Ollama 서비스 및 모델
    Start-OllamaAndModels

    # 4. 빌드
    if (-not (Build-Project)) {
        exit 1
    }

    # 5. Core 서버 시작
    Start-CoreServer

    # 서버만 모드
    if ($ServerOnly) {
        Write-Host "`nCore server running. Press Ctrl+C to stop." -ForegroundColor Green
        Write-Host "API: http://localhost:5000" -ForegroundColor Cyan
        Write-Host "Health: http://localhost:5000/health" -ForegroundColor Cyan

        # 무한 대기
        while ($true) { Start-Sleep -Seconds 60 }
    }

    # 6. CLI 실행
    Start-Cli
}

# 실행
Main
