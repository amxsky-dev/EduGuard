using System;
using System.Text.RegularExpressions;

namespace EduGuard.Core.Policy
{
    /// <summary>
    /// Microsoft Edge / Chromium URLFilter 格式规范化工具
    /// Edge URLAllowlist 规范：
    /// 1. 域名及其所有子域名：直接写 `example.com` 或 `https://example.com`（自动包含 *.example.com）
    /// 2. 不支持在域名或路径中使用非法的通配符 `*`（如 `*.example.com` 或 `example.com/*` 会导致 Edge 解析语法错误并丢弃放行）
    /// </summary>
    public static class UrlFilterNormalizer
    {
        public static string Normalize(string input)
        {
            if (string.IsNullOrWhiteSpace(input)) return string.Empty;

            var pattern = input.Trim();

            // 1. 如果以 *. 开头或包含 ://*. ，去掉 *.
            // 例如 https://*.smartedu.cn/* -> https://smartedu.cn
            pattern = Regex.Replace(pattern, @"^(\w+://)\*\.", "$1");
            pattern = Regex.Replace(pattern, @"^\*\.", "");

            // 2. 去除末尾多余的通配符与斜杠（Edge 路径默认就是前缀匹配）
            // 例如 smartedu.cn/* -> smartedu.cn
            // 例如 smartedu.cn/video/* -> smartedu.cn/video
            while (pattern.EndsWith("/*"))
            {
                pattern = pattern.Substring(0, pattern.Length - 2);
            }
            while (pattern.EndsWith("*") && !pattern.Equals("*"))
            {
                pattern = pattern.Substring(0, pattern.Length - 1);
            }
            while (pattern.EndsWith("/") && pattern.Contains("://") && pattern.IndexOf('/', pattern.IndexOf("://") + 3) == pattern.Length - 1)
            {
                // 如果只是根路径如 https://smartedu.cn/ -> https://smartedu.cn
                pattern = pattern.TrimEnd('/');
            }

            return pattern;
        }
    }
}
