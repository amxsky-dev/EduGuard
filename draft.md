## 代码审查报告（第七轮 · 终审核验）

> 审查模式：双层审查（子代理扫描 + 主代理终审）　　复核策略：分级复核
> **威胁模型**：使用者为**小学生**，技术能力有限，**不存在针对性攻击者**。安全与加密从简，**审查重点为稳定性与可恢复性**。
> **本轮排除项（按用户指定）**：`start_server.bat`、`stop_server.bat`，以及所有已从仓库删除的脚本（`build_client.bat`、分发包内 `启动学生端.bat`）。上述文件不做审查，其历史遗留项在本报告中标注为「排除」而非「未修复」。
> 审查范围：全量源码（排除上述文件）。脚本/分发区按回退条款由主代理直审

### 总体评价

**上一轮唯一的 Critical 已实质修复**：应急脚本新增 `reg query HKU` 遍历 `HKEY_USERS\S-1-5-21-*` 的跨账户清理（`一键恢复当前电脑上网.bat:64-81`），摆脱了"提权后 HKCU 归属错误"的困境——这是六轮以来最关键的一处改进。**本轮无 Critical 级发现。**

其余修复也大面积落地：`server.js` 的 30 秒 ping/pong + `terminate()` 探活经核对**时序正确、不会误杀健康连接**；`store.js` 与 `PolicyCache.cs` 的原子写实现正确；`Program.cs` 的互斥量等待、废弃锁恢复与异常落盘完整；`ProcessWatchdog.IsRunning` 已校验任务存活；`CloudSyncClient` 分片接收已落地；`ApplyPolicyDirectly` 已按 `ok` 分支。

但本轮也引入/暴露了两条新的 Major，且**"失败静默"已成为系统性问题**（横跨服务端落盘、客户端缓存、看门狗删除、前端操作四类）：

1. **看门狗新增的 `"Tor"` 三字符签名会误杀教学软件**——`Contains` 子串匹配会命中 `Monitor`/`Editor`/`Creator`/`Vector`/`History` 等常见产品描述。
2. **删除启动脚本后，标准账户学生无法启动客户端**——`app.manifest` 为 `requireAdministrator` 且已无提权启动脚本，双击 exe 需管理员凭据。

### 修复声明核验（`draft.md` 28 项对照）

