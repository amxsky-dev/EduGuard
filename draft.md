## 代码审查报告

> 审查模式：双层审查（子代理扫描 + 主代理终审）　　复核策略：分级复核
> **威胁模型**：使用者为**小学生**，技术能力有限，不存在针对性攻击者。明文存储/传输、无鉴权、CORS 开放等**均不记为问题**；审查重心为**稳定性**（服务不崩、状态准确、界面不卡）与**可恢复性**（学生电脑绝不能被永久锁死，教师端操作结果必须真实可信）。
> **审查输入**：`git status` 显示 17 个文件存在未提交变更，首次同时覆盖 Server 区与 Client 区（`main` 与 `origin/main` 同步，仍为 4 个提交）。上一轮 9 项 Major 中 5 项已实质修复。
> **范围说明**：`.bat` 文件本轮**未发生任何改动**（分发包内 4 个 bat 时间戳均为 8/31 14:25:55），沿用上一轮的排除约定；由此产生的审查覆盖缺口见文末待确认项第 1 条。

### 总体评价

**跨五轮的未决风险已闭环**：`EduGuard.Tray.csproj` 补齐 `PublishSingleFile`/`SelfContained`/`RuntimeIdentifier`/`IncludeNativeLibrariesForSelfExtract`，publish 不再产出原生 dll，分发包 exe（71MB，启用压缩）与 publish 产物一致——按 README 自述规则，分发包自此完整。落盘时序、payload 校验、广播漏发窗口、白名单为空的状态判定、看门狗启动加锁等也已修复。

但本轮新增两条 Major 级路径：**策略达 50 条后新建的策略被静默丢弃且仍返回成功**（数据丢失），以及**未提权卸载时 `net stop` 失败被吞、服务版持续回写导致锁死**。此外看门狗误杀教学软件、服务初始化异常后仍自愈、送达数无 ack 三项未修复。整体建议：处理新增的两条 Major 后再投入课堂。

### 上一轮 Major 修复核实

| # | 上一轮 Major | 结论 | 证据 |
|---|-------------|------|------|
| 1 | 落盘失败先改内存、控制台谎报管控状态 | ✅ **已修复** | `server.js:298-310`（push）、`:323-333`（clear）：保存前一状态 → 改内存 → `saveData()` → 失败则**回滚内存**并 500「操作已取消」；广播仅在写盘成功后执行（`:312`、`:335`）。日志文案改为"已向 N 台在线学生机发送推送" |
| 2 | 设备键取客户端自报机器名导致漏发解控 | 🟡 **部分修复** | 广播已改为遍历 `wss.clients` 直达所有 socket（`server.js:40`），**漏发解控问题已消除** ✅；但设备键仍取客户端自报值（`store.js:339-342`；`CloudSyncClient.cs:125,153`），控制台计数仍失真（见 Major-6） |
| 3 | deliveredCount 无 ack 支撑 | ❌ **未修复** | `server.js:43-44` 仍只是 `ws.send()` 入队成功即 `count++`；全仓无 ack 实现（仅 `PolicyModels.cs:86` 注释保留 `policy_ack`） |
| 4 | 分发包缺少原生 dll | ✅ **已修复** | `EduGuard.Tray.csproj:11-18` 新增 `PublishSingleFile`/`SelfContained`/`RuntimeIdentifier=win-x64`/`IncludeNativeLibrariesForSelfExtract`/`EnableCompressionInSingleFile`；`publish\standalone\EduGuardTray` 现仅含 exe + 2 个 pdb，无原生 dll；分发包 exe（71628412 B @ 18:05:42）与 publish 一致 |
| 5 | HKLM 清理失败不可见且无重试 | 🟡 **部分修复** | `EdgePolicyManager.cs:196-203` 已如实置 `success=false` ✅；但卸载路径 `TrayApplicationContext.cs:594` 仍丢弃返回值、`:661-667` 无条件提示成功，且无周期重试（见 Major-2） |
| 6 | 看门狗误杀 Chromium 内核教学软件 | ❌ **未修复** | `ProcessWatchdog.cs:24-30` 签名未变，`Chrome`/`Chromium`/`Firefox`/`WeGame` 均 ≥6 未被 `MinSignatureLength` 拦下；`:224-236` 仍为无边界 `Contains`；`SystemSafeProcesses:33-42` 未补充任何教学/投屏/会议进程 |
| 7 | 白名单为空时状态判定与实际相反 | ✅ **已修复** | `EdgePolicyManager.cs:317-329` 的 `IsPolicyEnforced()` 恢复为只看 `URLBlocklist`，空白名单的阻断态在 UI 如实显示"课堂管控中"（`TrayApplicationContext.cs:360-376`），心跳亦如实上报 |
| 8 | 彻底卸载不停止服务版 | 🟡 **部分修复** | 已加 `net stop`/`sc stop`/`sc delete`（`TrayApplicationContext.cs:583-589`），但**未校验退出码**、未提权时静默失败（见 Major-2） |
| 9 | 服务初始化异常后仍持续自愈 | ❌ **未修复** | `Worker.cs:157-162` 捕获异常后照常进入 `:165` 的自愈 while，`_cloudClient` 为 null 时永不重建（见 Major-4） |
| 10 | `data/store.json` 被 git 跟踪 | 🟡 **部分修复** | `.gitignore:95,96,99` 已忽略 `*.corrupt*`/`*.bak`/`*.tmp`；但**仍无 `data/` 条目**，`EduGuard.Server/data/store.json`（含明文 adminPassword）仍受版本控制 |

