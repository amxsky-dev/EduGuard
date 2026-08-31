@echo off
title EduGuard Client Build
color 0a
cd /d "%~dp0"

echo ===================================================
echo   EduGuard - Build client and update package
echo ===================================================
echo.

where dotnet >nul 2>&1
if errorlevel 1 (
    echo [ERROR] .NET SDK not found!
    echo Please install .NET 8 SDK: https://dotnet.microsoft.com/download/dotnet/8.0
    echo.
    pause
    exit /b 1
)

echo [1/2] Publishing self-contained single-file (EduGuard.Tray.exe)...
dotnet publish EduGuard.Client/EduGuard.Tray/EduGuard.Tray.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o publish\standalone\EduGuardTray
if errorlevel 1 (
    echo.
    echo [FAILED] Publish error. Check the log above.
    pause
    exit /b 1
)

echo.
echo [2/2] Updating student package...
copy /y "publish\standalone\EduGuardTray\EduGuard.Tray.exe" "学生端分发包_云管托盘版\EduGuard.Tray.exe" >nul 2>&1
if errorlevel 1 (
    echo [FAILED] Copy was denied. If the tray app is running, exit it first.
    pause
    exit /b 1
)

echo.
echo ===================================================
echo   [OK] Client built and package updated successfully!
echo ===================================================
echo.
pause