| # | 声明 | 结论 | 证据（主代理亲自验证） |
|---|---|---|---|
| 1 | 应急脚本 `HKEY_USERS` 跨账户清理 | 🟡 **部分属实** | `一键恢复当前电脑上网.bat:64-81`，`for /f` + `^|` 转义 + `$` 锚定（可排除 `_Classes`）语法正确 ✅。**但** `reg query HKU` 只枚举**已加载** hive，已注销学生的 NTUSER.DAT 未挂载时清理不到，而脚本仍打印「所有学生账户策略已精确清空」（见 Major-5） |
| 2 | 互斥量 3 秒等待 + 废弃锁恢复 + 异常写日志 + try/catch | ✅ **属实** | `Program.cs:22` `WaitOne(3000, false)`；`:24-27` 捕获 `AbandonedMutexException` 后置 `hasHandle=true`（语义正确，异常时已取得所有权）；`:28-32` 创建/等待全包裹；`:41-51` 两个 handler 均写日志；`:60-67` finally 释放 |
| 3 | HKLM 受限且仍残留时置 `success=false` | 🟡 **部分属实** | `EdgePolicyManager.cs:186-193`：HKLM 清理异常时若 `CheckEnforcedInHive(HKLM)` 仍为 true 则 `success=false` ✅（标准用户下 `OpenSubKey(writable:true)` 对 HKLM 会抛异常，主场景已覆盖）。**残留**：`ClearKeyPolicies:212-233` 逐句 `catch {}` 吞异常，个别值删除失败不冒泡 |
| 4 | 密码原子落盘 + 脱机加载 | ✅ **属实** | `PolicyCache.cs:63-65` Guid 临时文件 + `File.Move(overwrite:true)`；`:70-82` `LoadAdminPassword`；`config.json` 已无密码字段 |
| 5 | `stop_server.bat` | ⛔ **排除** | 按用户要求不审查 |
| 6 | `AbortSignal.timeout` + `isPolling` 互斥 | 🟡 **部分属实** | 三个 GET 轮询已加超时（`:50,108,166`），`isPolling` 含 `finally` 释放 ✅。**但** 8 处操作类 POST 无超时：`:226`(下发)、`:243`(删除)、`:259`(解控)、`:357`(保存)、`:390`(广播)、`:411`(重启)、`:427`(关机)、`:472`(改密码) |
| 7 | `添加开机自启.bat` 提权检测 | ✅ **属实** | `:7-12` `net session` + `Start-Process -Verb RunAs`；`:19` 注册任务 |
| 8 | 分发包自包含单文件独立性 | ⏳ **无法静态核验** | exe 153MB 属自包含单文件，但 `publish\standalone\EduGuardTray` 仍产出 5 个原生 dll，连续五轮无实测结论（见待确认 1） |
| 9 | `store.js` 原子写 + 空策略保留 + 上限 | 🟡 **部分属实** | 原子写 `:143-145` ✅；空策略数组保留 `:113-115` ✅；日志上限 100 `:277-279` ✅。**但**设备 500 上限仅在存在离线设备时生效，全在线时不淘汰（`:219-232`） |
| 10 | 30 秒 ping/pong + terminate | ✅ **属实** | `server.js:34-45` 置 `isAlive=false` 后 `ping()`，次轮仍 false 则 `markDeviceOffline` + `terminate()`；`:61-63` pong 复位。与客户端 10 秒业务心跳、`store.js:253` 35 秒判定时序匹配，不会误杀健康连接 |
| 11 | 崩溃异常写入 `agent.log` | ✅ **属实** | `Program.cs:41-51` + `:70-81` |
| 12 | 看门狗签名扩充 + `IsRunning` 校验 | 🟡 **部分属实（引入新问题）** | `:43` 已校验 `_watchTask != null && !IsCompleted` ✅。**但**签名库新增的 `"Tor"` 等短串造成严重误杀（见 Major-1） |
| 13 | 应急脚本编码与漏删值 | 🟡 **部分属实** | 删除项齐全（3 子键 + 10 值 + System 限制，`:36-86`）✅。**但**脚本无 `chcp 65001`，本工具按 UTF-8 解码得到正常中文，若文件实为 UTF-8 无 BOM 则 GBK 控制台下提示文字仍乱码（功能不受影响） |
| 14 | 互斥量 try/catch | ✅ **属实** | `Program.cs:17-32` |
| 15 | 5MB 接收上限 | 🟡 **部分属实** | `CloudSyncClient.cs:184-191` 超限 `break` 并丢弃 ✅。**但** `break` 后未排空剩余分片，后续帧被当作新消息起始，JSON 持续解析失败 |
| 16 | `ApplyPolicyDirectly` 按 `ok` 分支 | ✅ **属实** | `TrayApplicationContext.cs:249-264` |
| 17 | 心跳不重复广播 | ✅ **属实** | `server.js:94-96` heartbeat 分支仅 `upsertDevice`，无 send |
| 18 | `start_server.bat` | ⛔ **排除** | 按用户要求不审查 |
| 19 | Worker 补齐广播/密码订阅 | ✅ **属实** | `Worker.cs:146-155`（服务无 UI，广播仅写日志） |
| 20 | `express.json` limit + 请求体校验 | 🟡 **部分属实** | `server.js:13` limit ✅；null/空 body 返回 400 而非 500 ✅。**残留**：`:149-151` 接受 `urlAllowlist: []`；`:157-166` DELETE 不校验 id 存在性仍返回 `success:true` |
| 21 | UDP 异常已捕获 | ✅ 属实（复核项） | `discovery.js:16-18,32-34`，单播异常不崩溃 |
| 22 | 徽标与呼吸灯 | 🟡 **部分属实** | `:96-101` 失败切红底并 `pulseDot.style.display='none'` ✅。**但**离线时在线数/设备卡片保留旧值；`index.html:26` 徽标文本仍硬编码 |
| 23 | `PolicyCache` 原子写 | ✅ **属实** | `:32-34` Guid 临时文件 + `File.Move(overwrite:true)` |
| 24 | `取消开机自启.bat` 纯 cmd | ✅ **属实** | `:19` `schtasks /delete /tn "EduGuard_AutoStart" /f` |
| 25 | `trace2.log` 清理 | ✅ **属实** | 根目录已无该文件 |
| 26 | 安全项豁免 | ✅ 接受 | 威胁模型下从简，不重复计入 |
| 27 | 双份脚本同步 | ✅ **属实** | 根目录与分发包均为 5881 字节 |
| 28 | 策略 ID 去碰撞 | 🟡 **部分属实** | `store.js:192` 为 `"pol_" + Date.now() + "_" + Math.random().toString(36).substring(2,6)`，随机段被**截断为 1~4 字符**（与声明的"完整 toString(36)"不符；毫秒戳已基本够用） |

