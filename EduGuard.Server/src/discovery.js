const dgram = require('dgram');

class ServerDiscovery {
  constructor(wsPort = 3000, broadcastPort = 3001) {
    this.wsPort = wsPort;
    this.broadcastPort = broadcastPort;
    this.socket = null;
    this.intervalId = null;
  }

  start() {
    this.stop();
    try {
      this.socket = dgram.createSocket({ type: 'udp4', reuseAddr: true });

      this.socket.on('error', (err) => {
        console.error(`[UDP 广播] 异常: ${err.message}`);
      });

      this.socket.bind(() => {
        try {
          this.socket.setBroadcast(true);
          console.log(`[UDP 广播] 自动发现信标服务已在端口 ${this.broadcastPort} 启动`);
          
          this.intervalId = setInterval(() => {
            this.sendBeacon();
          }, 2500);
        } catch (e) {
          console.error(`[UDP 广播] 启动失败: ${e.message}`);
        }
      });
    } catch (e) {
      console.error(`[UDP 广播] 初始化错误: ${e.message}`);
    }
  }

  sendBeacon() {
    if (!this.socket) return;
    const message = JSON.stringify({
      app: 'EduGuard',
      type: 'discovery_beacon',
      wsPort: this.wsPort,
      timestamp: Date.now()
    });

    const buf = Buffer.from(message);
    this.socket.send(buf, 0, buf.length, this.broadcastPort, '255.255.255.255', (err) => {
      if (err && err.code !== 'ENETUNREACH' && err.code !== 'EHOSTUNREACH') {
        console.error('[UDP 广播信标] 发送异常:', err.message);
      }
    });
  }

  stop() {
    if (this.intervalId) {
      clearInterval(this.intervalId);
      this.intervalId = null;
    }
    if (this.socket) {
      try { this.socket.close(); } catch (e) {}
      this.socket = null;
    }
  }
}

module.exports = ServerDiscovery;
