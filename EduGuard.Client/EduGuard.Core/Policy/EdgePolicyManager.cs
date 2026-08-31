using System;
using System.Collections.Generic;
using System.Runtime.Versioning;
using EduGuard.Core.Models;
using Microsoft.Win32;

namespace EduGuard.Core.Policy
{
    [SupportedOSPlatform("windows")]
    public static class EdgePolicyManager
    {
        private const string EdgePolicyBasePath = @"SOFTWARE\Policies\Microsoft\Edge";
        private const string UrlBlocklistSubKey = "URLBlocklist";
        private const string UrlAllowlistSubKey = "URLAllowlist";
        private const string ExtensionBlocklistSubKey = "ExtensionInstallBlocklist";

        /// <summary>
        /// 应用 Edge 浏览器白名单策略与加固项
        /// </summary>
        public static bool ApplyPolicy(PolicyRule policy, out string errorMessage)
        {
            errorMessage = string.Empty;
            bool success = false;
            var errors = new List<string>();

            // 1. 优先写入 HKLM (系统全局配置 - 管理员权限完全生效)
            try
            {
                using var lmBaseKey = Registry.LocalMachine.CreateSubKey(EdgePolicyBasePath, writable: true);
                if (lmBaseKey != null)
                {
                    WritePolicyToKey(lmBaseKey, policy);
                    success = true;
                }
            }
            catch (Exception ex)
            {
                errors.Add($"HKLM: {ex.Message}");
            }

            // 2. 补充写入 HKCU (当前用户配置)
            try
            {
                using var cuBaseKey = Registry.CurrentUser.CreateSubKey(EdgePolicyBasePath, writable: true);
                if (cuBaseKey != null)
                {
                    WritePolicyToKey(cuBaseKey, policy);
                    success = true;
                }
            }
            catch (Exception ex)
            {
                errors.Add($"HKCU: {ex.Message}");
            }

            if (!success)
            {
                errorMessage = "应用策略失败（权限不足），请右键【以管理员身份运行】: " + string.Join("; ", errors);
            }

            // 3. 系统级防篡改加固 (任务管理器与注册表编辑器)
            try
            {
                using var sysKey = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Policies\System", writable: true);
                if (sysKey != null)
                {
                    if (policy.DisableTaskManager)
                        sysKey.SetValue("DisableTaskMgr", 1, RegistryValueKind.DWord);
                    else
                        sysKey.DeleteValue("DisableTaskMgr", throwOnMissingValue: false);

                    if (policy.DisableRegedit)
                        sysKey.SetValue("DisableRegistryTools", 1, RegistryValueKind.DWord);
                    else
                        sysKey.DeleteValue("DisableRegistryTools", throwOnMissingValue: false);
                }
            }
            catch { }

            return success;
        }