### 脚本与分发一致性

| 检查项 | 结果 |
|--------|------|
| 应急恢复脚本可独立运行且与客户端锁定逻辑匹配 | ⛔ **沿用排除约定，未审查**。分发包 4 个 `.bat` 本轮时间戳未变（均 14:25:55），无新增改动 |
| 脚本路径与 README 一致 | ⚠️ **未通过**。`README.md:78-82` 仍描述"教师机局域网 IP"及示例 `ws://192.168.31.104:3000/ws/client`，分发包 `config.json` 实际为 `ws://101.37.174.248:3000/ws/client`（公网 IP）；`README.md:116,126` 仍写"约 154MB"，与实际 71MB 不符 |
| 编译失败有错误处理，不会误拷贝 | ⚠️ **无法评估**。`build_client.bat` 已删除，用户要求不审查 `.bat` |
| config.json 格式与服务端路由匹配 | **通过**。`ws://<IP>:3000/ws/client` 与 `server.js` 的 `path: '/ws/client'` 一致；仅含 `serverWsUrl`、无密码字段 |
| 分发包内无过期产物残留 | **通过**。publish 不再产出原生 dll，分发包 6 个文件（exe + config.json + 4 bat）与最新构建产物对应 |

### 问题列表

| 编号 | 严重度 | 位置 | 问题描述 | 规范依据 |
|------|--------|------|----------|----------|
| 1 | 🟠 Major | `EduGuard.Server/src/store.js:322-327` | 策略达 50 条后新建的策略被 `slice(0,50)` 丢弃，却仍把已丢弃对象返回前端并记"创建成功" | 清单 A · 数据丢失 |
| 2 | 🟠 Major | `TrayApplicationContext.cs:580-594,661-675`；`Worker.cs:165-177` | 未提权卸载时 `net stop`/`sc delete` 失败被静默吞掉，服务内存中策略仍生效并每 5 秒回写，托盘却提示已完全恢复 | 清单 B · 可恢复性 |
| 3 | 🟠 Major | `Worker.cs:165-192`；对照 `TrayApplicationContext.cs:339-343` | 服务自愈循环只有 apply 分支，缺"策略停用但注册表仍阻断 → 清理残留"分支，服务版永不清除残留 | 清单 B · 自愈完整性 |
| 4 | 🟠 Major | `Worker.cs:157-165` | 初始化异常仅记录日志后照常进入自愈循环，策略已生效但云端指令再也收不到，服务不重启即永久锁死 | 清单 B · 服务生命周期 |
| 6 | 🟠 Major | `server.js:40-49`；`store.js:339-342`；`CloudSyncClient.cs:125,153` | 送达数无 ack 支撑仍被当作"送达"上报；设备键仍取客户端自报机器名，控制台在线台数长期少算、同键两台机状态互相干扰 | 清单 A · 状态准确 |
| 7 | 🟡 Minor | `server.js:273-280` | 删除生效中的策略时先 `broadcast(policy_clear)` 后 `saveData()`，与本轮确立的"先落盘后广播"约定相反；落盘失败返回 500 时学生机已被解控 | 清单 A · 操作原子性 |
| 8 | 🟡 Minor | `server.js:388-395` | 改密落盘失败时先 `return 500`，文案却称"密码已同步至在线学生机"，而 broadcast 在 return 之后根本未执行 | 清单 A · 提示准确性 |
| 9 | 🟡 Minor | `server.js:14-20,173` | `activeTokens` 仅在 logout 时移除，无过期时间与数量上限；反复登录持续累积，进程重启后已登录控制台会突然跳回登录页 | 清单 A · 状态管理 |
| 10 | 🟡 Minor | `store.js:342,354` | 客户端未提供 `machineId/hostname` 时每次心跳都生成新的随机键，同一台机器每 10 秒产生一条幽灵记录，最终挤掉真实在线设备 | 清单 A · 设备状态一致性 |
| 11 | 🟡 Minor | `store.js:367-376` | 设备超 500 且无离线设备可淘汰时，仍删除**在线**设备记录且其 socket 未 `terminate`，该机永久脱离管控 | 清单 A · 设备淘汰 |
| 12 | 🟡 Minor | `server.js:415-421` | `uncaughtException`/`unhandledRejection` 只记录不退出，进程带病存活 | 清单 A · 服务稳定 |
| 13 | 🟡 Minor | `server.js:200`；`public/app.js:664-666` | 密码未变化时服务端不广播，前端 toast 无条件声称"已同步至全机房学生端" | 清单 A · 提示准确性 |
| 14 | 🟡 Minor | `ProcessWatchdog.cs:22,28` | `"QQ浏览器"` 长度为 5，小于 `MinSignatureLength=6`，被无条件 `continue` 跳过且无任何日志，该签名静默失效 | 清单 B · 黑名单完整性 |
| 15 | 🟡 Minor | `TrayApplicationContext.cs:362-365,445-448` | 注册表白名单读取为空时回退为 `_activePolicy.UrlAllowlist`，注册表写入失败（实际全网阻断）时仍显示"已放行 N 个网址" | 清单 B · 状态显示 |
| 16 | 🟡 Minor | `EduGuard.Tray.csproj:14-18`；`README.md:106,116,126` | csproj 写死 `RuntimeIdentifier=win-x64` + `SelfContained`，`dotnet build`/`dotnet run` 亦受影响、体积巨大且无法用于 ARM/x86；`EnableCompressionInSingleFile` 未写入 README，且未说明单文件自解压到 `%TEMP%\.net\...` 的首次启动开销与依赖 | 清单 B · 构建配置 |
| 17 | 🟡 Minor | `CloudSyncClient.cs:165-169` | 心跳循环通用异常仍 `catch { break; }` 静默终止，单次发送异常即结束本次连接的全部心跳且不记录原因 | 清单 B · 连接保活 |
| 18 | 🟡 Minor | `CloudSyncClient.cs:112` | 重连仍固定 `Task.Delay(2500)`，无退避、无抖动 | 清单 B · 重连策略 |
| 19 | 🟡 Minor | `CloudSyncClient.cs:14,75,106-107,270-277` | `_ws` 字段无 volatile/锁，接收循环置 null 与 `Stop()` 关闭、`SendMessageAsync` 判空后解引用存在竞态 | 清单 B · 线程安全 |
| 20 | 🟡 Minor | `Program.cs:70-81`；`TrayApplicationContext.cs:742-755` | 同一 `agent.log` 两套写入：`Tray.Log` 有 `LogLock` + 轮转，`Program.LogException` 无锁、无轮转、无上限，并发 IOException 被吞导致崩溃日志丢失 | 清单 C · 日志 |
| 21 | 🟡 Minor | `TrayApplicationContext.cs:641` | 卸载时 `Directory.Delete(programDataDir, recursive: true)` 仍连 `agent.log` 一并删除，事后无法排查 | 清单 B · 可观测性 |
| 22 | 🟡 Minor | `TrayApplicationContext.cs:333,339,360-361` | `RefreshUI` 每 3 秒在 UI 线程执行 4~6 次注册表打开 + 白名单全量遍历 | 清单 C · 轮询开销 |
| 23 | 🟡 Minor | `public/app.js:306`；`public/style.css:533-536` | 日志区每 3 秒整体重建 `innerHTML`，虽有 `max-height` 产生内滚，滚动位置仍被重置 | 清单 A · 交互 |
| 24 | 🟡 Minor | `store.js:142` | `else if (json.adminPassword)` 为真值判断，空串密码被静默忽略 | 清单 A · 边界 |
| 25 | 🔵 Nit | `TrayApplicationContext.cs:38,227-231` | `static _currentBanner` 在 `Close()+Dispose()` 后仍持有已释放实例引用（被 try/catch 吞掉，实际无害） | 清单 B · 资源释放 |

