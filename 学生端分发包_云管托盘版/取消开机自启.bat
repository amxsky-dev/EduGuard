@echo off
title 取消 EduGuard 开机自启
color 0e
cd /d "%~dp0"

:: 检查是否具备管理员权限，若无则自动弹出 UAC 申请提权
net session >nul 2>&1
if %errorlevel% neq 0 (
    echo [提示] 正在请求管理员权限以取消开机自启，请在弹出的 UAC 窗口中点击“是”...
    powershell -NoProfile -ExecutionPolicy Bypass -Command "Start-Process -FilePath '%~f0' -Verb RunAs"
    exit /b
)

echo ===================================================
echo   正在取消 EduGuard 学生端开机自启计划任务与启动项...
echo ===================================================
echo.

powershell -NoProfile -ExecutionPolicy Bypass -Command "Get-ScheduledTask -ErrorAction SilentlyContinue | Where-Object { $_.TaskName -like '*EduGuard*' } | Unregister-ScheduledTask -Confirm:$false -ErrorAction SilentlyContinue" >nul 2>&1
schtasks /delete /tn "EduGuard_AutoStart" /f >nul 2>&1
schtasks /delete /tn "\EduGuard_AutoStart" /f >nul 2>&1
reg delete "HKCU\Software\Microsoft\Windows\CurrentVersion\Run" /v "EduGuard" /f >nul 2>&1
reg delete "HKLM\Software\Microsoft\Windows\CurrentVersion\Run" /v "EduGuard" /f >nul 2>&1

echo [OK] 已成功取消 EduGuard 学生端全部开机自启项！
echo.
pause
