@echo off
title EduGuard Server Console
color 0b
cd /d "%~dp0"

echo ===================================================
echo   EduGuard Server starting (http://localhost:3000)
echo ===================================================
echo.

where node >nul 2>&1
if errorlevel 1 (
    echo [ERROR] Node.js not found!
    echo Please install Node.js first: https://nodejs.org
    echo.
    pause
    exit /b 1
)

cd /d "%~dp0EduGuard.Server"

if not exist "node_modules" (
    echo [INFO] First run - installing dependencies, running npm install...
    call npm install
    echo.
)

echo [1/2] Starting server console...
echo [2/2] Do NOT close this window. Closing it stops the server.
echo.

node src/server.js
if errorlevel 1 (
    echo.
    echo ===================================================
    echo [INFO] Server stopped or exited unexpectedly.
    echo If port 3000 is busy, run stop_server.bat to release it.
    echo ===================================================
    echo.
    pause
)