> 统计：属实 13 项、部分属实 11 项、排除 2 项、无法静态核验 1 项、接受豁免 1 项。**无"不属实"项**——这是六轮以来首次。

### 问题列表

| 编号 | 严重度 | 位置 | 问题描述 | 规范依据 |
|------|--------|------|----------|----------|
| 1 | 🟠 Major | `ProcessWatchdog.cs:21-23,200-216` | 签名库含 `"Tor"`/`"Opera"`/`"Chrome"` 等短串且为无边界 `Contains` 匹配：`Tor` 会命中 `Monitor`/`Editor`/`Creator`/`Vector`/`Director`/`History` 等常见产品描述，误杀教学与投屏软件 | 稳定性 · 误杀风险 |
| 2 | 🟠 Major | `EduGuard.Tray\app.manifest:7`；分发包已无启动脚本 | `requireAdministrator` + 无提权启动脚本：标准账户学生双击 `EduGuard.Tray.exe` 需输入管理员凭据，否则程序完全无法启动；与声明"直接双击即可稳定启动"不符 | 可部署性 · 启动方式 |
| 3 | 🟠 Major | `store.js:147-150`；`server.js:182` 等 5 处调用 | `saveData()` 失败仅 `console.error` 并返回 `false`，全部调用方忽略返回值，教师端照常提示"保存成功/已下发"，重启后配置静默丢失 | 可恢复性 · 静默失败 |
| 4 | 🟠 Major | `store.js:108-129,143-145` | `store.json` 损坏时静默回退默认策略（`isGlobalEnforced` 可能为 true），且后续任意一次 `saveData()` 会用默认值覆盖损坏文件，无 `.bak` 备份、无告警，原策略不可恢复 | 可恢复性 · 持久化 |
| 5 | 🟠 Major | `一键恢复当前电脑上网.bat:64-81,93-94` | `reg query HKU` 只枚举已加载 hive：已注销学生的 NTUSER.DAT 未挂载时残留清除不到，脚本仍打印「所有学生账户策略已精确清空」 | 可恢复性 · 解控完整性 |
| 6 | 🟡 Minor | `store.js:219-232` | 设备 500 上限仅在存在离线设备时生效，全部在线时 `oldestKey` 恒为 null，退化为无上限 | 资源与性能 |
| 7 | 🟡 Minor | `EdgePolicyManager.cs:210-233` | `ClearKeyPolicies` 每个删除独立 `catch {}`，个别值删除失败不冒泡，`ClearPolicy` 仍返回 `true` | 可恢复性 · 静默失败 |
| 8 | 🟡 Minor | `app.js:226,243,259,357,390,411,427,472` | 8 处操作类 POST 无 `AbortSignal.timeout`：服务端卡死时 Promise 永不 settle，点击后既无 Toast 也无错误 | 稳定性 · 故障可见性 |
| 9 | 🟡 Minor | `server.js:149-151`；`store.js:174-178` | 服务端接受 `urlAllowlist: []`；`normalizeUrlFilter` 也可能把正常输入滤成空数组 → 可保存 0 白名单策略，下发后学生机全断网 | 正确性 · 输入校验 |
| 10 | 🟡 Minor | `server.js:157-166` | DELETE 不校验策略是否存在：删不存在的 id 仍返回 `success:true` 并写入"删除了策略 ID"审计日志 | 正确性 · 审计准确性 |
| 11 | 🟡 Minor | `CloudSyncClient.cs:184-196` | 接收超限 `break` 后未排空剩余分片，后续帧被当作新消息起始，JSON 持续解析失败直到边界重同步 | 正确性 · 边界处理 |
| 12 | 🟡 Minor | `CloudSyncClient.cs:49-66` | `Stop()` 只 Cancel + `Wait(1000)`，接收/心跳任务从不 await，`Start()` 亦不等待旧任务退出 | 稳定性 · 生命周期 |
| 13 | 🟡 Minor | `ProcessWatchdog.cs:159,182-196`；`TrayApplicationContext.cs:91` | 800ms 全进程枚举并对非 Windows 目录进程读 `MainModule`/`FileVersionInfo`，低配机持续 CPU/磁盘开销 | 资源与性能 |
| 14 | 🟡 Minor | `Program.cs:28-32,74-80`；`PolicyCache.cs:10-14,36,67`；`TrayApplicationContext.cs:34,559-567` | 三处持久化均在失败时空 catch：崩溃日志、`policy_cache.json`、密码写入 `C:\ProgramData\EduGuard`，标准权限下静默失败；`config.json` 写在程序目录，位于受保护位置时教师改的 IP 重启即回退 | 可恢复性 · 静默失败 |
| 15 | 🟡 Minor | `EdgePolicyManager.cs:281-294` | 自愈判定仍只看 `URLBlocklist[1]=="*"` 且双 hive 取 OR，白名单/加固项被改不触发 | 正确性 · 自愈完整性 |
| 16 | 🟡 Minor | `TrayApplicationContext.cs:565-573` | `agent.log` 无大小/时间轮转，多来源并发 `AppendAllText` 冲突时被吞 | 资源与性能 |
| 17 | 🟡 Minor | `PolicyCache.cs:101`；`store.js:22-33,50-58,75-82`；`UrlFilterNormalizer.cs:32-35` | 离线兜底与默认策略仍含 `qq.com`/`alicdn.com`/`bdstatic.com` 等宽域；裸 `*` 仍被保留为放行项 | 白名单匹配 |
| 18 | 🟡 Minor | `一键恢复当前电脑上网.bat:2`；`app.js:92-102`；`index.html:26` | 应急脚本无 `chcp 65001`；离线时在线数/设备卡片保留旧值；徽标文本仍硬编码 | 易用性 · 一致性 |
| 19 | 🟡 Minor | `server.js:74-93`；`discovery.js:48-50`；`app.js:50` | register 分支三个 `ws.send()` 未校验 `readyState`；UDP 发送回调空分支吞错；`AbortSignal.timeout` 在 Edge 103 以下抛 TypeError 被吞，控制台永久显示假离线红标 | 稳定性 · 兼容性 |
| 20 | 🟡 Minor | `server.js:10,12,34`；`store.js:102` | *(安全项留档)* WebSocket/REST 无鉴权、`cors()` 全开放、管理员密码默认 `admin` 且明文传输 | 安全 · 从简 |
| 21 | 🔵 Nit | `ProcessWatchdog.cs:106-118,132`；`:151-167` | `Stop()` 立即 `Dispose()` CTS，`Task.Delay` 抛 `ObjectDisposedException` 不被 `OperationCanceledException` 捕获致任务静默故障；`SessionId` 获取失败即关闭会话过滤 | 稳定性 · 生命周期 |
| 22 | 🔵 Nit | `一键恢复当前电脑上网.bat`；`store.js:192` | 根目录与分发包两份同名脚本需同步维护；策略 ID 随机段被截断为 1~4 字符 | 可维护性 |

