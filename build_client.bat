chcp 65001 >nul
@echo off
title EduGuard 一键编译学生端
color 0b
cd /d "%~dp0"

where dotnet >nul 2>&1
if errorlevel 1 (
    echo [错误] 未检测到 .NET 8 SDK，请先安装: https://dotnet.microsoft.com/download/dotnet/8.0
    echo.
    pause
    exit /b 1
)

echo ===================================================
echo   正在发布 EduGuard 学生端单文件 exe (自包含 .NET 8 运行库)...
echo ===================================================
echo.
dotnet publish EduGuard.Client\EduGuard.Tray\EduGuard.Tray.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish\standalone\EduGuardTray
if errorlevel 1 (
    echo.
    echo [错误] 编译失败，请查看上方错误信息。若为还原 NuGet 超时，可执行:
    echo        dotnet nuget add source https://nuget.cdn.azure.cn/v3/index.json -n cn
    pause
    exit /b 1
)

if not exist "学生端分发包_云管托盘版" mkdir "学生端分发包_云管托盘版"
copy /y "publish\standalone\EduGuardTray\EduGuard.Tray.exe" "学生端分发包_云管托盘版\EduGuard.Tray.exe" >nul
if errorlevel 1 (
    echo.
    echo [错误] 拷贝 exe 失败，请先退出正在运行的 EduGuard.Tray.exe 后重试。
    pause
    exit /b 1
)

echo.
echo [完成] 已生成: 学生端分发包_云管托盘版\EduGuard.Tray.exe
echo 将整个“学生端分发包_云管托盘版”文件夹复制到学生机，
echo 并把 config.example.json 复制为 config.json、填入教师机 IP 即可使用。
echo.
pause
