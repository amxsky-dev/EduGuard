using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using EduGuard.Core.Models;
using EduGuard.Core.Network;
using EduGuard.Core.Policy;
using EduGuard.Core.Security;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace EduGuard.Service
{
    public class Worker : BackgroundService
    {
        private readonly ILogger<Worker> _logger;
        private readonly IConfiguration _configuration;
        private readonly IHostApplicationLifetime _lifetime;
        private CloudSyncClient? _cloudClient;
        private ProcessWatchdog? _watchdog;
        private PolicyRule? _currentPolicy;

        public Worker(ILogger<Worker> logger, IConfiguration configuration, IHostApplicationLifetime lifetime)
        {
            _logger = logger;
            _configuration = configuration;
            _lifetime = lifetime;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            _logger.LogInformation("==================================================");
            _logger.LogInformation("  EduGuard Windows Service 后台守护服务启动中... ");
            _logger.LogInformation("==================================================");

            try
            {
                // 1. 加载本地缓存策略或默认防灾策略
                _currentPolicy = PolicyCache.Load() ?? PolicyCache.GetDefaultFallbackPolicy();
                _logger.LogInformation("加载本地初始策略: {PolicyName} (白名单数量: {Count})", 
                    _currentPolicy.Name, _currentPolicy.UrlAllowlist?.Count ?? 0);

                // 2. 初始执行策略应用
                // 卸载标记：托盘"彻底卸载"会写入 .uninstalled。未提权的卸载流程可能停不掉本服务，
                // 服务必须自查该标记——否则其自愈循环会每 5 秒把策略重新写回，造成"已卸载却仍被管控"。
                if (IsUninstalled())
                {
                    _logger.LogWarning("检测到卸载标记 (.uninstalled)：跳过策略应用并清理注册表残留");
                    _currentPolicy.IsActive = false;
                    EdgePolicyManager.ClearPolicy(out _);
                }
                else if (_currentPolicy.IsActive && _currentPolicy.UrlAllowlist != null && _currentPolicy.UrlAllowlist.Count > 0)
                {
                    if (EdgePolicyManager.ApplyPolicy(_currentPolicy, out string err))
                    {
                        _logger.LogInformation("✅ 初始 Edge 学习白名单策略应用成功！");
                    }
                    else
                    {
                        _logger.LogWarning("⚠️ 初始 Edge 策略应用受阻: {Error}", err);
                    }
                }
                else
                {
                    EdgePolicyManager.ClearPolicy(out _);
                }

                // 3. 启动进程看门狗
                _watchdog = new ProcessWatchdog(intervalMs: 2000);
                _watchdog.ProcessBlocked += (procName, pid) =>
                {
                    _logger.LogWarning("🚫 [看门狗拦截] 查杀非受信进程: {ProcessName} (PID: {Pid})", procName, pid);
                };
                if (_currentPolicy.IsActive && _currentPolicy.ProcessBlacklist != null && _currentPolicy.ProcessBlacklist.Count > 0)
                {
                    _watchdog.Start(_currentPolicy.ProcessBlacklist);
                }

                // 4. 初始化云端实时通讯客户端
                var wsUrl = _configuration.GetValue<string>("ServerWsUrl") ?? "ws://localhost:3000/ws/client";
                _cloudClient = new CloudSyncClient(wsUrl);

                _cloudClient.LogMessage += msg => _logger.LogInformation("[CloudSync] {Message}", msg);

                _cloudClient.PolicyReceived += policy =>
                {
                    _logger.LogInformation("📥 [云端实时下发] 收到新策略: {Name} (ID: {Id})", policy.Name, policy.Id);
                    _currentPolicy = policy;
                    PolicyCache.Save(policy);

                    if (policy.IsActive && policy.UrlAllowlist != null && policy.UrlAllowlist.Count > 0)
                    {
                        if (EdgePolicyManager.ApplyPolicy(policy, out string applyErr))
                        {
                            _logger.LogInformation("✅ [云端实时下发] 策略 {Name} 已成功应用至 Edge！", policy.Name);
                        }
                        else
                        {
                            _logger.LogError("❌ [云端实时下发] 策略应用失败: {Error}", applyErr);
                        }

                        _watchdog.UpdateBlacklist(policy.ProcessBlacklist);
                        if (!_watchdog.IsRunning) _watchdog.Start(policy.ProcessBlacklist);
                    }
                    else
                    {
                        EdgePolicyManager.ClearPolicy(out _);
                        _watchdog.Stop();
                    }
                };

                _cloudClient.PolicyCleared += () =>
                {
                    _logger.LogInformation("🔓 [云端指令] 收到解除管控指令，正在恢复自由上网...");
                    if (_currentPolicy != null)
                    {
                        _currentPolicy.IsActive = false;
                        PolicyCache.Save(_currentPolicy);
                    }
                    EdgePolicyManager.ClearPolicy(out _);
                    _watchdog?.Stop();
                };

                _cloudClient.RemoteCommandReceived += cmd =>
                {
                    _logger.LogInformation("收到远程维护指令: {Command}", cmd);
                    try
                    {
                        if (cmd.Equals("shutdown", StringComparison.OrdinalIgnoreCase))
                        {
                            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                            {
                                FileName = "shutdown.exe",
                                Arguments = "/s /t 10 /c \"【机房统一管理】教师端已发送全机房关机指令，电脑将在10秒后关闭。\"",
                                CreateNoWindow = true,
                                UseShellExecute = false
                            });
                        }
                        else if (cmd.Equals("reboot", StringComparison.OrdinalIgnoreCase))
                        {
                            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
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
                        _logger.LogError(ex, "执行远程指令失败");
                    }
                };

                _cloudClient.BroadcastNoticeReceived += msg =>
                {
                    _logger.LogInformation("收到广播通知: {Message}", msg);
                };

                _cloudClient.AdminPasswordUpdated += newPwd =>
                {
                    _logger.LogInformation("收到管理员密码同步指令");
                    PolicyCache.SaveAdminPassword(newPwd);
                };

                _cloudClient.Start();
            }
            catch (Exception ex)
            {
                // 初始化失败必须让宿主真正停止：StopApplication 会触发 StopAsync -> 清理注册表策略（fail-open）。
                // 注意：仅从 ExecuteAsync 正常 return 并不会停止宿主，服务进程会带病存活且再也收不到云端解控指令。
                _logger.LogCritical(ex, "服务初始化发生异常，为避免出现无法解除的锁定，服务将停止并还原上网策略");
                _lifetime.StopApplication();
                return;
            }

            // 5. 守护与自愈循环 (每 5 秒检测一次注册表是否被篡改)
            while (!stoppingToken.IsCancellationRequested)
            {
                try
                {
                    // 尊重卸载标记：一旦发现立即停止一切管控并退出服务
                    if (IsUninstalled())
                    {
                        _logger.LogWarning("运行中检测到卸载标记 (.uninstalled)，服务停止管控并退出");
                        EdgePolicyManager.ClearPolicy(out _);
                        _watchdog?.Stop();
                        _lifetime.StopApplication();
                        return;
                    }

                    if (_currentPolicy != null && _currentPolicy.IsActive && _currentPolicy.UrlAllowlist != null && _currentPolicy.UrlAllowlist.Count > 0)
                    {
                        bool isEnforced = EdgePolicyManager.IsPolicyEnforced();
                        if (!isEnforced)
                        {
                            _logger.LogWarning("⚠️ 检测到 Edge 注册表策略被篡改或丢失！正在执行自愈还原...");
                            EdgePolicyManager.ApplyPolicy(_currentPolicy, out _);
                        }
                    }
                    else if (_currentPolicy != null && !_currentPolicy.IsActive && EdgePolicyManager.IsPolicyEnforced())
                    {
                        // 与托盘版对齐：策略已停用但注册表仍处于阻断态时清理残留，
                        // 否则该机会一直被锁而无人清理（历史缺陷：服务版只有 apply 分支）。
                        _logger.LogWarning("检测到策略已停用但注册表仍残留阻断，执行清理...");
                        EdgePolicyManager.ClearPolicy(out _);
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "自愈巡检发生异常");
                }

                try
                {
                    await Task.Delay(5000, stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }

        /// <summary>托盘"彻底卸载"写入的标记文件：存在即表示本机已退出管控，服务必须尊重</summary>
        private static bool IsUninstalled()
        {
            try
            {
                return File.Exists(Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                    "EduGuard", ".uninstalled"));
            }
            catch
            {
                return false;
            }
        }

        public override async Task StopAsync(CancellationToken cancellationToken)
        {
            _logger.LogInformation("EduGuard Windows Service 正在停止，正在还原上网策略...");
            if (_currentPolicy != null)
            {
                _currentPolicy.IsActive = false;
                PolicyCache.Save(_currentPolicy);
            }
            EdgePolicyManager.ClearPolicy(out _);
            _watchdog?.Dispose();
            _cloudClient?.Dispose();
            await base.StopAsync(cancellationToken);
        }
    }
}