### 详细问题说明

#### 🟠 Major-1: 看门狗签名含 `"Tor"` 等短串，误杀面过大

- **位置**：`EduGuard.Client\EduGuard.Core\Security\ProcessWatchdog.cs:19-24`（签名库）；`:198-216`（匹配与查杀）
- **代码片段**：
  ```csharp
  19:  private static readonly string[] BannedSignatures = new[]
  20:  {
  21:      "Google Chrome", "Chrome", "Mozilla Firefox", "Firefox", "Opera", "Brave",
  22:      "360极速浏览器", "360安全浏览器", "360se", "360chrome", "搜狗", "Sogou", "QQ浏览器", "QQBrowser",
  23:      "2345", "Tor Browser", "Tor", "Steam", "WeGame", "Epic Games", "EpicGames"
  24:  };
  ...
  198:  foreach (var sig in BannedSignatures)
  199:  {
  200:      if (fileDesc.Contains(sig, StringComparison.OrdinalIgnoreCase) ||
  201:          prodName.Contains(sig, StringComparison.OrdinalIgnoreCase) ||
  202:          origName.Contains(sig, StringComparison.OrdinalIgnoreCase))
  203:      { isBanned = true; break; }
  ...
  216:  proc.Kill();      // 无宽限、无二次确认、无路径白名单
  ```
