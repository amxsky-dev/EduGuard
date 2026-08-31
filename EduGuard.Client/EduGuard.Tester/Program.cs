using System;
using System.Collections.Generic;
using System.Threading;
using EduGuard.Core.Models;
using EduGuard.Core.Network;
using EduGuard.Core.Policy;
using EduGuard.Core.Security;

namespace EduGuard.Tester
{
    internal class Program
    {
        private static ProcessWatchdog? _watchdog;
        private static CloudSyncClient? _cloudClient;

        static void Main(string[] args)
        {
            Console.OutputEncoding = System.Text.Encoding.UTF8;

            if (args.Length > 0 && args[0].Equals("--clear", StringComparison.OrdinalIgnoreCase))
            {
                ClearPolicy();
                return;
            }
            if (args.Length > 0 && args[0].Equals("--apply", StringComparison.OrdinalIgnoreCase))
            {
                ApplySamplePolicy();
                return;
            }

            Console.Title = "EduGuard 客户端诊断与策略测试工具";

            while (true)
            {
                Console.ForegroundColor = ConsoleColor.Cyan;
                Console.WriteLine("=================================================");
                Console.WriteLine("    EduGuard 机房学生 Edge 学习专线上网管控系统  ");
                Console.WriteLine("=================================================");
                Console.ResetColor();

                bool isEnforced = EdgePolicyManager.IsPolicyEnforced();
                Console.Write("当前管控状态: ");
                if (isEnforced)
                {
                    Console.ForegroundColor = ConsoleColor.Green;
                    Console.WriteLine("[已开启白名单管控]");
                }
                else
                {
                    Console.ForegroundColor = ConsoleColor.Yellow;
                    Console.WriteLine("[未管控 / 自由上网模式]");
                }
                Console.ResetColor();

                Console.WriteLine("\n请选择操作:");
                Console.WriteLine(" 1. 开启学习白名单专线 (下发国家智慧教育/MOOC白名单，禁用F12/无痕/扩展)");
                Console.WriteLine(" 2. 解除所有上网限制 (恢复正常自由上网)");
                Console.WriteLine(" 3. 查看当前 Edge 注册表策略与已放行白名单列表");
                Console.WriteLine(" 4. 开启非受信任进程看门狗扫描 (自动拦截第三方浏览器与游戏)");
                Console.WriteLine(" 5. 停止非受信任进程看门狗");
                Console.WriteLine(" 6. 启动云端实时同步客户端 (连接 Node.js 控制台)");
                Console.WriteLine(" 0. 退出");
                Console.Write("\n请输入选项 (0-6): ");

                var input = Console.ReadLine()?.Trim();
                Console.WriteLine();

                switch (input)
                {
                    case "1":
                        ApplySamplePolicy();
                        break;
                    case "2":
                        ClearPolicy();
                        break;
                    case "3":
                        ViewPolicyStatus();
                        break;
                    case "4":
                        StartWatchdog();
                        break;
                    case "5":
                        StopWatchdog();
                        break;
                    case "6":
                        StartCloudSync();
                        break;
                    case "0":
                        _watchdog?.Dispose();
                        _cloudClient?.Dispose();
                        return;
                    default:
                        Console.ForegroundColor = ConsoleColor.Red;
                        Console.WriteLine("无效选项，请重新输入！");
                        Console.ResetColor();
                        break;
                }

                Console.WriteLine("\n按任意键继续...");
                Console.ReadKey(true);
                Console.Clear();
            }
        }

        private static void ApplySamplePolicy()
        {
            var sample = new PolicyRule
            {
                Id = "pol_demo_01",
                Name = "示范课学习白名单",
                Description = "包含国家智慧教育平台、中国大学MOOC、学堂在线等主流学习平台及资源依赖",
                UrlAllowlist = new List<string>
                {
                    "smartedu.cn",
                    "icourse163.org",
                    "zhihuishu.com",
                    "mooc.cn",
                    "xuetangx.com",
                    "bilibili.com/video", // 允许特定教学视频路径
                    "alicdn.com",          // 静态CDN
                    "bdstatic.com",        // 静态CDN
                    "qq.com",              // 认证依赖
                    "volces.com"           // 视频CDN
                },
                DisableDevTools = true,
                DisableInPrivate = true,
                DisableExtensions = true,
                DisableNewProfile = true,
                DisableDnsOverHttps = true
            };

            Console.WriteLine("正在向注册表 HKLM\\SOFTWARE\\Policies\\Microsoft\\Edge 注入策略...");
            if (EdgePolicyManager.ApplyPolicy(sample, out string error))
            {
                PolicyCache.Save(sample);
                Console.ForegroundColor = ConsoleColor.Green;
                Console.WriteLine("✅ 策略已成功应用！");
                Console.WriteLine("已启用功能：");
                Console.WriteLine(" - 全网阻断 (URLBlocklist: [*])");
                Console.WriteLine($" - 放行学习网址: {sample.UrlAllowlist.Count} 条");
                Console.WriteLine(" - 禁用 F12 开发者工具");
                Console.WriteLine(" - 禁用 InPrivate 无痕模式");
                Console.WriteLine(" - 禁用第三方插件安装");
                Console.WriteLine(" - 禁用多 Profile 配置");
                Console.WriteLine("\n提示：请打开或刷新 Microsoft Edge 浏览器进行验证！");
                Console.ResetColor();
            }
            else
            {
                Console.ForegroundColor = ConsoleColor.Red;
                Console.WriteLine("❌ 策略应用失败: " + error);
                Console.WriteLine("提示：请确保以【管理员身份运行 (Run as Administrator)】！");
                Console.ResetColor();
            }
        }

