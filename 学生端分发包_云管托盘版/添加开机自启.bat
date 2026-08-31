chcp 65001 >nul
@echo off
title 设置 EduGuard 开机自启
color 0a
cd /d "%~dp0"

:: 检查是否具备管理员权限，若无则自动弹出 UAC 申请提权
net session >nul 2>&1
if %errorlevel% neq 0 (
    echo [提示] 正在请求管理员权限以添加开机自启，请在弹出的 UAC 窗口中点击“是”...
    powershell -NoProfile -ExecutionPolicy Bypass -Command "Start-Process -FilePath '%~f0' -Verb RunAs"
    exit /b
)

echo ===================================================
echo   正在添加 EduGuard 学生端开机自启 (计划任务方式)...
echo ===================================================
echo.

powershell -NoProfile -ExecutionPolicy Bypass -Command "$exePath = '%~dp0EduGuard.Tray.exe'; $action = New-ScheduledTaskAction -Execute $exePath; $trigger = New-ScheduledTaskTrigger -AtLogOn; $principal = New-ScheduledTaskPrincipal -UserId $env:USERNAME -RunLevel Highest; $settings = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -ExecutionTimeLimit 0; Register-ScheduledTask -TaskName 'EduGuard_AutoStart' -Action $action -Trigger $trigger -Principal $principal -Settings $settings -Force; Write-Host '[OK] 已成功添加开机自启，下次登录将自动启动 EduGuard 学生端。' -ForegroundColor Green"

echo.
pause