- **风险分析（根因与影响面）**：本轮为修复"签名漏检"扩充了签名库，但匹配方式仍是**无边界子串** `Contains`（忽略大小写），且引入了 `"Tor"` 这个仅 3 字符的条目。它作为子串会命中几乎所有含 `tor` 的产品描述：`Monitor`、`Editor`、`Creator`、`Vector`、`Director`、`Sector`、`Factor`、`History`、`Author`、`Torrent`……而教学场景中，投屏工具、电子教室、课件编辑器、录屏软件、显卡控制面板的 `FileDescription`/`ProductName` 大量包含这些词。唯一排除条件是"位于 Windows 目录"（`:186-192`），`Program Files` 下的第三方教学软件一律在射程内。命中即无条件 `Kill()`，无宽限期、无干运行、无路径白名单。后果是课堂进行中教学软件被静默终止，且气泡提示会暴露被杀进程名。同为短串的 `"Opera"`（命中 `Operational`/`Cooperation`）风险次之，`"Chrome"` 命中面较可控。

#### 🟠 Major-2: 删除启动脚本后，标准账户学生无法启动客户端

- **位置**：`EduGuard.Client\EduGuard.Tray\app.manifest:7`；分发包内 `启动学生端.bat` 已删除
- **代码片段**：
  ```xml
  7:  <requestedExecutionLevel level="requireAdministrator" uiAccess="false" />
  ```
  ```
  分发包当前内容：EduGuard.Tray.exe / config.json / 一键恢复当前电脑上网.bat / 添加开机自启.bat / 取消开机自启.bat
  （无启动脚本）
  ```