        private static void WritePolicyToKey(RegistryKey baseKey, PolicyRule policy)
        {
            // 1. 设置白名单放行 URLAllowlist
            int validAllowCount = 0;
            using (var allowKey = baseKey.CreateSubKey(UrlAllowlistSubKey, writable: true))
            {
                ClearSubKeyValues(allowKey);
                int index = 1;
                if (policy.UrlAllowlist != null)
                {
                    foreach (var rawUrl in policy.UrlAllowlist)
                    {
                        var normalized = UrlFilterNormalizer.Normalize(rawUrl);
                        if (!string.IsNullOrWhiteSpace(normalized))
                        {
                            allowKey.SetValue(index.ToString(), normalized, RegistryValueKind.String);
                            index++;
                            validAllowCount++;
                        }
                    }
                }
            }

            // 2. 只有存在有效白名单时才设置全网拦截 URLBlocklist = ["*"]
            using (var blockKey = baseKey.CreateSubKey(UrlBlocklistSubKey, writable: true))
            {
                ClearSubKeyValues(blockKey);
                if (validAllowCount > 0)
                {
                    blockKey.SetValue("1", "*", RegistryValueKind.String);
                }
            }

            // 3. 开发者工具 (F12) 限制: 2 = 完全禁用
            baseKey.SetValue("DeveloperToolsAvailability", policy.DisableDevTools ? 2 : 0, RegistryValueKind.DWord);

            // 4. InPrivate 无痕模式: 1 = 强制禁用
            baseKey.SetValue("InPrivateModeAvailability", policy.DisableInPrivate ? 1 : 0, RegistryValueKind.DWord);

            // 5. 扩展安装黑名单: ["*"] 禁用安装任何扩展
            if (policy.DisableExtensions)
            {
                using var extKey = baseKey.CreateSubKey(ExtensionBlocklistSubKey, writable: true);
                ClearSubKeyValues(extKey);
                extKey.SetValue("1", "*", RegistryValueKind.String);
            }
            else
            {
                baseKey.DeleteSubKeyTree(ExtensionBlocklistSubKey, throwOnMissingSubKey: false);
            }

            // 6. 禁止新建 Edge 用户 Profile
            baseKey.SetValue("BrowserAddProfileEnabled", policy.DisableNewProfile ? 0 : 1, RegistryValueKind.DWord);

            // 7. 禁用 DoH (DNS-over-HTTPS) 加密防止绕过
            if (policy.DisableDnsOverHttps)
            {
                baseKey.SetValue("DnsOverHttpsMode", "off", RegistryValueKind.String);
            }
            else
            {
                baseKey.DeleteValue("DnsOverHttpsMode", throwOnMissingValue: false);
            }

            // 8. 禁用默认搜索推荐 (可选)
            baseKey.SetValue("DefaultSearchProviderEnabled", 0, RegistryValueKind.DWord);

            // 9. 禁用 Edge 内部任务管理器 (Shift+Esc)
            baseKey.SetValue("TaskManagerEnabled", 0, RegistryValueKind.DWord);
        }

        /// <summary>
        /// 清理 Edge 限制策略，恢复完全上网
        /// </summary>
        public static bool ClearPolicy(out string errorMessage)
        {
            errorMessage = string.Empty;
            bool success = true;

            // 1. 清理 HKCU
            try
            {
                using var cuBaseKey = Registry.CurrentUser.OpenSubKey(EdgePolicyBasePath, writable: true);
                if (cuBaseKey != null && !ClearKeyPolicies(cuBaseKey, out var cuErr))
                {
                    success = false;
                    errorMessage += $"HKCU清理不完整: {cuErr}; ";
                }
            }
            catch (Exception ex)
            {
                success = false;
                errorMessage += $"HKCU清理失败: {ex.Message}; ";
            }

            // 2. 清理 HKLM
            try
            {
                using var lmBaseKey = Registry.LocalMachine.OpenSubKey(EdgePolicyBasePath, writable: true);
                if (lmBaseKey != null)
                {
                    bool lmComplete = ClearKeyPolicies(lmBaseKey, out var lmErr);
                    // HKLM 清理不完整，或清理后 HKLM 仍处于阻断态，都必须判定为失败
                    if (!lmComplete || CheckEnforcedInHive(Registry.LocalMachine))
                    {
                        success = false;
                    }
                    if (!lmComplete)
                    {
                        errorMessage += $"HKLM清理不完整: {lmErr}; ";
                    }
                }
            }
            catch (Exception ex)
            {
                if (CheckEnforcedInHive(Registry.LocalMachine))
                {
                    success = false;
                }
                errorMessage += $"HKLM清理受限: {ex.Message}; ";
            }

            // 3. 清理系统任务管理器/注册表限制
            try
            {
                using var sysKey = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Policies\System", writable: true);
                if (sysKey != null)
                {
                    sysKey.DeleteValue("DisableTaskMgr", throwOnMissingValue: false);
                    sysKey.DeleteValue("DisableRegistryTools", throwOnMissingValue: false);
                }
            }
            catch { }

            return success;
        }