### 详细问题说明

#### 🟠 Major-1: 策略达 50 条后新建的策略被静默丢弃，仍返回成功

- **位置**：`EduGuard.Server\src\store.js:322-327`
- **代码片段**：
  ```javascript
  322:      this.policies.push(policy);
  323:      // 限制策略数量上限，防止无限膨胀
  324:      if (this.policies.length > 50) {
  325:        this.policies = this.policies.slice(0, 50);
  326:      }
  327:      result = policy;          // 返回的仍是那个已被 slice 丢弃的对象
  ...
  329:    this.saveData();
  330:    return result;
  ```
- **风险分析（根因与影响面）**：`slice(0, 50)` 保留的是数组**前 50 条**（最早创建的），而刚 `push` 进来的第 51 条位于末尾，正是被截掉的那一条。函数随后仍把该对象作为 `result` 返回，`server.js` 因此向前端返回成功、写入"修改/创建了策略"审计日志，并把策略对象回显到列表。教师看到的即时反馈是"保存成功"，刷新后该策略却已消失——策略内容（白名单条目）被静默丢弃且无法找回。此外上限只在新增分支生效，`loadData()` 不裁剪，磁盘上已存在的超过 50 条会原样加载，使上限语义在重启后失效。

#### 🟠 Major-2: 未提权卸载时服务停止失败被吞，服务持续回写导致锁死

