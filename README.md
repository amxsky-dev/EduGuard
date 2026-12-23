# EduGuard 机房学生上网管控系统

[![Build Student Client](https://github.com/sky666svip-beep/EduGuard/actions/workflows/build.yml/badge.svg)](https://github.com/sky666svip-beep/EduGuard/actions/workflows/build.yml)
![Windows](https://img.shields.io/badge/Windows-10%20%2F%2011-0078D4?logo=windows&logoColor=white)
![Node.js](https://img.shields.io/badge/Node.js-%E2%89%A518-339933?logo=node.js&logoColor=white)
![.NET](https://img.shields.io/badge/.NET-8-512BD4?logo=dotnet&logoColor=white)
![License: MIT](https://img.shields.io/badge/License-MIT-yellow.svg)

<p align="center">
  <img src="docs/eduguard-architecture.jpg" alt="EduGuard 教师端与学生端管控架构示意图" width="100%" />
</p>

> 专为 **Windows 10 / Windows 11** 机房环境打造。由 **教师端云管理控制台** 与 **学生端云管托盘客户端** 组成，实现秒级批量策略下发、Edge 白名单锁定与娱乐防沉迷。

---

## 🧰 环境要求

| 角色 | 用途 | 需要安装 |
|------|------|----------|
| 教师机（运行控制台） | 启动教师端服务 | [Node.js](https://nodejs.org/) ≥ 18（`start_server.bat` 一键运行） |
| 学生机（运行客户端） | 运行分发包 | 无需任何环境（分发包为自包含单文件，已内含完整 .NET 8 运行库） |
| 开发机（编译客户端） | 修改/重新编译源码 | [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) + Node.js ≥ 18 |

---

## 📂 项目结构说明

```
EduGuard/
├── EduGuard.Server/                  # 教师端云管后台 (Node.js + Web Dashboard)
│   ├── src/
│   │   ├── server.js                # API 服务与 WebSocket 广播中心
│   │   ├── store.js                 # 策略模板与在线设备状态管理
│   │   └── public/                  # 现代教师端 Web 控制面板
│   └── package.json
├── EduGuard.Client/                  # 学生端 .NET 8 完整源码工程
│   ├── EduGuard.Core/               # 核心库：Edge 策略写入 / 进程看门狗 / 学习白名单规范化
│   ├── EduGuard.Service/            # 后台守护服务 (Windows Service, 可选部署)
│   ├── EduGuard.Tray/               # 学生端托盘主程序 (WinForms, 分发包主体)
│   └── EduGuard.Tester/             # 命令行调试测试工具
├── publish/                          # 🚫 构建输出 (已加入 .gitignore)
│   └── standalone/                  # 各项目自包含发布产物
├── 学生端分发包_云管托盘版/          # 📦 需分发到学生电脑的免安装绿色包
│   ├── EduGuard.Tray.exe            # 学生端托盘守护主程序 (🚫 不随仓库分发，自行编译或从 Releases 下载)
│   ├── config.example.json          # 配置模板 (复制为 config.json 后填入教师机地址)
│   ├── config.json                  # 实际配置 (🚫 已加入 .gitignore，各人按自己的教师机 IP 生成)
│   ├── 添加开机自启.bat             # 一键加入 Windows 开机启动
│   ├── 取消开机自启.bat             # 一键取消开机启动
│   ├── 彻底卸载学生端.bat           # 🗑️ 一键彻底卸载并完全恢复电脑原样 (清理策略、自启、缓存及限制)
│   └── 一键恢复当前电脑上网.bat     # 本地应急一键解控脚本
├── start_server.bat                 # 教师端一键启动服务脚本 (端口 3000)
├── stop_server.bat                  # 教师端一键停止服务脚本 (结束 3000 端口进程)
├── build_client.bat                 # 开发者一键编译并拷贝学生端 exe (需 .NET 8 SDK)
├── 彻底卸载学生端.bat               # 教师机/本机一键彻底卸载脚本
├── 一键恢复当前电脑上网.bat         # 教师机本地应急解控脚本
├── EduGuard.sln                     # .NET 8 客户端完整源码工程
├── .github/workflows/build.yml      # GitHub Actions：自动编译 exe、打包分发包、推送 v* 标签时自动发 Release
└── README.md
```

---

## 📥 从 GitHub 克隆部署（他人部署指南）

仓库只跟踪**源码、脚本和配置模板**；编译产物 `EduGuard.Tray.exe`、个人部署用的 `config.json`、`publish/`、`node_modules/` 都在 `.gitignore` 中，不会随克隆下发。按下面三步即可在任意一台电脑上把整套系统跑起来：

```powershell
git clone https://github.com/sky666svip-beep/EduGuard.git
cd EduGuard
```

**1. 教师端（需要 Node.js ≥ 18）**
- 双击根目录 [`start_server.bat`](./start_server.bat)，首次运行会自动执行 `npm install`；
- 浏览器打开 `http://localhost:3000`，默认账号 `admin`，默认密码见 `EduGuard.Server/data/store.json`（仓库内初始值为 `123`）；
- 登录后可在【教师账号管理】里修改密码，保存后会自动同步给所有在线学生机。

**2. 学生端 exe（二选一）**
- **方式 A：自行编译**（需要 [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)）：双击根目录 [`build_client.bat`](./build_client.bat)，自动发布单文件 exe 并复制到 `学生端分发包_云管托盘版/`；
- **方式 B：直接下载**：到仓库 **Releases** 页面下载 `EduGuard-student-package.zip`（完整分发包：exe + 4 个脚本 + 配置模板，解压即用）或单独的 `EduGuard.Tray.exe`。仓库自带 GitHub Actions 工作流（[`.github/workflows/build.yml`](./.github/workflows/build.yml)）：在 Actions 页面手动运行 **Build Student Client** 可下载构建产物；推送 `v*` 标签（如 `git tag v1.0.0 && git push origin v1.0.0`）会自动编译并创建 Release 附件。

**3. 生成学生端配置并分发**
- 把 `学生端分发包_云管托盘版/config.example.json` 复制为 `config.json`，将地址改成教师机的局域网 IP（例如 `ws://192.168.31.104:3000/ws/client`）；
- 也可以先启动 `EduGuard.Tray.exe`，再右键右下角小盾牌 →【⚙️ 配置管理员服务器 IP】直接填写；
- 如果目录里没有 `config.json`，托盘启动时还会尝试通过局域网 UDP 广播（端口 3001）自动发现教师端并自动写入 `config.json`，同一局域网内无需手工填 IP；
- 之后按下方“部署与使用流程”第二步把整个文件夹复制到学生机即可。

> 说明：`EduGuard.Server/data/store.json` 被 git 跟踪，作为开箱即用的初始数据（默认策略、默认账号）。教师端运行后修改策略或密码会写回该文件，`git status` 出现改动属于正常现象，请勿误提交个人密码。

---

## 🚀 部署与使用流程（只需 2 步）

### 第一步：教师端启动控制台
1. 双击运行根目录下的 [`start_server.bat`](./start_server.bat)；
2. 浏览器自动或手动打开：**`http://localhost:3000`**；
3. 顶部导航栏会自动显示当前教师机的局域网 IP（例如：`192.168.31.104:3000`）。

> 💡 也可从源码手动启动：
> ```powershell
> cd EduGuard.Server
> npm install        # 仅首次需要
> npm start
> ```

> 🛑 **停止控制台**：在服务运行的控制台窗口按 **Ctrl + C** 即可（窗口关闭即服务停止）。
> 若窗口已找不到或怀疑有残留进程，可双击根目录的 **`stop_server.bat`** 一键结束占用 3000 端口的进程，或手动执行：
> ```powershell
> Get-NetTCPConnection -LocalPort 3000 -State Listen | Select-Object -ExpandProperty OwningProcess -Unique | ForEach-Object { Stop-Process -Id $_ -Force }
> ```
> 停止后教师端控制台不可访问、学生端会显示离线（学生机本地策略保持不变），重新运行 `start_server.bat` 即可恢复。

---

### 第二步：学生机部署分发
将整个 **[`学生端分发包_云管托盘版`](./学生端分发包_云管托盘版)** 文件夹复制到学生机上：

1. **设置教师机 IP**：
   打开 `config.json`（新克隆的仓库请先把 `config.example.json` 复制为 `config.json`），填入教师机局域网 IP：
   ```json
   {
     "serverWsUrl": "ws://192.168.31.104:3000/ws/client"
   }
   ```
   *(或在学生机启动托盘后，右键小盾牌 -> 点击【⚙️ 配置管理员服务器 IP】直接输入)*。

2. **启动与开机自启**：
   - 双击 **`EduGuard.Tray.exe`** 即可启动（弹出 UAC 时点击“是”），启动后查看右下角系统托盘小盾牌图标；
   - 程序自带单实例保护：重复双击不会出现多个托盘图标；
   - 双击 **`添加开机自启.bat`** 即可让学生机开机自动后台连接教师端。

3. **彻底卸载与完全恢复电脑原样**：
   - **方式一（脚本一键卸载）**：双击运行分发包内的 **`彻底卸载学生端.bat`**，按提示输入 `Y` 确认，脚本将自动终止进程、删除开机自启、清空策略与缓存、恢复系统权限并刷新网络，100% 恢复原样；
   - **方式二（托盘界面卸载）**：右键右下角系统托盘小盾牌图标 -> 点击 **【🗑️ 卸载客户端】** -> 输入管理员密码 -> 确认后自动完成全量卸载与系统还原；
   - **清理程序文件**：完成上述任一步骤后，直接删除包含 `EduGuard.Tray.exe` 的文件夹即可。

---

## 🛠️ 从源码编译客户端（开发者指南）

> 仅在需要修改客户端源码时阅读本节。所有命令均在 **仓库根目录**（克隆下来的 EduGuard 文件夹）下、以 **PowerShell** 执行；必须使用 **Windows** 系统（客户端依赖 WinForms）。也可以直接双击根目录的 [`build_client.bat`](./build_client.bat) 一键完成下面的发布与拷贝。

### 1. 调试编译（日常开发）

```powershell
dotnet build EduGuard.sln -c Debug
dotnet run --project EduGuard.Client\EduGuard.Tray   # 调试运行托盘程序
```

### 2. 发布并更新学生端分发包

在 **仓库根目录** 下依次执行以下两条命令：

**第 1 步：发布自包含单文件 exe（原生库已内嵌，仅需分发这一个 exe）**

```powershell
dotnet publish EduGuard.Client/EduGuard.Tray/EduGuard.Tray.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish\standalone\EduGuardTray
```

**第 2 步：将 exe 拷贝到学生端分发包（覆盖旧文件）**

```powershell
Copy-Item "publish\standalone\EduGuardTray\EduGuard.Tray.exe" "学生端分发包_云管托盘版\" -Force
```

说明：
- 发布为**自包含单文件 exe**（约 70MB，启用压缩、免安装、内联完整 .NET 运行库），学生机**无需安装 .NET 运行时**；首次启动时会自解压原生库到 `%TEMP%\.net\...`，耗时数秒，若该临时目录被清理或被杀软拦截会导致启动失败；
- `IncludeNativeLibrariesForSelfExtract=true` 会把 WPF/WinForms 的原生依赖 dll（`wpfgfx_cor3.dll`、`D3DCompiler_47_cor3.dll` 等）一并嵌入 exe，运行时自动解包加载——**分发包中无需再保留这些 dll**；缺了该参数时这些 dll 会单独输出，必须与 exe 同目录一并分发；
- `EnableCompressionInSingleFile=true` 启用压缩，体积从约 154MB 降至约 70MB；代价是首次启动自解压稍慢；
- `.pdb` 为调试符号，不会发布进单文件，无需分发；
- 管理员密码由教师端统一管理并实时同步至学生端运行内存，学生端本地 `config.json` 仅保留 `serverWsUrl`，防学生窥探密码；
- 如需发布后台服务/测试工具（可选）：`dotnet publish EduGuard.Client\EduGuard.Service -c Release -r win-x64 --self-contained true -o publish\standalone\EduGuardService`。

### 3. 编译常见问题

| 现象 | 解决办法 |
|------|----------|
| `NETSDK1045: 指定的框架不支持` | 未安装 .NET 8 SDK，或 SDK 版本过低，请安装 [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) |
| 还原 NuGet 包超时 | 配置国内镜像：`dotnet nuget add source https://nuget.cdn.azure.cn/v3/index.json -n cn` |
| 拷贝时报文件被占用 | 先退出正在运行的 EduGuard.Tray.exe 托盘程序 |

---

## 🎮 教师端核心功能

- **实时状态监控**：学生机启动后，控制台自动显示学生机上线（🟢 绿点）。
- **一键全机房推流**：点击任意课程策略的 **【🚀 立即推送到全机房】**，全机房学生端 1 秒内同步生效并锁定 Edge，提示中显示收到学生端回执确认的真实送达台数。
- **一键全机房解控**：点击顶部红色的 **【🔓 一键解除全机房限制】**，全机房电脑 1 秒内恢复自由上网，同样带送达确认。
- **自定义白名单**：点击 **【➕ 新建白名单策略】** 可随意增删放行域名及安全加固项。

---

## ❓ 其他常见问题

- **端口 3000 被占用 / 之前的控制台没关**：双击根目录的 **`stop_server.bat`** 一键停止，或手动结束进程：
  ```powershell
  # 查找占用进程并结束（PowerShell）
  Get-NetTCPConnection -LocalPort 3000 -State Listen
  taskkill /PID <上一步查到的PID> /F
  ```
- **学生机托盘显示离线**：检查学生机 `config.json` 的 IP 是否为教师机当前局域网 IP；确认教师机防火墙已放行 3000 端口。
- **杀毒软件报毒 / 拦截**：单文件自包含 exe 体积较大，可能被误报，请在教师机/学生机杀毒软件中添加信任目录。

---

## 🤝 参与贡献

欢迎通过 [Bug 反馈](./.github/ISSUE_TEMPLATE/bug_report.yml)、[功能建议](./.github/ISSUE_TEMPLATE/feature_request.yml) 或 Pull Request 参与项目；提交 PR 前请按 [PR 模板](./.github/PULL_REQUEST_TEMPLATE.md) 完成自检，CI 会自动编译学生端并打包分发包。

## 📄 许可证

[MIT License](./LICENSE)

