@echo off
chcp 65001 >nul
title EduGuard - 一键恢复网络与解除管控
color 0a
cd /d "%~dp0"

:: 检查是否具备管理员权限，若无则自动弹出 UAC 申请提权
net session >nul 2>&1
if %errorlevel% neq 0 (
    echo [提示] 正在请求管理员权限，请在弹出的 UAC 窗口中点击“是”...
    powershell -NoProfile -ExecutionPolicy Bypass -Command "Start-Process -FilePath '%~f0' -Verb RunAs"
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

echo [2/7] 正在清理开机自启任务与启动项...
powershell -NoProfile -ExecutionPolicy Bypass -Command "Get-ScheduledTask -ErrorAction SilentlyContinue | Where-Object { $_.TaskName -like '*EduGuard*' } | Unregister-ScheduledTask -Confirm:$false -ErrorAction SilentlyContinue" >nul 2>&1
schtasks /delete /tn "EduGuard_AutoStart" /f >nul 2>&1
schtasks /delete /tn "EduGuard_AutoStart" /f >nul 2>&1
reg delete "HKCU\Software\Microsoft\Windows\CurrentVersion\Run" /v "EduGuard" /f >nul 2>&1
reg delete "HKLM\Software\Microsoft\Windows\CurrentVersion\Run" /v "EduGuard" /f >nul 2>&1

echo [3/7] 正在重置本地策略为自由上网模式...
if not exist "%ProgramData%\EduGuard" mkdir "%ProgramData%\EduGuard" >nul 2>&1
echo {"id":"unlocked","name":"自由上网模式","isActive":false,"urlAllowlist":[],"updatedAt":"2026-08-31T00:00:00.000Z"} > "%ProgramData%\EduGuard\policy_cache.json"

echo [4/7] 正在精确清理 Edge 学习专线管控策略...
reg delete "HKLM\SOFTWARE\Policies\Microsoft\Edge\URLBlocklist" /f >nul 2>&1
reg delete "HKLM\SOFTWARE\Policies\Microsoft\Edge\URLAllowlist" /f >nul 2>&1
reg delete "HKLM\SOFTWARE\Policies\Microsoft\Edge\ExtensionInstallBlocklist" /f >nul 2>&1
reg delete "HKLM\SOFTWARE\Policies\Microsoft\Edge" /v "DeveloperToolsAvailability" /f >nul 2>&1
reg delete "HKLM\SOFTWARE\Policies\Microsoft\Edge" /v "InPrivateModeAvailability" /f >nul 2>&1
reg delete "HKLM\SOFTWARE\Policies\Microsoft\Edge" /v "BrowserAddProfileEnabled" /f >nul 2>&1
reg delete "HKLM\SOFTWARE\Policies\Microsoft\Edge" /v "DnsOverHttpsMode" /f >nul 2>&1
reg delete "HKLM\SOFTWARE\Policies\Microsoft\Edge" /v "DefaultSearchProviderEnabled" /f >nul 2>&1
reg delete "HKLM\SOFTWARE\Policies\Microsoft\Edge" /v "TaskManagerEnabled" /f >nul 2>&1
reg delete "HKLM\SOFTWARE\Policies\Microsoft\Edge" /v "RestoreOnStartup" /f >nul 2>&1
reg delete "HKLM\SOFTWARE\Policies\Microsoft\Edge" /v "HomepageLocation" /f >nul 2>&1
reg delete "HKLM\SOFTWARE\Policies\Microsoft\Edge" /v "HomepageIsNewTabPage" /f >nul 2>&1
reg delete "HKLM\SOFTWARE\Policies\Microsoft\Edge" /v "NewTabPageLocation" /f >nul 2>&1

reg delete "HKCU\SOFTWARE\Policies\Microsoft\Edge\URLBlocklist" /f >nul 2>&1
reg delete "HKCU\SOFTWARE\Policies\Microsoft\Edge\URLAllowlist" /f >nul 2>&1
reg delete "HKCU\SOFTWARE\Policies\Microsoft\Edge\ExtensionInstallBlocklist" /f >nul 2>&1
reg delete "HKCU\SOFTWARE\Policies\Microsoft\Edge" /v "DeveloperToolsAvailability" /f >nul 2>&1
reg delete "HKCU\SOFTWARE\Policies\Microsoft\Edge" /v "InPrivateModeAvailability" /f >nul 2>&1
reg delete "HKCU\SOFTWARE\Policies\Microsoft\Edge" /v "BrowserAddProfileEnabled" /f >nul 2>&1
reg delete "HKCU\SOFTWARE\Policies\Microsoft\Edge" /v "DnsOverHttpsMode" /f >nul 2>&1
reg delete "HKCU\SOFTWARE\Policies\Microsoft\Edge" /v "DefaultSearchProviderEnabled" /f >nul 2>&1
reg delete "HKCU\SOFTWARE\Policies\Microsoft\Edge" /v "TaskManagerEnabled" /f >nul 2>&1
reg delete "HKCU\SOFTWARE\Policies\Microsoft\Edge" /v "RestoreOnStartup" /f >nul 2>&1
reg delete "HKCU\SOFTWARE\Policies\Microsoft\Edge" /v "HomepageLocation" /f >nul 2>&1
reg delete "HKCU\SOFTWARE\Policies\Microsoft\Edge" /v "HomepageIsNewTabPage" /f >nul 2>&1
reg delete "HKCU\SOFTWARE\Policies\Microsoft\Edge" /v "NewTabPageLocation" /f >nul 2>&1

echo [5/7] 正在跨账户清理所有已登录学生用户的策略与系统限制 (HKEY_USERS)...
for /f "tokens=*" %%u in ('reg query HKU ^| findstr /r /c:"HKEY_USERS\\S-1-5-21-[0-9-]*$"') do (
    reg delete "%%u\SOFTWARE\Policies\Microsoft\Edge\URLBlocklist" /f >nul 2>&1
    reg delete "%%u\SOFTWARE\Policies\Microsoft\Edge\URLAllowlist" /f >nul 2>&1
    reg delete "%%u\SOFTWARE\Policies\Microsoft\Edge\ExtensionInstallBlocklist" /f >nul 2>&1
    reg delete "%%u\SOFTWARE\Policies\Microsoft\Edge" /v "DeveloperToolsAvailability" /f >nul 2>&1
    reg delete "%%u\SOFTWARE\Policies\Microsoft\Edge" /v "InPrivateModeAvailability" /f >nul 2>&1
    reg delete "%%u\SOFTWARE\Policies\Microsoft\Edge" /v "BrowserAddProfileEnabled" /f >nul 2>&1
    reg delete "%%u\SOFTWARE\Policies\Microsoft\Edge" /v "DnsOverHttpsMode" /f >nul 2>&1
    reg delete "%%u\SOFTWARE\Policies\Microsoft\Edge" /v "DefaultSearchProviderEnabled" /f >nul 2>&1
    reg delete "%%u\SOFTWARE\Policies\Microsoft\Edge" /v "TaskManagerEnabled" /f >nul 2>&1
    reg delete "%%u\SOFTWARE\Policies\Microsoft\Edge" /v "RestoreOnStartup" /f >nul 2>&1
    reg delete "%%u\SOFTWARE\Policies\Microsoft\Edge" /v "HomepageLocation" /f >nul 2>&1
    reg delete "%%u\SOFTWARE\Policies\Microsoft\Edge" /v "HomepageIsNewTabPage" /f >nul 2>&1
    reg delete "%%u\SOFTWARE\Policies\Microsoft\Edge" /v "NewTabPageLocation" /f >nul 2>&1
    reg delete "%%u\Software\Microsoft\Windows\CurrentVersion\Policies\System" /v "DisableTaskMgr" /f >nul 2>&1
    reg delete "%%u\Software\Microsoft\Windows\CurrentVersion\Policies\System" /v "DisableRegistryTools" /f >nul 2>&1
)

echo [6/7] 正在恢复任务管理器与注册表编辑器权限...
reg delete "HKCU\Software\Microsoft\Windows\CurrentVersion\Policies\System" /v "DisableTaskMgr" /f >nul 2>&1
reg delete "HKCU\Software\Microsoft\Windows\CurrentVersion\Policies\System" /v "DisableRegistryTools" /f >nul 2>&1
reg delete "HKLM\Software\Microsoft\Windows\CurrentVersion\Policies\System" /v "DisableTaskMgr" /f >nul 2>&1
reg delete "HKLM\Software\Microsoft\Windows\CurrentVersion\Policies\System" /v "DisableRegistryTools" /f >nul 2>&1

echo [7/7] 正在刷新 DNS 缓存...
ipconfig /flushdns >nul 2>&1

echo.
echo ===================================================
echo   [OK] 本机网络与 Edge 浏览器限制已完全解除！
echo   [OK] 开机自启任务已取消，本地已切换为自由上网模式！
echo   [OK] 重启电脑后保持自由上网，不再受限。
echo ===================================================
echo.
pause
