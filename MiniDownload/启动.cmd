@echo off
setlocal
cd /d "%~dp0"
if exist "dist\MiniDownload\MiniDownload.exe" goto run
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0build.ps1"
if errorlevel 1 (
    pause
    exit /b 1
)
:run
start "" "%~dp0dist\MiniDownload\MiniDownload.exe"
