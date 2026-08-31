using System;
using System.Collections.Generic;
using System.Text.Json.Serialization;

namespace EduGuard.Core.Models
{
    public class PolicyRule
    {
        [JsonPropertyName("id")]
        public string Id { get; set; } = "default";

        [JsonPropertyName("name")]
        public string Name { get; set; } = "默认学习白名单";

        [JsonPropertyName("description")]
        public string Description { get; set; } = string.Empty;

        [JsonPropertyName("isActive")]
        public bool IsActive { get; set; } = true;

        [JsonPropertyName("urlAllowlist")]
        public List<string> UrlAllowlist { get; set; } = new();

        [JsonPropertyName("processBlacklist")]
        public List<string> ProcessBlacklist { get; set; } = new()
        {
            "chrome", "firefox", "opera", "brave", "360chrome", "360se",
            "sogouexplorer", "qqbrowser", "2345explorer", "steam", "epicgameslauncher", "wegame"
        };

        [JsonPropertyName("disableDevTools")]
        public bool DisableDevTools { get; set; } = true;

        [JsonPropertyName("disableInPrivate")]
        public bool DisableInPrivate { get; set; } = true;

        [JsonPropertyName("disableExtensions")]
        public bool DisableExtensions { get; set; } = true;

        [JsonPropertyName("disableNewProfile")]
        public bool DisableNewProfile { get; set; } = true;

        [JsonPropertyName("disableDnsOverHttps")]
        public bool DisableDnsOverHttps { get; set; } = true;

        [JsonPropertyName("disableTaskManager")]
        public bool DisableTaskManager { get; set; } = false;

        [JsonPropertyName("disableRegedit")]
        public bool DisableRegedit { get; set; } = false;

        [JsonPropertyName("updatedAt")]
        public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
    }

    public class DeviceStatus
    {
        [JsonPropertyName("machineId")]
        public string MachineId { get; set; } = Environment.MachineName;

        [JsonPropertyName("hostname")]
        public string Hostname { get; set; } = Environment.MachineName;

        [JsonPropertyName("ipAddress")]
        public string IpAddress { get; set; } = "127.0.0.1";

        [JsonPropertyName("osVersion")]
        public string OsVersion { get; set; } = Environment.OSVersion.ToString();

        [JsonPropertyName("isPolicyEnforced")]
        public bool IsPolicyEnforced { get; set; }

        [JsonPropertyName("currentPolicyId")]
        public string CurrentPolicyId { get; set; } = string.Empty;

        [JsonPropertyName("currentPolicyName")]
        public string CurrentPolicyName { get; set; } = string.Empty;

        [JsonPropertyName("lastHeartbeat")]
        public DateTime LastHeartbeat { get; set; } = DateTime.UtcNow;
    }

    public class WsMessage
    {
        [JsonPropertyName("type")]
        public string Type { get; set; } = string.Empty; // "register", "heartbeat", "policy_push", "policy_ack", "command"

        [JsonPropertyName("payload")]
        public object? Payload { get; set; }

        [JsonPropertyName("messageId")]
        public string MessageId { get; set; } = Guid.NewGuid().ToString("N");

        [JsonPropertyName("timestamp")]
        public DateTime Timestamp { get; set; } = DateTime.UtcNow;
    }
}
