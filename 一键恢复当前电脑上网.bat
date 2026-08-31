@echo off
chcp 65001 >nul
title EduGuard - 一键恢复网络与解除管控
color 0a
cd /d "%~dp0"

REM 检查管理员权限，若无则自动弹出 UAC 提权
>nul 2>&1 "%SYSTEMROOT%\system32\cacls.exe" "%SYSTEMROOT%\system32\config\system"
if '%errorlevel%' neq '0' (
    echo [提示] 正在请求管理员权限，请在弹出的 UAC 窗口中点击“是”...
    echo Set UAC = CreateObject^("Shell.Application"^) > "%temp%\getadmin.vbs"
    echo UAC.ShellExecute "cmd.exe", "/c ""%~f0""", "", "runas", 1 >> "%temp%\getadmin.vbs"
    "%temp%\getadmin.vbs"
    del "%temp%\getadmin.vbs"
    exit /b
)

cls
echo ===================================================
echo     EduGuard 应急工具 - 正在完全解除上网管控限制
echo ===================================================
echo.

echo [1/7] 正在停止与终止后台管控服务/进程...
net stop EduGuardService >nul 2>&1
sc stop EduGuardService >nul 2>&1
taskkill /f /im EduGuard.Service.exe >nul 2>&1
taskkill /f /im EduGuard.Tray.exe >nul 2>&1
taskkill /f /im EduGuard.Tester.exe >nul 2>&1
taskkill /f /im msedge.exe >nul 2>&1

echo [2/7] 正在清理开机自启任务...
schtasks /delete /tn "EduGuard_AutoStart" /f >nul 2>&1

echo [3/7] 正在重置本地策略缓存...
if exist "%ProgramData%\EduGuard" (
    rd /s /q "%ProgramData%\EduGuard" >nul 2>&1
)

echo [4/7] 正在彻底清除 Edge 浏览器管控策略...
reg delete "HKLM\SOFTWARE\Policies\Microsoft\Edge" /f >nul 2>&1
reg delete "HKCU\SOFTWARE\Policies\Microsoft\Edge" /f >nul 2>&1

echo [5/7] 正在恢复任务管理器与注册表权限...
reg delete "HKCU\Software\Microsoft\Windows\CurrentVersion\Policies\System" /v "DisableTaskMgr" /f >nul 2>&1
reg delete "HKCU\Software\Microsoft\Windows\CurrentVersion\Policies\System" /v "DisableRegistryTools" /f >nul 2>&1
reg delete "HKLM\Software\Microsoft\Windows\CurrentVersion\Policies\System" /v "DisableTaskMgr" /f >nul 2>&1
reg delete "HKLM\Software\Microsoft\Windows\CurrentVersion\Policies\System" /v "DisableRegistryTools" /f >nul 2>&1

echo [6/7] 正在重置网络代理设置...
reg add "HKCU\Software\Microsoft\Windows\CurrentVersion\Internet Settings" /v "ProxyEnable" /t REG_DWORD /d 0 /f >nul 2>&1
reg delete "HKCU\Software\Microsoft\Windows\CurrentVersion\Internet Settings" /v "ProxyServer" /f >nul 2>&1
reg delete "HKCU\Software\Microsoft\Windows\CurrentVersion\Internet Settings" /v "AutoConfigURL" /f >nul 2>&1

echo [7/7] 正在刷新 DNS 缓存...
ipconfig /flushdns >nul 2>&1

echo.
echo ===================================================
echo   [OK] 本机网络与 Edge 浏览器限制已完全解除！
echo   [OK] 所有策略已清空，可正常自由访问互联网。
echo ===================================================
echo.
pause
