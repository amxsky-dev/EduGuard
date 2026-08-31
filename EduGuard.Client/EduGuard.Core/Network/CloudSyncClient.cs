using System;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using EduGuard.Core.Models;

namespace EduGuard.Core.Network
{
    public class CloudSyncClient : IDisposable
    {
        private string _serverWsUrl;
        private ClientWebSocket? _ws;
        private CancellationTokenSource? _cts;
        private Task? _receiveLoopTask;
        private Task? _heartbeatLoopTask;
        private readonly JsonSerializerOptions _jsonOptions = new() { PropertyNameCaseInsensitive = true };

        public bool IsConnected => _ws != null && _ws.State == WebSocketState.Open;
        public string ServerWsUrl => _serverWsUrl;

        public event Action<PolicyRule>? PolicyReceived;
        public event Action? PolicyCleared;
        public event Action<string>? RemoteCommandReceived;
        public event Action<string>? BroadcastNoticeReceived;
        public event Action<string>? AdminPasswordUpdated;
        public event Action? Connected;
        public event Action? Disconnected;
        public event Action<string>? LogMessage;

        public CloudSyncClient(string serverWsUrl = "ws://localhost:3000/ws/client")
        {
            _serverWsUrl = serverWsUrl;
        }

        public void UpdateServerUrl(string newUrl)
        {
            _serverWsUrl = newUrl;
        }

        public void Start()
        {
            Stop();
            _cts = new CancellationTokenSource();
            _receiveLoopTask = Task.Run(() => ConnectionManagerLoop(_cts.Token));
        }

        public void Stop()
        {
            if (_cts != null)
            {
                _cts.Cancel();
                try
                {
                    if (_ws != null && _ws.State == WebSocketState.Open)
                    {
                        _ws.CloseAsync(WebSocketCloseStatus.NormalClosure, "Client stopping", CancellationToken.None).Wait(1000);
                    }
                }
                catch { }

                _cts.Dispose();
                _cts = null;
            }
        }

        private async Task ConnectionManagerLoop(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    LogMessage?.Invoke($"正在连接教师端管理中心: {_serverWsUrl} ...");
                    _ws = new ClientWebSocket();
                    _ws.Options.KeepAliveInterval = TimeSpan.FromSeconds(15);

                    using var connectCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    connectCts.CancelAfter(TimeSpan.FromSeconds(4));

                    await _ws.ConnectAsync(new Uri(_serverWsUrl), connectCts.Token);

                    LogMessage?.Invoke("已成功建立与教师端的 WebSocket 实时长连接！");
                    Connected?.Invoke();

                    // 发送注册信息
                    await SendRegisterAsync(ct);

                    // 启动心跳循环
                    _heartbeatLoopTask = Task.Run(() => HeartbeatLoop(ct), ct);

                    // 接收云端推送
                    await ReceiveLoop(ct);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    LogMessage?.Invoke($"教师端连接断开: {ex.Message}，正在自动重连...");
                    Disconnected?.Invoke();
                }
                finally
                {
                    _ws?.Dispose();
                    _ws = null;
                }

