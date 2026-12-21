using System;
using System.IO;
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
        // volatile：_ws 由连接循环线程赋值/置空，心跳线程与 UI 线程都会读取（IsConnected / Stop），
        // 需要保证跨线程可见性，避免读到半更新的引用
        private volatile ClientWebSocket? _ws;
        private CancellationTokenSource? _cts;
        private Task? _receiveLoopTask;
        private Task? _heartbeatLoopTask;
        private readonly JsonSerializerOptions _jsonOptions = new() { PropertyNameCaseInsensitive = true };
        // ClientWebSocket 不允许并发 SendAsync（心跳、注册与送达回执可能同时发送），用信号量串行化
        private readonly SemaphoreSlim _sendLock = new(1, 1);

        // 重连退避：教师端长时间不可达时避免固定 2.5 秒空转重试，指数退避到上限后保持
        private int _reconnectDelayMs = 2500;
        private const int InitialReconnectDelayMs = 2500;
        private const int MaxReconnectDelayMs = 30000;

        // 持久设备标识：机房克隆镜像的计算机名经常重复，直接用机器名做 machineId 会导致
        // 教师端设备记录互相覆盖（后注册者顶掉前者，在线台数少算、状态互相干扰）。
        // 改用首次运行时生成并保存在 ProgramData 的 GUID；机器名仍通过 hostname 上报，仅用于显示。
        private static readonly string DeviceId = LoadOrCreateDeviceId();

        private static string LoadOrCreateDeviceId()
        {
            try
            {
                var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "EduGuard");
                var path = Path.Combine(dir, "device_id.txt");
                if (File.Exists(path))
                {
                    var existing = File.ReadAllText(path).Trim();
                    if (existing.Length == 32 && Guid.TryParse(existing, out _)) return existing;
                }
                Directory.CreateDirectory(dir);
                var id = Guid.NewGuid().ToString("N");
                File.WriteAllText(path, id);
                return id;
            }
            catch
            {
                // ProgramData 不可写（标准用户首次运行等）时退化为进程内固定 ID：
                // 至少保证本次会话内 register 与 heartbeat 上报同一标识，不会自我覆盖
                return Guid.NewGuid().ToString("N");
            }
        }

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

                    // 连接成功：复位重连退避
                    _reconnectDelayMs = InitialReconnectDelayMs;

                    LogMessage?.Invoke("已成功建立与教师端的 WebSocket 实时长连接！");
                    Connected?.Invoke();

                    // 发送注册信息
                    await SendRegisterAsync(ct);

                    // 每条连接使用独立的心跳取消源：连接断开后立即停掉本次连接的心跳循环。
                    // 不能复用客户端级 ct —— 否则旧心跳循环在重连后因 IsConnected 重新为真而继续存活，
                    // 每重连一次就多一条并行心跳，还会并发 SendAsync 报错。
                    var connCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                    _heartbeatLoopTask = Task.Run(() => HeartbeatLoop(connCts.Token), connCts.Token);

                    try
                    {
                        // 接收云端推送
                        await ReceiveLoop(ct);
                    }
                    finally
                    {
                        try { connCts.Cancel(); } catch { }
                        var hb = _heartbeatLoopTask;
                        if (hb != null)
                        {
                            // 等心跳任务退出后再释放 CTS，避免 Task.Delay 仍在注册回调时 CTS 已被 Dispose
                            _ = hb.ContinueWith(_ => { try { connCts.Dispose(); } catch { } }, TaskScheduler.Default);
                        }
                        else
                        {
                            try { connCts.Dispose(); } catch { }
                        }
                    }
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
                    // 指数退避（含首次 2.5 秒），教师端持续不可达时最多拉长到 30 秒一档
                    var delay = _reconnectDelayMs;
                    _reconnectDelayMs = Math.Min(_reconnectDelayMs * 2, MaxReconnectDelayMs);
                    await Task.Delay(delay, ct);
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
                MachineId = DeviceId,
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
                            machineId = DeviceId,
                            isPolicyEnforced = Policy.EdgePolicyManager.IsPolicyEnforced(),
                            timestamp = DateTime.UtcNow
                        }
                    };
                    await SendMessageAsync(msg, ct);
                    await Task.Delay(10000, ct);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
                catch (Exception ex)
                {
                    LogMessage?.Invoke($"心跳发送异常: {ex.Message}");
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
                    var ws = _ws;
                    if (ws == null || ws.State != WebSocketState.Open) return;
                    result = await ws.ReceiveAsync(new ArraySegment<byte>(buffer), ct);
                    if (result.MessageType == WebSocketMessageType.Close)
                    {
                        LogMessage?.Invoke("教师端主动关闭了连接。");
                        Disconnected?.Invoke();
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
                else if (type == "broadcast_notice" && root.TryGetProperty("message", out var noticeElem))
                {
                    var notice = noticeElem.GetString();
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

                // 送达回执：告知教师端本机已收到该条指令，用于统计真实送达台数
                if (root.TryGetProperty("messageId", out var midElem) && midElem.ValueKind == JsonValueKind.String)
                {
                    var mid = midElem.GetString();
                    if (!string.IsNullOrEmpty(mid))
                    {
                        _ = SendAckAsync(mid);
                    }
                }
            }
            catch (Exception ex)
            {
                LogMessage?.Invoke($"解析消息失败: {ex.Message}");
            }
        }

        private async Task SendAckAsync(string ackMessageId)
        {
            try
            {
                await SendMessageAsync(new WsMessage
                {
                    Type = "ack",
                    Payload = new { ackMessageId }
                });
            }
            catch { }
        }

        public async Task SendMessageAsync(WsMessage message, CancellationToken ct = default)
        {
            var ws = _ws;
            if (ws == null || ws.State != WebSocketState.Open) return;

            try
            {
                var json = JsonSerializer.Serialize(message, _jsonOptions);
                var bytes = Encoding.UTF8.GetBytes(json);
                await _sendLock.WaitAsync(ct);
                try
                {
                    if (ws.State != WebSocketState.Open) return;
                    await ws.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, ct);
                }
                finally
                {
                    _sendLock.Release();
                }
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
