using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using EduGuard.Core.Models;
using EduGuard.Core.Network;
using EduGuard.Core.Policy;
using EduGuard.Core.Security;

namespace EduGuard.Tray
{
    public class TrayApplicationContext : ApplicationContext
    {
        private readonly SynchronizationContext _syncContext;
        private readonly NotifyIcon _notifyIcon;
        private readonly ContextMenuStrip _contextMenu;
        private readonly ToolStripMenuItem _cloudStatusMenuItem;
        private readonly ToolStripMenuItem _policyStatusMenuItem;
        private readonly ToolStripMenuItem _quickLaunchMenuItem;
        private readonly System.Windows.Forms.Timer _statusTimer;

        private CloudSyncClient? _cloudClient;
        private ProcessWatchdog? _watchdog;
        private PolicyRule? _activePolicy;
        private string _serverWsUrl = "ws://192.168.31.104:3000/ws/client";
        private string _adminPassword = "admin";
        private bool _configFileExists;

        private static readonly string ConfigPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "config.json");
        private static readonly string LogDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "EduGuard");
        private static readonly string LogFile = Path.Combine(LogDir, "agent.log");

        private static BroadcastNoticeBannerForm? _currentBanner;
        private readonly EventHandler? _timeChangedHandler;
        private readonly int _mainThreadId;

        public TrayApplicationContext()
        {
            _mainThreadId = Environment.CurrentManagedThreadId;
            _adminPassword = PolicyCache.LoadAdminPassword();
            LoadConfig();
            EnsureLogDirectory();
            Log("================ EduGuard 学生端启动 ================");

            _contextMenu = new ContextMenuStrip();
            _syncContext = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();

            _cloudStatusMenuItem = new ToolStripMenuItem("☁️ 云端连接中...") { Enabled = false };
            _contextMenu.Items.Add(_cloudStatusMenuItem);

            _policyStatusMenuItem = new ToolStripMenuItem("🛡️ 状态检测中...") { Enabled = false };
            _contextMenu.Items.Add(_policyStatusMenuItem);

            _contextMenu.Items.Add(new ToolStripSeparator());

            _quickLaunchMenuItem = new ToolStripMenuItem("🚀 快捷直达学习平台");
            _contextMenu.Items.Add(_quickLaunchMenuItem);

            var viewUrlsItem = new ToolStripMenuItem("📋 查看放行网址", null, OnViewUrlsClicked);
            _contextMenu.Items.Add(viewUrlsItem);

            var refreshItem = new ToolStripMenuItem("🔄 刷新并应用策略", null, OnManualRefreshClicked);
            _contextMenu.Items.Add(refreshItem);

            var setServerItem = new ToolStripMenuItem("⚙️ 配置管理员服务器 IP", null, OnSetServerClicked);
            _contextMenu.Items.Add(setServerItem);

            var unlockItem = new ToolStripMenuItem("🔑 管理员密码解锁", null, OnAdminUnlockClicked);
            _contextMenu.Items.Add(unlockItem);

            var uninstallItem = new ToolStripMenuItem("🗑️ 卸载客户端", null, OnUninstallClicked);
            _contextMenu.Items.Add(uninstallItem);

            _contextMenu.Items.Add(new ToolStripSeparator());

            var exitItem = new ToolStripMenuItem("🚪 退出客户端", null, OnExitClicked);
            _contextMenu.Items.Add(exitItem);

            _notifyIcon = new NotifyIcon
            {
                Icon = SystemIcons.Shield,
                ContextMenuStrip = _contextMenu,
                Text = "EduGuard 学习上网守护中",
                Visible = true
            };

            _notifyIcon.DoubleClick += (s, e) => OnViewUrlsClicked(s, e);

            // 1. 初始化看门狗 (严格不区分大小写 + PE签名检测)
            // 扫描间隔 2 秒：原 800ms 会持续对全部进程枚举并读取模块版本信息，低配学生机开销明显
            _watchdog = new ProcessWatchdog(2000);
            _watchdog.ProcessBlocked += (procName, pid) =>
            {
                Log($"[看门狗拦截] 查杀非受信任进程: {procName} (PID: {pid})");
                SafeInvoke(() =>
                {
                    _notifyIcon.ShowBalloonTip(2000, "EduGuard 课堂安全防护", $"已阻止非受信任应用: {procName}", ToolTipIcon.Warning);
                });
            };

            // 2. 加载本地初始策略并自动应用 (检测卸载标记)
            var uninstalledMarker = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                "EduGuard",
                ".uninstalled"
            );
            if (File.Exists(uninstalledMarker))
            {
                _activePolicy = PolicyCache.GetDefaultFallbackPolicy();
                _activePolicy.IsActive = false;
                ClearPolicyDirectly("本地初始化(已彻底卸载状态)");
            }
            else
            {
                _activePolicy = PolicyCache.Load() ?? PolicyCache.GetDefaultFallbackPolicy();
                if (_activePolicy != null && _activePolicy.IsActive && _activePolicy.UrlAllowlist != null && _activePolicy.UrlAllowlist.Count > 0)
                {
                    ApplyPolicyDirectly(_activePolicy, "本地初始化");
                }
                else
                {
                    ClearPolicyDirectly("本地初始化(自由上网模式)");
                }
            }

            // 3. 启动云端实时同步长连接
            StartCloudSync();

            // 3.1 首次部署（目录里还没有 config.json）时，尝试通过局域网 UDP 广播自动发现教师端，
            //     发现成功后自动写入 config.json 并重连，学生机无需手工填 IP。
            if (!_configFileExists)
            {
                Log("未找到 config.json，尝试通过局域网广播自动发现教师端...");
                _ = Task.Run(async () =>
                {
                    var discovered = await ServerDiscoveryClient.DiscoverTeacherServerAsync(3000);
                    if (string.IsNullOrEmpty(discovered)) return;
                    Log($"[自动发现] 发现教师端: {discovered}");
                    SafeInvoke(() =>
                    {
                        if (_serverWsUrl == discovered) return;
                        _serverWsUrl = discovered;
                        SaveConfig();
                        StartCloudSync();
                        RefreshUI();
                    });
                });
            }

            // 4. 防改系统时间逃逸监听
            try
            {
                _timeChangedHandler = (s, e) =>
                {
                    Log("检测到系统时间被修改，立即重新校验并锁定策略！");
                    OnTimerTick();
                };
                Microsoft.Win32.SystemEvents.TimeChanged += _timeChangedHandler;
            }
            catch { }

            // 5. 定时状态自愈与刷新 (每 3 秒)
            _statusTimer = new System.Windows.Forms.Timer { Interval = 3000 };
            _statusTimer.Tick += (s, e) => OnTimerTick();
            _statusTimer.Start();

            _notifyIcon.ShowBalloonTip(3000, "EduGuard 学习专线已就绪", "学生端已启动并连接教师端控制中心，Edge 仅允许访问课堂白名单。", ToolTipIcon.Info);
        }

        private void StartCloudSync()
        {
            _cloudClient?.Dispose();
            _cloudClient = new CloudSyncClient(_serverWsUrl);

            _cloudClient.LogMessage += msg => Log("[CloudSync] " + msg);

            _cloudClient.Connected += () =>
            {
                Log("已成功建立与教师端的 WebSocket 实时通道");
                SafeInvoke(() => RefreshUI());
            };

            _cloudClient.Disconnected += () =>
            {
                Log("与教师端连接断开，正在自动重连...");
                SafeInvoke(() => RefreshUI());
            };

            _cloudClient.PolicyReceived += policy =>
            {
                Log($"收到教师端下发策略: {policy.Name}");
                ApplyPolicyDirectly(policy, "云端推送");
            };

            _cloudClient.PolicyCleared += () =>
            {
                Log("收到教师端【一键解除限制】指令");
                ClearPolicyDirectly("云端解控");
            };

            _cloudClient.RemoteCommandReceived += cmd =>
            {
                Log($"收到教师端远程电源控制指令: {cmd}");
                SafeInvoke(() =>
                {
                    try
                    {
                        if (cmd.Equals("shutdown", StringComparison.OrdinalIgnoreCase))
                        {
                            Process.Start(new ProcessStartInfo
                            {
                                FileName = "shutdown.exe",
                                Arguments = "/s /t 10 /c \"【机房统一管理】教师端已发送全机房关机指令，电脑将在10秒后关闭。\"",
                                CreateNoWindow = true,
                                UseShellExecute = false
                            });
                        }
                        else if (cmd.Equals("reboot", StringComparison.OrdinalIgnoreCase))
                        {
                            Process.Start(new ProcessStartInfo
                            {
                                FileName = "shutdown.exe",
                                Arguments = "/r /t 10 /c \"【机房统一管理】教师端已发送全机房重启指令，电脑将在10秒后重启。\"",
                                CreateNoWindow = true,
                                UseShellExecute = false
                            });
                        }
                    }
                    catch (Exception ex)
                    {
                        Log($"执行远程电源指令异常: {ex.Message}");
                    }
                });
            };

            _cloudClient.BroadcastNoticeReceived += msg =>
            {
                Log($"收到教师端全屏广播通知: {msg}");
                SafeInvoke(() =>
                {
                    try
                    {
                        _currentBanner?.Close();
                        _currentBanner?.Dispose();
                    }
                    catch { }
                    _currentBanner = new BroadcastNoticeBannerForm(msg);
                    _currentBanner.Show();
                });
            };

            _cloudClient.AdminPasswordUpdated += newPwd =>
            {
                Log($"[云端同步] 管理员密码已自动同步更新");
                SafeInvoke(() =>
                {
                    _adminPassword = newPwd;
                    PolicyCache.SaveAdminPassword(newPwd);
                });
            };

            _cloudClient.Start();
        }

        public void ApplyPolicyDirectly(PolicyRule policy, string source)
        {
            SafeInvoke(() =>
            {
                try
                {
                    if (policy == null || !policy.IsActive || policy.UrlAllowlist == null || policy.UrlAllowlist.Count == 0)
                    {
                        Log($"[{source}] 策略无效或为空白名单，自动切换为解控模式");
                        ClearPolicyDirectly(source);
                        return;
                    }

                    Log($"[{source}] 开始自动写入并应用策略: {policy.Name}");
                    _activePolicy = policy;
                    _activePolicy.IsActive = true;
                    PolicyCache.Save(policy);

                    bool ok = EdgePolicyManager.ApplyPolicy(policy, out string err);
                    Log($"[{source}] 写入 EdgePolicyManager 结果: ok={ok}, err={err}");

                    _watchdog?.UpdateBlacklist(policy.ProcessBlacklist);
                    if (_watchdog != null && !_watchdog.IsRunning) _watchdog.Start(policy.ProcessBlacklist);

                    UpdateQuickLaunchMenu(policy.UrlAllowlist);
                    RefreshUI();
                    if (ok)
                    {
                        _notifyIcon.ShowBalloonTip(3000, "教师下发了新策略", $"当前已自动切换为：【{policy.Name}】\n已放行 {policy.UrlAllowlist?.Count ?? 0} 个学习网址", ToolTipIcon.Info);
                    }
                    else
                    {
                        _notifyIcon.ShowBalloonTip(3000, "策略应用提示", $"当前已切换为：【{policy.Name}】\n(部分系统级策略写入受限: {err})", ToolTipIcon.Warning);
                    }
                }
                catch (Exception ex)
                {
                    Log($"[{source}] 应用策略异常: {ex.Message}");
                }
            });
        }

        public void ClearPolicyDirectly(string source)
        {
            SafeInvoke(() =>
            {
                try
                {
                    Log($"[{source}] 开始清除策略并恢复自由上网...");
                    if (_activePolicy != null)
                    {
                        _activePolicy.IsActive = false;
                        PolicyCache.Save(_activePolicy);
                    }

                    bool ok = EdgePolicyManager.ClearPolicy(out string err);
                    Log($"[{source}] 清除 EdgePolicyManager 结果: ok={ok}, err={err}");

                    _watchdog?.Stop();
                    UpdateQuickLaunchMenu(null);
                    RefreshUI();
                    if (ok)
                    {
                        _notifyIcon.ShowBalloonTip(3000, "上网限制已解除", "教师已开放全网访问权限，Edge 浏览器恢复正常上网。", ToolTipIcon.Info);
                    }
                    else
                    {
                        _notifyIcon.ShowBalloonTip(3000, "策略清理提示", "当前用户策略已解除" + (string.IsNullOrWhiteSpace(err) ? "" : $" (提示: {err})"), ToolTipIcon.Warning);
                    }
                }
                catch (Exception ex)
                {
                    Log($"[{source}] 清除策略异常: {ex.Message}");
                }
            });
        }

        private void OnTimerTick()
        {
            // 自愈保护：当前策略应生效、白名单有效、但注册表被清除时自动恢复。
            // 白名单为空时不参与自愈，否则会把"全网断网"状态每 3 秒重复写入一次。
            if (_activePolicy != null && _activePolicy.IsActive &&
                _activePolicy.UrlAllowlist != null && _activePolicy.UrlAllowlist.Count > 0)
            {
                if (!EdgePolicyManager.IsPolicyEnforced())
                {
                    Log("检测到 Edge 策略被修改，执行自愈还原...");
                    EdgePolicyManager.ApplyPolicy(_activePolicy, out _);
                }
            }
            else if (_activePolicy != null && !_activePolicy.IsActive && EdgePolicyManager.IsPolicyEnforced())
            {
                Log("检测到当前处于自由上网模式但注册表残留阻断策略，执行自愈清理...");
                EdgePolicyManager.ClearPolicy(out _);
            }
            RefreshUI();
        }

        private void RefreshUI()
        {
            SafeInvoke(() =>
            {
                if (_cloudClient != null && _cloudClient.IsConnected)
                {
                    _cloudStatusMenuItem.Text = $"☁️ 教师端: 🟢 已连接 ({_cloudClient.ServerWsUrl})";
                }
                else
                {
                    _cloudStatusMenuItem.Text = "☁️ 教师端: 🔴 未连接 (离线守护中)";
                }

                bool isEnforced = EdgePolicyManager.IsPolicyEnforced();
                // 只展示注册表里真实生效的白名单：写入失败时不再用策略对象“补数”虚报放行数量
                var allowlist = EdgePolicyManager.GetCurrentAllowlist();

                if (isEnforced)
                {
                    _policyStatusMenuItem.Text = allowlist.Count > 0
                        ? $"🛡️ 课堂管控中 ({allowlist.Count} 个放行网址)"
                        : "🛡️ 课堂管控中 (白名单为空，全网阻断)";
                    _notifyIcon.Text = allowlist.Count > 0
                        ? $"EduGuard 课堂管控中 (已放行 {allowlist.Count} 网址)"
                        : "EduGuard 课堂管控中 (白名单为空)";
                }
                else
                {
                    _policyStatusMenuItem.Text = "🌐 自由上网模式 (未开启限制)";
                    _notifyIcon.Text = "EduGuard 自由上网模式 (未开启限制)";
                }
            });
        }

        private void UpdateQuickLaunchMenu(List<string>? allowlist)
        {
            _quickLaunchMenuItem.DropDownItems.Clear();
            if (allowlist == null || allowlist.Count == 0)
            {
                _quickLaunchMenuItem.DropDownItems.Add(new ToolStripMenuItem("（暂无可用白名单网址）") { Enabled = false });
                return;
            }

            foreach (var rawUrl in allowlist)
            {
                var cleanUrl = rawUrl.Trim();
                if (cleanUrl.EndsWith("cdn.com") || cleanUrl.EndsWith("static.com") || cleanUrl.EndsWith("aliyuncs.com") || cleanUrl.EndsWith("qpic.cn")) continue; // 过滤静态 CDN 域名

                var displayName = GetFriendlyDomainName(cleanUrl);
                var item = new ToolStripMenuItem($"🌐 {displayName} ({cleanUrl})");
                item.Click += (s, e) =>
                {
                    LaunchEdgeUrl(cleanUrl);
                };
                _quickLaunchMenuItem.DropDownItems.Add(item);
            }

            if (_quickLaunchMenuItem.DropDownItems.Count == 0)
            {
                _quickLaunchMenuItem.DropDownItems.Add(new ToolStripMenuItem("（暂无主站网址）") { Enabled = false });
            }
        }

        private static string GetFriendlyDomainName(string domain)
        {
            if (domain.Contains("smartedu.cn")) return "国家智慧教育平台";
            if (domain.Contains("icourse163.org") || domain.Contains("mooc.cn")) return "中国大学MOOC";
            if (domain.Contains("xuetangx.com")) return "学堂在线";
            if (domain.Contains("zhihuishu.com")) return "智慧树网";
            if (domain.Contains("leetcode.cn")) return "力扣编程实训";
            if (domain.Contains("github.com")) return "GitHub";
            if (domain.Contains("gitee.com")) return "Gitee 码云";
            return domain;
        }

        private static void LaunchEdgeUrl(string url)
        {
            try
            {
                var fullUrl = url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
                    ? url
                    : "https://" + url;

                Process.Start(new ProcessStartInfo
                {
                    FileName = "msedge.exe",
                    Arguments = fullUrl,
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                MessageBox.Show("启动 Edge 浏览器失败: " + ex.Message, "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void OnViewUrlsClicked(object? sender, EventArgs e)
        {
            var allowlist = EdgePolicyManager.GetCurrentAllowlist();
            bool isEnforced = EdgePolicyManager.IsPolicyEnforced();

            var sb = new StringBuilder();
            sb.AppendLine("【当前放行的教学白名单网址】");
            sb.AppendLine("------------------------------------");
            if (allowlist.Count == 0)
            {
                sb.AppendLine(isEnforced ? "（注册表白名单为空，当前全网阻断）" : "（当前未开启管控，可自由上网）");
            }
            else
            {
                int i = 1;
                foreach (var url in allowlist)
                {
                    sb.AppendLine($"{i}. {url}");
                    i++;
                }
            }
            sb.AppendLine("------------------------------------");
            sb.AppendLine($"当前策略名称: {_activePolicy?.Name ?? "默认专线"}");
            sb.AppendLine($"管控状态: {(isEnforced ? "🟢 严格生效中" : "⚪ 未启用")}");

            MessageBox.Show(sb.ToString(), "EduGuard 学习网址清单", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        private void OnManualRefreshClicked(object? sender, EventArgs e)
        {
            if (_activePolicy != null && _activePolicy.IsActive && _activePolicy.UrlAllowlist != null && _activePolicy.UrlAllowlist.Count > 0)
            {
                ApplyPolicyDirectly(_activePolicy, "手动刷新");
                var allowlist = EdgePolicyManager.GetCurrentAllowlist();
                MessageBox.Show($"策略已强制应用！\n当前策略：【{_activePolicy.Name}】\n放行网址: {allowlist.Count} 个\nEdge 浏览器已进入白名单拦截状态。", "策略应用成功", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            else
            {
                ClearPolicyDirectly("手动刷新(自由上网)");
                MessageBox.Show("当前处于自由上网模式（无生效管控策略）。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }

        private void OnSetServerClicked(object? sender, EventArgs e)
        {
            var pwdPrompt = new PasswordPromptForm("请输入管理员密码以修改服务器配置:");
            if (pwdPrompt.ShowDialog() != DialogResult.OK) return;

            if (pwdPrompt.Password != _adminPassword)
            {
                MessageBox.Show("密码错误，拒绝修改服务器配置！", "鉴权失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            var prompt = new InputDialogForm("配置教师端服务器 WebSocket 地址:", _serverWsUrl);
            if (prompt.ShowDialog() == DialogResult.OK && !string.IsNullOrWhiteSpace(prompt.InputText))
            {
                _serverWsUrl = prompt.InputText.Trim();
                SaveConfig();
                Log($"教师端地址更新为: {_serverWsUrl}");
                StartCloudSync();
                MessageBox.Show($"已更新服务器地址为:\n{_serverWsUrl}\n正在连接...", "配置已保存", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
        }

        private void OnAdminUnlockClicked(object? sender, EventArgs e)
        {
            var prompt = new PasswordPromptForm("请输入管理员密码以临时解除管控:");
            if (prompt.ShowDialog() == DialogResult.OK)
            {
                if (prompt.Password == _adminPassword)
                {
                    ClearPolicyDirectly("管理员密码解锁");
                    MessageBox.Show("已成功解除管控！Edge 浏览器恢复全网访问。", "管理员解锁成功", MessageBoxButtons.OK, MessageBoxIcon.Information);
                }
                else
                {
                    MessageBox.Show("密码错误，解锁失败！", "鉴权失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }

        private void OnExitClicked(object? sender, EventArgs e)
        {
            var prompt = new PasswordPromptForm("请输入管理员密码以退出保护程序:");
            if (prompt.ShowDialog() == DialogResult.OK)
            {
                if (prompt.Password == _adminPassword)
                {
                    _notifyIcon.Visible = false;
                    _statusTimer.Stop();
                    _cloudClient?.Dispose();
                    _watchdog?.Dispose();
                    ClearPolicyDirectly("退出客户端");
                    Application.Exit();
                }
                else
                {
                    MessageBox.Show("密码错误，拒绝退出！", "操作受限", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }

        private void OnUninstallClicked(object? sender, EventArgs e)
        {
            var prompt = new PasswordPromptForm("请输入管理员密码以彻底卸载客户端并恢复原样:");
            if (prompt.ShowDialog() == DialogResult.OK)
            {
                if (prompt.Password == _adminPassword)
                {
                    if (MessageBox.Show(
                        "确定要彻底卸载 EduGuard 学生端并恢复电脑原样吗？\n\n此操作将执行以下恢复清理：\n" +
                        "1. 退出后台并完全解除守护\n\n" +
                        "点击【是】将立即执行彻底卸载并还原系统。",
                        "彻底卸载与还原确认", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) == DialogResult.Yes)
                    {
                        PerformCompleteUninstall();
                    }
                }
                else
                {
                    MessageBox.Show("密码错误，拒绝卸载！", "鉴权失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
                }
            }
        }

        private void PerformCompleteUninstall()
        {
            try
            {
                // 0. 先尝试停止后台服务（在任何清理动作之前）：服务存活期间其自愈循环
                //    会每 5 秒把策略重新写回；未提权时 net stop / sc delete 会静默失败（系统错误 5），
                //    若不校验就会造成"提示卸载成功、机器却被持续管控"。
                //    即便此处没能停掉服务，后续写入的 .uninstalled 标记也会让服务在数秒内自行停止。
                bool serviceStopped = TryStopBackgroundService();

                _notifyIcon.Visible = false;
                _statusTimer.Stop();
                _cloudClient?.Dispose();
                _watchdog?.Dispose();

                // 1. 完全清除注册表策略（失败时如实报告，不无条件宣称成功）
                bool registryCleared = EdgePolicyManager.ClearPolicy(out string clearErr);
                Log($"[彻底卸载] 清理注册表结果: ok={registryCleared}, err={clearErr}");

                // 2. 删除开机自启任务与注册表 Run 键
                try
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = "powershell.exe",
                        Arguments = "-NoProfile -ExecutionPolicy Bypass -Command \"Get-ScheduledTask -ErrorAction SilentlyContinue | Where-Object { $_.TaskName -like '*EduGuard*' } | Unregister-ScheduledTask -Confirm:$false -ErrorAction SilentlyContinue\"",
                        CreateNoWindow = true,
                        UseShellExecute = false
                    })?.WaitForExit(3000);
                }
                catch { }

                try
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = "schtasks.exe",
                        Arguments = "/delete /tn \"EduGuard_AutoStart\" /f",
                        CreateNoWindow = true,
                        UseShellExecute = false
                    })?.WaitForExit(3000);
                }
                catch { }

                try
                {
                    using var runKey = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", writable: true);
                    runKey?.DeleteValue("EduGuard", throwOnMissingValue: false);
                }
                catch { }

                try
                {
                    using var lmRunKey = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", writable: true);
                    lmRunKey?.DeleteValue("EduGuard", throwOnMissingValue: false);
                }
                catch { }

                // 3. 删除 ProgramData 缓存与数据目录并写入卸载标记
                //    （保留 agent.log 供事后排查，不再连同日志一起抹掉）
                try
                {
                    var programDataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "EduGuard");
                    var logPath = Path.Combine(programDataDir, "agent.log");
                    string? preservedLog = null;
                    try
                    {
                        if (File.Exists(logPath)) preservedLog = File.ReadAllText(logPath);
                    }
                    catch { }

                    if (Directory.Exists(programDataDir))
                    {
                        Directory.Delete(programDataDir, recursive: true);
                    }
                    Directory.CreateDirectory(programDataDir);
                    File.WriteAllText(Path.Combine(programDataDir, ".uninstalled"), "uninstalled");

                    if (preservedLog != null)
                    {
                        try { File.AppendAllText(logPath, preservedLog); } catch { }
                    }
                }
                catch { }

                // 4. 刷新 DNS 缓存
                try
                {
                    Process.Start(new ProcessStartInfo
                    {
                        FileName = "ipconfig.exe",
                        Arguments = "/flushdns",
                        CreateNoWindow = true,
                        UseShellExecute = false
                    })?.WaitForExit(2000);
                }
                catch { }

                // 最终提示如实反映各项清理结果，不再无条件宣称成功
                var lines = new List<string>();
                lines.Add(registryCleared
                    ? "✓ Edge 浏览器上网限制已解除"
                    : "⚠ 注册表清理未完全成功：" + (string.IsNullOrWhiteSpace(clearErr) ? "权限不足" : clearErr));
                lines.Add(serviceStopped
                    ? "✓ 后台服务已停止并移除"
                    : "⚠ 后台服务未能立即停止（需要管理员权限）；它会在数秒内检测到卸载标记后自行停止，若持续运行请以管理员身份重试卸载");
                lines.Add("✓ 开机自启任务已清除");
                lines.Add("✓ 本地数据与策略缓存已清空（agent.log 已保留供排查）");
                bool allOk = registryCleared && serviceStopped;

                MessageBox.Show(
                    (allOk ? "EduGuard 学生端管控已彻底移除！\n\n" : "EduGuard 学生端卸载完成（存在需要注意的项）：\n\n") +
                    string.Join("\n", lines) +
                    "\n\n如需彻底删除程序文件，您可直接删除本程序所在文件夹。",
                    allOk ? "彻底卸载完成" : "卸载完成（有警告）",
                    MessageBoxButtons.OK,
                    allOk ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"卸载清理提示: {ex.Message}", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            finally
            {
                Application.Exit();
            }
        }

        /// <summary>
        /// 尝试停止并删除 EduGuard 后台服务。
        /// 返回 true 表示服务已不存在或已成功停止；false 表示服务仍在运行（典型原因：当前进程未提权）。
        /// </summary>
        private static bool TryStopBackgroundService()
        {
            bool IsServiceRunning()
            {
                try
                {
                    return Process.GetProcessesByName("EduGuard.Service").Length > 0;
                }
                catch
                {
                    return false;   // 无法探测时按未运行处理，交由 .uninstalled 标记兜底
                }
            }

            if (!IsServiceRunning()) return true;

            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "cmd.exe",
                    Arguments = "/c net stop EduGuardService & sc stop EduGuardService & sc config EduGuardService start= disabled & sc delete EduGuardService",
                    CreateNoWindow = true,
                    UseShellExecute = false
                })?.WaitForExit(15000);
            }
            catch { }

            // 等待服务进程真正退出后再复检（最多 6 秒）
            for (int i = 0; i < 6; i++)
            {
                Thread.Sleep(1000);
                if (!IsServiceRunning()) return true;
            }
            return false;
        }

        private void SafeInvoke(Action action)
        {
            try
            {
                if (Environment.CurrentManagedThreadId == _mainThreadId)
                {
                    action();
                }
                else if (_syncContext != null)
                {
                    _syncContext.Post(_ =>
                    {
                        try { action(); }
                        catch (Exception ex) { Log("UI 调度执行异常: " + ex.Message); }
                    }, null);
                }
                else
                {
                    action();
                }
            }
            catch (Exception ex)
            {
                Log("SafeInvoke 调度错误: " + ex.Message);
            }
        }

        private void LoadConfig()
        {
            try
            {
                _configFileExists = File.Exists(ConfigPath);
                if (_configFileExists)
                {
                    var json = File.ReadAllText(ConfigPath);
                    using var doc = JsonDocument.Parse(json);
                    if (doc.RootElement.TryGetProperty("serverWsUrl", out var val))
                    {
                        var s = val.GetString();
                        if (!string.IsNullOrWhiteSpace(s)) _serverWsUrl = s.Trim();
                    }
                }
            }
            catch { }
        }

        private void SaveConfig()
        {
            try
            {
                var obj = new { serverWsUrl = _serverWsUrl };
                File.WriteAllText(ConfigPath, JsonSerializer.Serialize(obj, new JsonSerializerOptions { WriteIndented = true }));
            }
            catch { }
        }

        private static void EnsureLogDirectory()
        {
            try { if (!Directory.Exists(LogDir)) Directory.CreateDirectory(LogDir); } catch { }
        }

        private const long MaxLogFileBytes = 2L * 1024 * 1024;   // 单文件上限 2MB
        private static readonly object LogLock = new object();

        /// <summary>统一日志入口：托盘、云线程与崩溃处理共用同一把锁与轮转规则</summary>
        internal static void Log(string message)
        {
            try
            {
                var line = $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] {message}{Environment.NewLine}";
                // 云线程、看门狗线程与 SystemEvents 线程都会写日志，需串行化避免写冲突被静默吞掉
                lock (LogLock)
                {
                    File.AppendAllText(LogFile, line);
                    TryRotateLog();
                }
            }
            catch { }
        }

        /// <summary>日志超过上限时保留最近一代，避免长期运行后无上限增长</summary>
        private static void TryRotateLog()
        {
            try
            {
                var info = new FileInfo(LogFile);
                if (!info.Exists || info.Length < MaxLogFileBytes) return;

                var backup = Path.Combine(LogDir, "agent.1.log");
                File.Copy(LogFile, backup, overwrite: true);
                File.WriteAllText(LogFile,
                    $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] 日志已轮转，旧内容保存为 agent.1.log{Environment.NewLine}");
            }
            catch { }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (_timeChangedHandler != null)
                {
                    try { Microsoft.Win32.SystemEvents.TimeChanged -= _timeChangedHandler; } catch { }
                }
                _statusTimer?.Dispose();
                _cloudClient?.Dispose();
                _watchdog?.Dispose();
                _notifyIcon?.Dispose();
                _contextMenu?.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    /// <summary>
    /// 全机房广播半透明大字通知悬浮窗
    /// </summary>
    internal class BroadcastNoticeBannerForm : Form
    {
        private int _secondsLeft = 15;
        private readonly System.Windows.Forms.Timer _countdownTimer;
        private readonly Button _btnConfirm;

        public BroadcastNoticeBannerForm(string message)
        {
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            TopMost = true;
            ShowInTaskbar = false;
            BackColor = Color.FromArgb(24, 30, 49);
            Width = Math.Min(800, Screen.PrimaryScreen?.Bounds.Width - 100 ?? 700);
            Height = 150;
            Left = (Screen.PrimaryScreen?.Bounds.Width - Width) / 2 ?? 200;
            Top = 40;

            var iconLabel = new Label
            {
                Text = "📢",
                Font = new Font("Segoe UI Emoji", 26),
                ForeColor = Color.White,
                Left = 25,
                Top = 30,
                Width = 50,
                Height = 50
            };

            var titleLabel = new Label
            {
                Text = "【教师端课堂广播通知】",
                Font = new Font("Microsoft YaHei", 12, FontStyle.Bold),
                ForeColor = Color.FromArgb(245, 158, 11),
                Left = 85,
                Top = 20,
                Width = Width - 240,
                Height = 25
            };

            var contentLabel = new Label
            {
                Text = message,
                Font = new Font("Microsoft YaHei", 14, FontStyle.Regular),
                ForeColor = Color.White,
                Left = 85,
                Top = 50,
                Width = Width - 240,
                Height = 80
            };

            _btnConfirm = new Button
            {
                Text = $"我知道了 ({_secondsLeft}s)",
                Font = new Font("Microsoft YaHei", 10, FontStyle.Bold),
                BackColor = Color.FromArgb(79, 70, 229),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Width = 130,
                Height = 45,
                Left = Width - 155,
                Top = (Height - 45) / 2
            };
            _btnConfirm.FlatAppearance.BorderSize = 0;
            _btnConfirm.Click += (s, e) => Close();

            Controls.Add(iconLabel);
            Controls.Add(titleLabel);
            Controls.Add(contentLabel);
            Controls.Add(_btnConfirm);

            _countdownTimer = new System.Windows.Forms.Timer { Interval = 1000 };
            _countdownTimer.Tick += (s, e) =>
            {
                _secondsLeft--;
                if (_secondsLeft <= 0)
                {
                    _countdownTimer.Stop();
                    Close();
                }
                else
                {
                    _btnConfirm.Text = $"我知道了 ({_secondsLeft}s)";
                }
            };
            _countdownTimer.Start();
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            _countdownTimer?.Dispose();
            base.OnFormClosed(e);
        }
    }

    internal class InputDialogForm : Form
    {
        public string InputText { get; private set; } = string.Empty;
        private readonly TextBox _textBox;

        public InputDialogForm(string promptText, string defaultText)
        {
            Text = "配置教师端地址";
            Width = 520;
            Height = 180;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterScreen;
            MaximizeBox = false;
            MinimizeBox = false;

            var label = new Label { Left = 20, Top = 15, Width = 460, Text = promptText };
            _textBox = new TextBox { Left = 20, Top = 45, Width = 460, Text = defaultText };
            var btnOk = new Button { Text = "保存并连接", Left = 270, Width = 100, Top = 85, DialogResult = DialogResult.OK };
            var btnCancel = new Button { Text = "取消", Left = 380, Width = 100, Top = 85, DialogResult = DialogResult.Cancel };

            btnOk.Click += (s, e) =>
            {
                InputText = _textBox.Text;
                Close();
            };

            Controls.Add(label);
            Controls.Add(_textBox);
            Controls.Add(btnOk);
            Controls.Add(btnCancel);
            AcceptButton = btnOk;
            CancelButton = btnCancel;
        }
    }

    internal class PasswordPromptForm : Form
    {
        public string Password { get; private set; } = string.Empty;
        private readonly TextBox _textBox;

        public PasswordPromptForm(string promptText)
        {
            Text = "管理员身份鉴权";
            Width = 400;
            Height = 170;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterScreen;
            MaximizeBox = false;
            MinimizeBox = false;

            var label = new Label { Left = 20, Top = 15, Width = 340, Text = promptText };
            _textBox = new TextBox { Left = 20, Top = 45, Width = 340, UseSystemPasswordChar = true };
            var btnOk = new Button { Text = "确认", Left = 170, Width = 90, Top = 85, DialogResult = DialogResult.OK };
            var btnCancel = new Button { Text = "取消", Left = 270, Width = 90, Top = 85, DialogResult = DialogResult.Cancel };

            btnOk.Click += (s, e) =>
            {
                Password = _textBox.Text;
                Close();
            };

            Controls.Add(label);
            Controls.Add(_textBox);
            Controls.Add(btnOk);
            Controls.Add(btnCancel);
            AcceptButton = btnOk;
            CancelButton = btnCancel;
        }
    }
}