- **位置**：`EduGuard.Client\EduGuard.Tray\TrayApplicationContext.cs:580-594`（停止服务）、`:661-675`（提示与退出）；`Worker.cs:165-177`（服务自愈）
- **代码片段**：
  ```csharp
  // 卸载时停止服务
  581:  try
  582:  {
  583:      Process.Start(new ProcessStartInfo
  584:      {
  585:          FileName = "cmd.exe",
  586:          Arguments = "/c net stop EduGuardService & sc stop EduGuardService & sc config EduGuardService start= disabled & sc delete EduGuardService",
  ...
  589:      })?.WaitForExit(3000);
  590:  }
  591:  catch { }        // ← 未校验退出码，未提权时 net stop 返回"系统错误 5"被静默吞掉
  592:
  594:  EdgePolicyManager.ClearPolicy(out _);   // ← 返回值被丢弃
  ```
  ```csharp
  // 服务侧自愈循环
  169:  if (_currentPolicy != null && _currentPolicy.IsActive && _currentPolicy.UrlAllowlist != null && _currentPolicy.UrlAllowlist.Count > 0)
  172:      if (!isEnforced)
  175:          EdgePolicyManager.ApplyPolicy(_currentPolicy, out _);   // 每 5 秒重写阻断
  ```
- **风险分析（根因与影响面）**：托盘 manifest 为 `highestAvailable`，学生为标准账户时以普通权限运行，`net stop`/`sc delete` 必然因权限不足失败（系统错误 5），异常被空 `catch` 吞掉且**不校验退出码**。随后 `ClearPolicy` 的返回值被丢弃，托盘照常提示"已完全恢复"并 `Application.Exit()` 退出。此时服务进程仍在运行、内存中 `_currentPolicy` 仍为激活态，5 秒后自愈循环检测到注册表被清除，立即重新写入 `URLBlocklist=*`。结果：托盘已退出、无人自愈、注册表持续被服务重写——学生机被锁死，且本机已无托盘级恢复入口，只剩教师端下发 `policy_clear` 一条路；若教师端不可达则无解。触发前提为「服务版已部署 + 托盘未提权」。