        /// <summary>
        /// 清理指定配置单元下的 Edge 策略项。
        /// 逐项独立捕获异常，但会把失败项汇总后通过返回值与 errorMessage 暴露，
        /// 避免"个别项删除失败却整体报告成功"。
        /// </summary>
        /// <returns>全部清理成功返回 true；存在失败项返回 false</returns>
        private static bool ClearKeyPolicies(RegistryKey baseKey, out string errorMessage)
        {
            var failed = new List<string>();

            void TryDeleteSubKey(string name)
            {
                try { baseKey.DeleteSubKeyTree(name, throwOnMissingSubKey: false); }
                catch (Exception ex) { failed.Add($"{name}({ex.Message})"); }
            }

            void TryDeleteValue(string name)
            {
                try { baseKey.DeleteValue(name, throwOnMissingValue: false); }
                catch (Exception ex) { failed.Add($"{name}({ex.Message})"); }
            }

            TryDeleteSubKey(UrlBlocklistSubKey);
            TryDeleteSubKey(UrlAllowlistSubKey);
            TryDeleteSubKey(ExtensionBlocklistSubKey);
            TryDeleteSubKey("RestoreOnStartupURLs");

            string[] valueNames = new[]
            {
                "DeveloperToolsAvailability",
                "InPrivateModeAvailability",
                "BrowserAddProfileEnabled",
                "DnsOverHttpsMode",
                "DefaultSearchProviderEnabled",
                "TaskManagerEnabled",
                "RestoreOnStartup",
                "HomepageLocation",
                "HomepageIsNewTabPage",
                "NewTabPageLocation"
            };
            foreach (var v in valueNames)
            {
                TryDeleteValue(v);
            }

            errorMessage = failed.Count > 0 ? string.Join(", ", failed) : string.Empty;
            return failed.Count == 0;
        }

        /// <summary>
        /// 获取当前生效的白名单列表
        /// </summary>
        public static List<string> GetCurrentAllowlist()
        {
            var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            
            // 读 HKCU
            ReadAllowlistFromHive(Registry.CurrentUser, result);
            // 读 HKLM
            ReadAllowlistFromHive(Registry.LocalMachine, result);

            return new List<string>(result);
        }

        private static void ReadAllowlistFromHive(RegistryKey rootKey, HashSet<string> result)
        {
            try
            {
                using var allowKey = rootKey.OpenSubKey($@"{EdgePolicyBasePath}\{UrlAllowlistSubKey}", writable: false);
                if (allowKey != null)
                {
                    var valueNames = allowKey.GetValueNames();
                    foreach (var name in valueNames)
                    {
                        var val = allowKey.GetValue(name)?.ToString();
                        if (!string.IsNullOrEmpty(val))
                        {
                            result.Add(val);
                        }
                    }
                }
            }
            catch { }
        }

        /// <summary>
        /// 检查当前是否已启用白名单管控
        /// </summary>
        public static bool IsPolicyEnforced()
        {
            // 检查 HKCU
            if (CheckEnforcedInHive(Registry.CurrentUser)) return true;
            // 检查 HKLM
            if (CheckEnforcedInHive(Registry.LocalMachine)) return true;
            return false;
        }

        private static bool CheckEnforcedInHive(RegistryKey rootKey)
        {
            try
            {
                using var blockKey = rootKey.OpenSubKey($@"{EdgePolicyBasePath}\{UrlBlocklistSubKey}", writable: false);
                if (blockKey == null) return false;

                var val = blockKey.GetValue("1")?.ToString();
                if (val != "*") return false;

                // 存在全网阻断但放行列表为空时，不视为"管控已生效"：
                // 该状态会让学生机彻底断网，必须交由上层按异常处理，而不是被自愈循环持续维持。
                var allowlist = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                ReadAllowlistFromHive(rootKey, allowlist);
                return allowlist.Count > 0;
            }
            catch { }
            return false;
        }

        private static void ClearSubKeyValues(RegistryKey key)
        {
            var names = key.GetValueNames();
            foreach (var name in names)
            {
                key.DeleteValue(name, throwOnMissingValue: false);
            }
        }
    }
}
