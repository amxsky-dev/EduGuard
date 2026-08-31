using System;
using System.IO;
using System.Text.Json;
using EduGuard.Core.Models;

namespace EduGuard.Core.Security
{
    public static class PolicyCache
    {
        private static readonly string CacheDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            "EduGuard"
        );
        private static readonly string CacheFilePath = Path.Combine(CacheDirectory, "policy_cache.json");

        private static readonly JsonSerializerOptions JsonOptions = new()
        {
            WriteIndented = true,
            PropertyNameCaseInsensitive = true
        };

        public static void Save(PolicyRule policy)
        {
            try
            {
                if (!Directory.Exists(CacheDirectory))
                {
                    Directory.CreateDirectory(CacheDirectory);
                }

                var json = JsonSerializer.Serialize(policy, JsonOptions);
                File.WriteAllText(CacheFilePath, json);
            }
            catch { }
        }

        public static PolicyRule? Load()
        {
            try
            {
                if (File.Exists(CacheFilePath))
                {
                    var json = File.ReadAllText(CacheFilePath);
                    return JsonSerializer.Deserialize<PolicyRule>(json, JsonOptions);
                }
            }
            catch { }
            return null;
        }

        public static PolicyRule GetDefaultFallbackPolicy()
        {
            return new PolicyRule
            {
                Id = "offline_default",
                Name = "离线应急学习白名单",
                Description = "断网时自动应用的本地安全白名单",
                IsActive = false,
                UrlAllowlist = new()
                {
                    "smartedu.cn",
                    "icourse163.org",
                    "zhihuishu.com",
                    "mooc.cn",
                    "xuetangx.com",
                    "alicdn.com",
                    "bdstatic.com",
                    "qq.com"
                },
                ProcessBlacklist = new()
                {
                    "chrome", "firefox", "opera", "brave", "360chrome", "360se",
                    "sogouexplorer", "qqbrowser", "2345explorer", "steam", "epicgameslauncher", "wegame"
                },
                DisableDevTools = true,
                DisableInPrivate = true,
                DisableExtensions = true,
                DisableNewProfile = true,
                DisableDnsOverHttps = true,
                UpdatedAt = DateTime.UtcNow
            };
        }
    }
}