- **风险分析（根因与影响面）**：`requireAdministrator` 使 exe 启动时必然触发 UAC。若学生为**本地管理员**，这是"同意"提示，双击可用；若学生为**标准账户**，UAC 会要求输入管理员凭据，学生无法提供 → **程序完全无法启动**。而被删除的 `启动学生端.bat` 原本承担了提权引导（旧版使用 `-Verb RunAs`）。当前声明「学生与教师直接双击 `EduGuard.Tray.exe` 单文件即可稳定启动」在标准账户下不成立。
- **连带影响**：标准账户下托盘若不运行，则进程看门狗不工作、3 秒自愈不工作、教师端显示离线；若该机此前已被锁定，注册表残留需依赖应急脚本清除（该脚本可覆盖已登录账户 hive，见 Major-5）。

#### 🟠 Major-5: 应急脚本只清理已加载的用户配置单元

- **位置**：`一键恢复当前电脑上网.bat:64-81`；声明文案 `:93-94`
- **代码片段**：
  ```bat
  64: echo [5/6] 正在跨账户清理所有已登录学生用户的策略与系统限制 (HKEY_USERS)...
  65: for /f "tokens=*" %%u in ('reg query HKU ^| findstr /r /c:"HKEY_USERS\\S-1-5-21-[0-9\-]*$"') do (
  66:     reg delete "%%u\SOFTWARE\Policies\Microsoft\Edge\URLBlocklist" /f >nul 2>&1
  ...
  93: echo   [OK] 本机网络与 Edge 浏览器限制已完全解除！
  94: echo   [OK] 所有学生账户策略已精确清空，可正常自由访问互联网。
  ```
- **风险分析（根因与影响面）**：`reg query HKU` 只能枚举**当前已加载**的用户配置单元。机房通常是多班级共用同一台机器，若受影响的学生已注销，其 `NTUSER.DAT` 未挂载，该账户 `HKCU` 下的 `URLBlocklist=*` 不会被清理，而脚本照常打印「所有学生账户策略已精确清空」。该学生下次登录时仍被全网阻断。**缓解因素**：托盘启动时若缓存为停用态会调用 `ClearPolicyDirectly` 清理（上一轮已修），因此只要托盘能启动即可自愈——而这又依赖 Major-2 的启动前提。两者叠加构成"标准账户 + 已注销 + 托盘未启动"的残留路径。

### 待确认项

1. **【连续五轮未决 · 最高优先级】分发包 exe 自足性**：`publish\standalone\EduGuardTray` 仍产出 `D3DCompiler_47_cor3.dll`、`PenImc_cor3.dll`、`PresentationNative_cor3.dll`、`vcruntime140_cor3.dll`、`wpfgfx_cor3.dll` 五个原生 dll，而分发包只有 exe。README 已删除"dll 必须同目录分发"的描述（倾向"exe 自足"），但**从未实测**。请在干净学生机上直接运行 `EduGuard.Tray.exe` 确认——这是唯一可能造成全机房级故障的未决项。
2. **机房账号权限模型（连续两轮未答）**：学生机是本地管理员还是标准账户？这同时决定 Major-2（能否双击启动）与 Major-5（残留是否需人工处理）的实际影响，也是判断能否部署的前提。
3. **`AbortSignal.timeout` 的目标浏览器版本**：教师机 Edge/Chrome 若低于 103，该 API 抛 TypeError 被 `catch` 吞掉，控制台将**永久显示红标"服务连接中断"**（假离线）。请确认教师机浏览器版本。
4. **`store.json` 损坏恢复策略**（关联 Major-4）：当前损坏即静默回退默认且被覆盖。建议实测一次"写入中途强杀"场景，确认教师自定义策略是否真的不可恢复。
5. **看门狗误杀实测**（关联 Major-1）：在装有一款含 `Monitor`/`Editor` 字样的教学或投屏软件的机器上启用策略，确认是否被误杀。这是本轮最可能在课堂上立刻暴露的问题。
6. **服务版是否实际部署**：若部署，`Worker.cs:146-149` 的广播仅写日志（服务无 UI，学生看不到通知），且 `StopAsync` 无条件解控（fail-open），需确认可接受。
