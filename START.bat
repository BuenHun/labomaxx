@echo off
title Labomaxx Launcher
color 0B
echo.
echo   _          _
echo  ^| ^|    __ _^| ^|__   ___  _ __ ___   __ ___  ____
echo  ^| ^|   / _` ^| '_ \ / _ \^| '_ ` _ \ / _` \ \/ /
echo  ^| ^|__^| (_^| ^| ^|_) ^| (_) ^| ^| ^| ^| ^| ^| (_^| ^|^>  ^<
echo  ^|_____\__,_^|_.__/ \___/^|_^| ^|_^| ^|_^|\__,_/_/\_\
echo                                           by Pedro
echo.
echo ===============================================
echo          Labomaxx One-Click Launcher
echo ===============================================
echo.

cd /d "%~dp0"

echo [1/5] Checking .NET SDK...
dotnet --version >nul 2>&1
if %errorlevel% neq 0 (
    echo [X] .NET SDK not found!
    echo     Please install from: https://dotnet.microsoft.com/download/dotnet/8.0
    pause
    exit /b 1
)
echo [OK] .NET SDK found

echo.
echo [2/5] Checking Ollama...
where ollama >nul 2>&1
if %errorlevel% neq 0 (
    echo [!] Ollama not found. Please install from: https://ollama.com/download
    echo     Continuing without LLM support...
) else (
    echo [OK] Ollama found
    echo.
    echo [3/5] Checking models...
    ollama list | findstr /C:"qwen2.5" >nul 2>&1
    if %errorlevel% neq 0 (
        echo Downloading qwen2.5 model ^(this may take a few minutes^)...
        ollama pull qwen2.5
    )
    echo [OK] Models ready
)

echo.
echo [4/5] Building project...
dotnet build LaboMax.sln -c Release --verbosity quiet
if %errorlevel% neq 0 (
    echo [X] Build failed!
    pause
    exit /b 1
)
echo [OK] Build successful

echo.
echo [5/5] Starting services...
echo.

:: Start Core server in new window
start "Labomaxx Core" cmd /c "dotnet run --project src\LaboMax.Core --no-build -c Release"

:: Wait for server
echo Waiting for Core server to start...
timeout /t 5 /nobreak >nul

:: Run CLI
echo.
echo ===============================================
echo           Labomaxx is ready!
echo ===============================================
echo.
dotnet run --project src\LaboMax.CLI --no-build -c Release -- run

pause