        private static void ClearPolicy()
        {
            Console.WriteLine("正在清理注册表 Edge 限制策略...");
            if (EdgePolicyManager.ClearPolicy(out string error))
            {
                Console.ForegroundColor = ConsoleColor.Green;
                Console.WriteLine("✅ 已成功解除所有限制，Edge 浏览器已恢复正常全网访问！");
                Console.ResetColor();
            }
            else
            {
                Console.ForegroundColor = ConsoleColor.Red;
                Console.WriteLine("❌ 清理失败: " + error);
                Console.ResetColor();
            }
        }

        private static void ViewPolicyStatus()
        {
            bool enforced = EdgePolicyManager.IsPolicyEnforced();
            var allowlist = EdgePolicyManager.GetCurrentAllowlist();

            Console.ForegroundColor = ConsoleColor.Cyan;
            Console.WriteLine("--- 当前 Edge 注册表策略状态 ---");
            Console.ResetColor();
            Console.WriteLine($"全网拦截激活状态: {(enforced ? "已启用 (拦截全部未放行网页)" : "未启用 (全网自由访问)")}");
            Console.WriteLine($"当前已放行白名单数量: {allowlist.Count}");

            if (allowlist.Count > 0)
            {
                Console.WriteLine("\n放行网址清单:");
                for (int i = 0; i < allowlist.Count; i++)
                {
                    Console.WriteLine($" [{i + 1}] {allowlist[i]}");
                }
            }
        }

        private static void StartWatchdog()
        {
            _watchdog ??= new ProcessWatchdog(1000);
            _watchdog.ProcessBlocked += (procName, pid) =>
            {
                Console.ForegroundColor = ConsoleColor.Red;
                Console.WriteLine($"[看门狗拦截] 检测到非受信任进程: {procName} (PID: {pid})，已被强制终止！");
                Console.ResetColor();
            };

            var blacklist = new List<string> { "chrome", "firefox", "opera", "brave", "360chrome", "360se", "steam" };
            _watchdog.Start(blacklist);

            Console.ForegroundColor = ConsoleColor.Green;
            Console.WriteLine("✅ 进程看门狗已启动！正在后台持续扫描非法浏览器与娱乐进程...");
            Console.ResetColor();
        }

        private static void StopWatchdog()
        {
            if (_watchdog != null)
            {
                _watchdog.Stop();
                Console.ForegroundColor = ConsoleColor.Yellow;
                Console.WriteLine("看门狗已停止。");
                Console.ResetColor();
            }
            else
            {
                Console.WriteLine("看门狗未运行。");
            }
        }

        private static void StartCloudSync()
        {
            Console.Write("请输入云端服务 WebSocket 地址 (默认 ws://localhost:3000/ws/client): ");
            var url = Console.ReadLine()?.Trim();
            if (string.IsNullOrWhiteSpace(url))
            {
                url = "ws://localhost:3000/ws/client";
            }

            _cloudClient?.Dispose();
            _cloudClient = new CloudSyncClient(url);

            _cloudClient.LogMessage += msg =>
            {
                Console.ForegroundColor = ConsoleColor.DarkGray;
                Console.WriteLine($"[CloudSync] {msg}");
                Console.ResetColor();
            };

            _cloudClient.PolicyReceived += policy =>
            {
                Console.ForegroundColor = ConsoleColor.Green;
                Console.WriteLine($"\n[云端下发] 收到新策略: {policy.Name}，正在应用...");
                Console.ResetColor();

                if (EdgePolicyManager.ApplyPolicy(policy, out string err))
                {
                    PolicyCache.Save(policy);
                    Console.ForegroundColor = ConsoleColor.Green;
                    Console.WriteLine($"[云端下发] 策略 {policy.Name} 已成功应用至 Edge！");
                    Console.ResetColor();
                }
                else
                {
                    Console.ForegroundColor = ConsoleColor.Red;
                    Console.WriteLine($"[云端下发] 策略应用失败: {err}");
                    Console.ResetColor();
                }
            };

            _cloudClient.PolicyCleared += () =>
            {
                Console.ForegroundColor = ConsoleColor.Yellow;
                Console.WriteLine("\n[云端指令] 收到解除限制指令，正在还原...");
                Console.ResetColor();
                EdgePolicyManager.ClearPolicy(out _);
            };

            _cloudClient.Start();
            Console.ForegroundColor = ConsoleColor.Green;
            Console.WriteLine($"✅ 已启动云端同步客户端，正在连接 {url} ...");
            Console.ResetColor();
        }
    }
}
