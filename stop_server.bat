@echo off
title EduGuard Stop Server
color 0e
cd /d "%~dp0"

echo ===================================================
echo   EduGuard - Stopping server console (port 3000)
echo ===================================================
echo.

powershell -NoProfile -Command "$conns = Get-NetTCPConnection -LocalPort 3000 -State Listen -ErrorAction SilentlyContinue; if (-not $conns) { Write-Host 'No process is listening on port 3000. Nothing to stop.' -ForegroundColor Yellow } else { $conns | Select-Object -ExpandProperty OwningProcess -Unique | ForEach-Object { Write-Host ('Killing process PID=' + $_) -ForegroundColor Cyan; Stop-Process -Id $_ -Force -ErrorAction SilentlyContinue }; Write-Host '[OK] Server console stopped.' -ForegroundColor Green }"

echo.
pause