#### 🟠 Major-3: 服务自愈循环缺"停用→清残留"分支

- **位置**：`EduGuard.Client\EduGuard.Service\Worker.cs:165-192`；对照 `TrayApplicationContext.cs:339-343`
- **代码片段**：
  ```csharp
  165:  while (!stoppingToken.IsCancellationRequested)
  166:  {
  167:      try
  168:      {
  169:          if (_currentPolicy != null && _currentPolicy.IsActive && _currentPolicy.UrlAllowlist != null && _currentPolicy.UrlAllowlist.Count > 0)
  170:          {
  171:              bool isEnforced = EdgePolicyManager.IsPolicyEnforced();
  172:              if (!isEnforced)
  175:                  EdgePolicyManager.ApplyPolicy(_currentPolicy, out _);
  176:          }
  177:      }                      // ← 无 else：策略停用但注册表仍阻断时不清理
  ```
- **风险分析（根因与影响面）**：托盘侧已实现"策略停用但注册表处于阻断态 → 调用 `ClearPolicy` 清理残留"（`TrayApplicationContext.cs:339-343`），服务版缺失对称分支。服务启动时虽有一次清理（`Worker.cs:55`），但仅在该次执行；若启动时清理失败（HKLM 权限不足），或运行期间策略由激活转为停用而注册表未被成功清除，服务此后只会在策略激活时反复重写阻断，**永远不会主动清除残留**。该机将持续处于阻断态，与教师端显示的"自由上网模式"相反。

### 待确认项

1. **【审查覆盖缺口】`.bat` 文件本轮未改动，沿用排除约定**，清单 B 中"应急恢复通道必须能独立运行、注册表路径与客户端锁定逻辑匹配"这一项**连续两轮无法验证**。分发包 `一键恢复当前电脑上网.bat`(6564 B) 与 `彻底卸载学生端.bat`(8266 B) 需在非教学机上单独确认其清理范围是否覆盖 `EdgePolicyManager` 写入的 3 个子键 + 10 个值。
2. **分发包 exe 实跑验证**（Major-4 已按 README 规则闭环，但尚无运行实证）：本轮启用 `EnableCompressionInSingleFile`，exe 由 153MB 压缩至 71MB，首次启动需自解压到 `%TEMP%\.net\...`。请在干净学生机上确认启动耗时可接受，并检查 TEMP 被清理或杀软拦截时是否会启动失败——若失败，已生效的阻断策略将失去本地恢复入口。
3. **`config.json` 使用公网 IP 的部署形态**：当前为 `ws://101.37.174.248:3000/ws/client`，与 README 的局域网描述不一致。需确认这是有意的云端集中部署还是配置残留；后者会导致局域网内学生端全部离线、无任何管控。
4. **机房计算机名是否唯一**（关联 Major-6）：广播已改为直达所有 socket，漏发解控风险已消除；若命名唯一，剩余的计数失真问题可降级处理。
5. **Windows 服务版是否实际部署**（关联 Major-2/3/4）：未部署时这三项不会触发；若部署，未提权卸载后的锁死链需优先处理。
6. **看门狗误杀实测**（关联 Major-5）：抽查机房实际教学软件的版本信息是否含 `Chrome`/`Chromium`/`Firefox` 子串，以确认误杀是否真实发生。
7. **`data/store.json` 是否应移出版本控制**（关联上一轮 Major-10）：`.gitignore` 仍无 `data/` 条目，该文件含明文 adminPassword 且会被提交。
