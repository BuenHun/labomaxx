@echo off
title Labomaxx Installer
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
echo          ONE-CLICK INSTALLER
echo ===============================================
echo.

cd /d "%~dp0"

:: Check PowerShell
where powershell >nul 2>&1
if %errorlevel% neq 0 (
    echo [X] PowerShell not found!
    pause
    exit /b 1
)

:: Run install script
powershell -ExecutionPolicy Bypass -File "%~dp0install.ps1"

echo.
echo ===============================================
echo Press any key to close...
pause >nul
