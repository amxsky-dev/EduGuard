using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace EduGuard.Core.Security
{
    /// <summary>
    /// 进程看门狗（纯净安全版：杜绝干扰系统桌面 DWM 与显卡驱动，专注查杀学生端违规应用）
    /// </summary>
    public class ProcessWatchdog : IDisposable
    {
        private readonly HashSet<string> _blacklist = new(StringComparer.OrdinalIgnoreCase);
        
        // 常见的非受信任浏览器与游戏进程签名
        // 注意：签名以"包含匹配"方式比对，过短的签名会误伤大量正常软件
        // （例如 "Tor" 会命中 Monitor/Editor/Creator/Vector/History，"Opera" 会命中 Operational/Cooperation）。
        // 因此所有签名必须 >= MinSignatureLength，短于此值的条目在加载时会被忽略。
        private const int MinSignatureLength = 6;

        private static readonly string[] BannedSignatures = new[]
        {
            "Google Chrome", "Chrome", "Chromium", "Mozilla Firefox", "Firefox", "Opera Browser",
            "Opera Internet Browser", "Opera Software", "Brave Browser",
            "360极速浏览器", "360安全浏览器", "360chrome", "搜狗高速浏览器", "QQ浏览器",
            "2345加速浏览器", "2345浏览器", "Tor Browser", "Steam Client", "WeGame", "Epic Games"
        };

        // 系统核心进程与显卡驱动白名单（绝对不可触碰或杀灭）
        private static readonly HashSet<string> SystemSafeProcesses = new(StringComparer.OrdinalIgnoreCase)
        {
            "dwm", "explorer", "sihost", "taskhostw", "ctfmon", "RuntimeBroker",
            "SearchHost", "StartMenuExperienceHost", "ShellExperienceHost", "SystemSettings",
            "fontdrvhost", "audiodg", "smss", "wininit", "winlogon", "csrss", "services",
            "lsass", "svchost", "spoolsv", "ApplicationFrameHost", "conhost", "cmd",
            "powershell", "wscript", "cscript", "msedge", "msedgewebview2", "SearchApp",
            "SecurityHealthService", "SecurityHealthSystray", "smartscreen", "taskmgr",
            "regedit", "devenv", "Code", "System", "Idle"
        };

        private CancellationTokenSource? _cts;
        private Task? _watchTask;
        private readonly int _intervalMs;

        public event Action<string, int>? ProcessBlocked;
        public bool IsRunning => _cts != null && !_cts.IsCancellationRequested && _watchTask != null && !_watchTask.IsCompleted;

        public ProcessWatchdog(int intervalMs = 1000)
        {
            _intervalMs = intervalMs;
        }

        public void Start(IEnumerable<string>? blacklist = null)
        {
            Stop();

            _blacklist.Clear();
            if (blacklist != null)
            {
                foreach (var item in blacklist)
                {
                    if (!string.IsNullOrWhiteSpace(item))
                    {
                        var cleanName = CleanProcessName(item);
                        if (!string.IsNullOrEmpty(cleanName))
                        {
                            _blacklist.Add(cleanName);
                        }
                    }
                }
            }

            _cts = new CancellationTokenSource();
            _watchTask = Task.Run(() => WatchLoop(_cts.Token));
        }

        public void UpdateBlacklist(IEnumerable<string>? blacklist)
        {
            lock (_blacklist)
            {
                _blacklist.Clear();
                if (blacklist != null)
                {
                    foreach (var item in blacklist)
                    {
                        if (!string.IsNullOrWhiteSpace(item))
                        {
                            var cleanName = CleanProcessName(item);
                            if (!string.IsNullOrEmpty(cleanName))
                            {
                                _blacklist.Add(cleanName);
                            }
                        }
                    }
                }
            }
        }

        private static string CleanProcessName(string name)
        {
            var clean = name.Trim();
            if (clean.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                clean = clean.Substring(0, clean.Length - 4);
            }
            return clean.Trim();
        }

        public void Stop()
        {
            var cts = _cts;
            var task = _watchTask;
            _cts = null;
            _watchTask = null;
            if (cts == null) return;

            try { cts.Cancel(); } catch { }

            // 两点约束：
            // 1) 不阻塞调用线程 —— Stop() 会在 UI 线程被调用；
            // 2) 不立即释放 CTS —— 否则 WatchLoop 中仍在使用的 token 会抛
            //    ObjectDisposedException（不会被 catch(OperationCanceledException) 捕获），
            //    导致监控任务静默故障且此后永不自启。
            if (task != null)
            {
                _ = task.ContinueWith(_ =>
                {
                    try { cts.Dispose(); } catch { }
                }, TaskScheduler.Default);
            }
            else
            {
                try { cts.Dispose(); } catch { }
            }
        }

        private async Task WatchLoop(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    ScanAndKill();
                }
                catch { }

                try
                {
                    await Task.Delay(_intervalMs, ct);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }

        private void ScanAndKill()
        {
            HashSet<string> currentBlacklist;
            lock (_blacklist)
            {
                currentBlacklist = new HashSet<string>(_blacklist, StringComparer.OrdinalIgnoreCase);
            }

            if (currentBlacklist.Count == 0) return;

            int currentPid = Environment.ProcessId;
            int currentSessionId = -1;
            try
            {
                currentSessionId = Process.GetCurrentProcess().SessionId;
            }
            catch { }

            // 无法确定自身会话时中止本轮扫描：否则会话过滤失效，会跨会话查杀其他已登录用户的进程
            if (currentSessionId < 0) return;

            var processes = Process.GetProcesses();

            foreach (var proc in processes)
            {
                try
                {
                    // 1. 过滤自身、系统根进程与 Session 0 系统服务进程（防止触碰系统底层）
                    if (proc.Id == currentPid || proc.Id <= 4) continue;
                    if (currentSessionId > 0 && proc.SessionId != currentSessionId) continue;

                    string procName = proc.ProcessName;

                    // 2. 严格保护系统核心与显卡驱动进程（绝对不触碰）
                    if (IsProtectedSystemProcess(procName)) continue;

                    // 3. 黑名单匹配（大小写完全不敏感）
                    bool isBanned = currentBlacklist.Contains(procName);

                    // 4. 深度防改名检测（仅对非系统路径的用户应用进行文件头排查）
                    if (!isBanned)
                    {
                        try
                        {
                            var mainModule = proc.MainModule;
                            var filePath = mainModule?.FileName;

                            // 如果位于 Windows 或 System32 目录，绝对不查杀
                            if (!string.IsNullOrEmpty(filePath))
                            {
                                var winDir = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
                                if (filePath.StartsWith(winDir, StringComparison.OrdinalIgnoreCase))
                                {
                                    continue;
                                }

                                var fileDesc = mainModule?.FileVersionInfo?.FileDescription ?? string.Empty;
                                var prodName = mainModule?.FileVersionInfo?.ProductName ?? string.Empty;
                                var origName = mainModule?.FileVersionInfo?.OriginalFilename ?? string.Empty;

                                foreach (var sig in BannedSignatures)
                                {
                                    // 过短的签名一律跳过，避免 Monitor/Editor/History 之类误杀
                                    if (string.IsNullOrEmpty(sig) || sig.Length < MinSignatureLength) continue;

                                    if (fileDesc.Contains(sig, StringComparison.OrdinalIgnoreCase) ||
                                        prodName.Contains(sig, StringComparison.OrdinalIgnoreCase) ||
                                        origName.Contains(sig, StringComparison.OrdinalIgnoreCase))
                                    {
                                        isBanned = true;
                                        break;
                                    }
                                }
                            }
                        }
                        catch { } // 忽略无权限读取模块信息的安全进程
                    }

                    if (isBanned)
                    {
                        int pid = proc.Id;
                        proc.Kill();
                        ProcessBlocked?.Invoke(procName, pid);
                    }
                }
                catch { }
                finally
                {
                    proc.Dispose();
                }
            }
        }

        private static bool IsProtectedSystemProcess(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return true;

            // 1. 系统核心进程名直接白名单
            if (SystemSafeProcesses.Contains(name)) return true;

            // 2. 自身与保护套件
            if (name.StartsWith("EduGuard", StringComparison.OrdinalIgnoreCase)) return true;

            // 3. 显卡与显示驱动保护 (NVIDIA / Intel / AMD / VMware / VirtualBox)
            if (name.StartsWith("nv", StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith("igfx", StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith("Intel", StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith("amd", StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith("Radeon", StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith("vmtools", StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith("VBox", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            return false;
        }

        public void Dispose()
        {
            Stop();
        }
    }
}
