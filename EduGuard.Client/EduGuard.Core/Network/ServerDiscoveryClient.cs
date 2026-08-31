using System;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace EduGuard.Core.Network
{
    public class ServerDiscoveryClient
    {
        private const int BroadcastPort = 3001;

        /// <summary>
        /// 异步在局域网内嗅探教师端 UDP 广播，超时时间默认为 3 秒
        /// </summary>
        public static async Task<string?> DiscoverTeacherServerAsync(int timeoutMs = 3000, CancellationToken ct = default)
        {
            try
            {
                using var udpClient = new UdpClient();
                udpClient.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                udpClient.Client.Bind(new IPEndPoint(IPAddress.Any, BroadcastPort));

                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(timeoutMs);

                var receiveTask = udpClient.ReceiveAsync(cts.Token).AsTask();
                var result = await receiveTask;

                var jsonStr = Encoding.UTF8.GetString(result.Buffer);
                using var doc = JsonDocument.Parse(jsonStr);
                var root = doc.RootElement;

                if (root.TryGetProperty("app", out var appElem) && appElem.GetString() == "EduGuard")
                {
                    int wsPort = 3000;
                    if (root.TryGetProperty("wsPort", out var portElem))
                    {
                        wsPort = portElem.GetInt32();
                    }

                    string teacherIp = result.RemoteEndPoint.Address.ToString();
                    // 处理 IPv4 映射
                    if (teacherIp.StartsWith("::ffff:"))
                    {
                        teacherIp = teacherIp.Substring(7);
                    }

                    return $"ws://{teacherIp}:{wsPort}/ws/client";
                }
            }
            catch
            {
                // 超时或无广播
            }

            return null;
        }
    }
}
