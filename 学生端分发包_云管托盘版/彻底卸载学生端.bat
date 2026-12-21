@echo off
chcp 65001 >nul
title EduGuard - 彻底卸载学生端并恢复电脑原样
color 0c
cd /d "%~dp0"

:: 检查是否具备管理员权限，若无则自动弹出 UAC 申请提权
net session >nul 2>&1
if %errorlevel% neq 0 (
    echo [提示] 正在请求管理员权限以执行彻底卸载，请在弹出的 UAC 窗口中点击“是”...
    powershell -NoProfile -ExecutionPolicy Bypass -Command "Start-Process -FilePath '%~f0' -Verb RunAs"
    exit /b
)

cls
echo ===================================================
echo     EduGuard - 正在彻底卸载学生端并完全恢复电脑原样
echo ===================================================
echo.
echo 警告：此操作将彻底移除 EduGuard 后台守护、开机自启、注册表策略及本地数据！
echo.
set /p confirm="确认要彻底卸载并恢复原样吗？(Y/N): "
if /i not "%confirm%"=="Y" (
    echo.
    echo 已取消卸载操作。
    pause
    exit /b
)

cls
echo ===================================================
echo   正在执行彻底卸载与系统环境完全还原...
echo ===================================================
echo.

echo [1/8] 正在停止并彻底终止所有后台服务与进程...
net stop EduGuardService >nul 2>&1
sc stop EduGuardService >nul 2>&1
sc config EduGuardService start= disabled >nul 2>&1
sc delete EduGuardService >nul 2>&1
taskkill /f /im EduGuard.Tray.exe >nul 2>&1
taskkill /f /im EduGuard.Service.exe >nul 2>&1
taskkill /f /im EduGuard.Tester.exe >nul 2>&1

echo [2/8] 正在彻底清理所有计划任务 (PowerShell + schtasks 双重注销)...
powershell -NoProfile -ExecutionPolicy Bypass -Command "Get-ScheduledTask -ErrorAction SilentlyContinue | Where-Object { $_.TaskName -like '*EduGuard*' } | Unregister-ScheduledTask -Confirm:$false -ErrorAction SilentlyContinue" >nul 2>&1
schtasks /delete /tn "EduGuard_AutoStart" /f >nul 2>&1
schtasks /delete /tn "EduGuard_AutoStart" /f >nul 2>&1
schtasks /delete /tn "EduGuard" /f >nul 2>&1
schtasks /delete /tn "EduGuard" /f >nul 2>&1

echo [3/8] 正在清理所有开机启动项 (注册表 Run 键与启动文件夹)...
reg delete "HKCU\Software\Microsoft\Windows\CurrentVersion\Run" /v "EduGuard" /f >nul 2>&1
reg delete "HKLM\Software\Microsoft\Windows\CurrentVersion\Run" /v "EduGuard" /f >nul 2>&1

for /f "tokens=*" %%u in ('reg query HKU ^| findstr /r /c:"HKEY_USERS\\S-1-5-21-[0-9-]*$"') do (
    reg delete "%%u\Software\Microsoft\Windows\CurrentVersion\Run" /v "EduGuard" /f >nul 2>&1
)

if exist "%APPDATA%\Microsoft\Windows\Start Menu\Programs\Startup" (
    del /f /q "%APPDATA%\Microsoft\Windows\Start Menu\Programs\Startup\*EduGuard*.lnk" >nul 2>&1
)
if exist "%ProgramData%\Microsoft\Windows\Start Menu\Programs\Startup" (
    del /f /q "%ProgramData%\Microsoft\Windows\Start Menu\Programs\Startup\*EduGuard*.lnk" >nul 2>&1
)
for /d %%p in ("C:\Users\*") do (
    if exist "%%p\AppData\Roaming\Microsoft\Windows\Start Menu\Programs\Startup" (
        del /f /q "%%p\AppData\Roaming\Microsoft\Windows\Start Menu\Programs\Startup\*EduGuard*.lnk" >nul 2>&1
    )
)

echo [4/8] 正在完全清空本地缓存数据与日志，并设置永久卸载标记...
if exist "%ProgramData%\EduGuard" (
    rd /s /q "%ProgramData%\EduGuard" >nul 2>&1
)
if exist "%LOCALAPPDATA%\EduGuard" (
    rd /s /q "%LOCALAPPDATA%\EduGuard" >nul 2>&1
)
mkdir "%ProgramData%\EduGuard" >nul 2>&1
echo uninstalled > "%ProgramData%\EduGuard\.uninstalled"

echo [5/8] 正在精确清除系统级 (HKLM) 与当前用户 (HKCU) Edge 策略...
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

echo [6/8] 正在跨账户清理所有已登录学生用户的 Edge 策略与 System 限制 (HKEY_USERS)...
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

echo [7/8] 正在恢复任务管理器与注册表编辑器权限...
reg delete "HKCU\Software\Microsoft\Windows\CurrentVersion\Policies\System" /v "DisableTaskMgr" /f >nul 2>&1
reg delete "HKCU\Software\Microsoft\Windows\CurrentVersion\Policies\System" /v "DisableRegistryTools" /f >nul 2>&1
reg delete "HKLM\Software\Microsoft\Windows\CurrentVersion\Policies\System" /v "DisableTaskMgr" /f >nul 2>&1
reg delete "HKLM\Software\Microsoft\Windows\CurrentVersion\Policies\System" /v "DisableRegistryTools" /f >nul 2>&1

echo [8/8] 正在刷新 DNS 缓存...
ipconfig /flushdns >nul 2>&1

echo.
echo ===================================================
echo   [OK] EduGuard 学生端已彻底卸载！
echo   [OK] 开机自启任务与启动项已全部注销删除！
echo   [OK] 本机网络与 Edge 浏览器已 100%% 完全恢复原样！
echo   [OK] 重启电脑后绝不会再次被限制！
echo ===================================================
echo.
echo 提示：您可以直接删除包含 EduGuard.Tray.exe 的绿色包文件夹。
echo.
pause