                try
                {
                    await Task.Delay(2500, ct);
                }
                catch (TaskCanceledException)
                {
                    break;
                }
            }
        }

        private async Task SendRegisterAsync(CancellationToken ct)
        {
            var device = new DeviceStatus
            {
                MachineId = Environment.MachineName,
                Hostname = Environment.MachineName,
                IpAddress = GetLocalIpAddress(),
                OsVersion = Environment.OSVersion.ToString(),
                IsPolicyEnforced = Policy.EdgePolicyManager.IsPolicyEnforced(),
                LastHeartbeat = DateTime.UtcNow
            };

            var msg = new WsMessage
            {
                Type = "register",
                Payload = device
            };

            await SendMessageAsync(msg, ct);
        }

        private async Task HeartbeatLoop(CancellationToken ct)
        {
            while (!ct.IsCancellationRequested && IsConnected)
            {
                try
                {
                    var msg = new WsMessage
                    {
                        Type = "heartbeat",
                        Payload = new
                        {
                            machineId = Environment.MachineName,
                            isPolicyEnforced = Policy.EdgePolicyManager.IsPolicyEnforced(),
                            timestamp = DateTime.UtcNow
                        }
                    };
                    await SendMessageAsync(msg, ct);
                    await Task.Delay(10000, ct);
                }
                catch
                {
                    break;
                }
            }
        }

        private const int MaxMessageBytes = 5 * 1024 * 1024;   // 单条消息上限 5MB

        private async Task ReceiveLoop(CancellationToken ct)
        {
            var buffer = new byte[8192];
            while (!ct.IsCancellationRequested && IsConnected)
            {
                using var ms = new MemoryStream();
                WebSocketReceiveResult result;
                bool oversized = false;
                do
                {
                    result = await _ws!.ReceiveAsync(new ArraySegment<byte>(buffer), ct);
                    if (result.MessageType == WebSocketMessageType.Close)
                    {
                        LogMessage?.Invoke("教师端主动关闭了连接。");
                        return;
                    }
                    if (!oversized)
                    {
                        ms.Write(buffer, 0, result.Count);
                        if (ms.Length > MaxMessageBytes)
                        {
                            oversized = true;
                            LogMessage?.Invoke($"接收到的消息超过 {MaxMessageBytes / 1024 / 1024}MB 上限，已丢弃以防内存溢出。");
                        }
                    }
                    // 超限时仍需读到本条消息的 EndOfMessage，把剩余分片排空：
                    // 否则残留分片会被当作下一条消息的开头，导致后续消息持续解析失败。
                } while (!result.EndOfMessage);

                if (!oversized && ms.Length > 0)
                {
                    ms.Seek(0, SeekOrigin.Begin);
                    var jsonStr = Encoding.UTF8.GetString(ms.ToArray());
                    HandleIncomingMessage(jsonStr);
                }
            }
        }

        private void HandleIncomingMessage(string jsonStr)
        {
            try
            {
                using var doc = JsonDocument.Parse(jsonStr);
                var root = doc.RootElement;
                if (!root.TryGetProperty("type", out var typeElem)) return;

                var type = typeElem.GetString();
                LogMessage?.Invoke($"收到教师端指令: {type}");

                if (type == "policy_push" && root.TryGetProperty("payload", out var payloadElem))
                {
                    var policy = JsonSerializer.Deserialize<PolicyRule>(payloadElem.GetRawText(), _jsonOptions);
                    if (policy != null)
                    {
                        PolicyReceived?.Invoke(policy);
                    }
                }
                else if (type == "policy_clear")
                {
                    PolicyCleared?.Invoke();
                }
                else if (type == "remote_command" && root.TryGetProperty("command", out var cmdElem))
                {
                    var cmd = cmdElem.GetString();
                    if (!string.IsNullOrEmpty(cmd))
                    {
                        RemoteCommandReceived?.Invoke(cmd);
                    }
                }
                else if (type == "broadcast_notice" && root.TryGetProperty("message", out var msgElem))
                {
                    var notice = msgElem.GetString();
                    if (!string.IsNullOrEmpty(notice))
                    {
                        BroadcastNoticeReceived?.Invoke(notice);
                    }
                }
                else if (type == "update_admin_password" && root.TryGetProperty("adminPassword", out var pwdElem))
                {
                    var newPwd = pwdElem.GetString();
                    if (!string.IsNullOrEmpty(newPwd))
                    {
                        AdminPasswordUpdated?.Invoke(newPwd);
                    }
                }
            }
            catch (Exception ex)
            {
                LogMessage?.Invoke($"解析教师端指令异常: {ex.Message}");
            }
        }

        public async Task SendMessageAsync(WsMessage message, CancellationToken ct = default)
        {
            if (!IsConnected) return;

            try
            {
                var json = JsonSerializer.Serialize(message, _jsonOptions);
                var bytes = Encoding.UTF8.GetBytes(json);
                await _ws!.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, ct);
            }
            catch (Exception ex)
            {
                LogMessage?.Invoke($"发送消息失败: {ex.Message}");
            }
        }

        private static string GetLocalIpAddress()
        {
            try
            {
                using var socket = new System.Net.Sockets.Socket(System.Net.Sockets.AddressFamily.InterNetwork, System.Net.Sockets.SocketType.Dgram, 0);
                socket.Connect("8.8.8.8", 65530);
                var endPoint = socket.LocalEndPoint as System.Net.IPEndPoint;
                return endPoint?.Address.ToString() ?? "127.0.0.1";
            }
            catch
            {
                return "127.0.0.1";
            }
        }

        public void Dispose()
        {
            Stop();
        }
    }
}
