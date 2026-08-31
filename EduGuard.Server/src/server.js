const http = require('http');
const path = require('path');
const express = require('express');
const { WebSocketServer } = require('ws');
const cors = require('cors');
const store = require('./store');

const app = express();
const server = http.createServer(app);
const wss = new WebSocketServer({ server, path: '/ws/client' });

app.use(cors());
app.use(express.json());
app.use(express.static(path.join(__dirname, 'public')));

// 广播消息给所有在线学生端
function broadcast(message) {
  const json = typeof message === 'string' ? message : JSON.stringify(message);
  let count = 0;
  for (const dev of store.devices.values()) {
    if (dev.online && dev.ws && dev.ws.readyState === 1) { // 1 = OPEN
      try {
        dev.ws.send(json);
        count++;
      } catch (e) {
        console.error('发送客户端失败:', e.message);
      }
    }
  }
  return count;
}

// WebSocket 连接处理
wss.on('connection', (ws, req) => {
  const clientIp = req.socket.remoteAddress;
  console.log(`[WebSocket] 新客户端建立连接: ${clientIp}`);

  ws.on('message', (data) => {
    try {
      const msg = JSON.parse(data.toString());
      if (msg.type === 'register') {
        const payload = msg.payload || {};
        store.upsertDevice(payload, ws);
        store.addLog('学生机上线', `${payload.hostname || '设备'} (${payload.ipAddress || clientIp}) 已上线`);
        console.log(`[WebSocket] 设备注册: ${payload.hostname}`);

        // 自动下发当前全局策略
        if (store.isGlobalEnforced && store.activePolicyId) {
          const currentPolicy = store.getPolicyById(store.activePolicyId);
          if (currentPolicy) {
            ws.send(JSON.stringify({
              type: 'policy_push',
              payload: currentPolicy
            }));
          }
        }

        // 自动同步当前管理员密码
        ws.send(JSON.stringify({
          type: 'update_admin_password',
          adminPassword: store.getAdminPassword()
        }));
      } else if (msg.type === 'heartbeat') {
        const payload = msg.payload || {};
        store.upsertDevice(payload, ws);
      }
    } catch (e) {
      console.error('处理 WS 消息错误:', e.message);
    }
  });

  ws.on('close', () => {
    store.markDeviceOffline(ws);
    console.log(`[WebSocket] 客户端断开连接: ${clientIp}`);
  });

  ws.on('error', (err) => {
    console.error(`[WebSocket] 连接异常: ${err.message}`);
  });
});

function getLocalIps() {
  const os = require('os');
  const nets = os.networkInterfaces();
  const results = [];
  for (const name of Object.keys(nets)) {
    for (const net of nets[name]) {
      if (net.family === 'IPv4' && !net.internal) {
        results.push({ name, ip: net.address });
      }
    }
  }
  return results;
}

// REST API 路由
app.get('/api/status', (req, res) => {
  const devices = store.getDevices();
  const onlineCount = devices.filter(d => d.online).length;
  const activePolicy = store.getPolicyById(store.activePolicyId);

  res.json({
    onlineDevices: onlineCount,
    totalDevices: devices.length,
    isGlobalEnforced: store.isGlobalEnforced,
    activePolicy: activePolicy || null,
    serverIps: getLocalIps(),
    logs: store.logs.slice(0, 10)
  });
});

app.get('/api/policies', (req, res) => {
  res.json(store.getPolicies());
});

app.post('/api/policies', (req, res) => {
  const policy = req.body;
  if (!policy.name || !Array.isArray(policy.urlAllowlist)) {
    return res.status(400).json({ error: '策略格式不正确，需提供名称和白名单列表' });
  }
  const saved = store.savePolicy(policy);
  store.addLog('保存策略', `修改/创建了策略: ${saved.name}`);
  res.json(saved);
});

app.delete('/api/policies/:id', (req, res) => {
  if (store.activePolicyId === req.params.id) {
    store.activePolicyId = null;
    store.isGlobalEnforced = false;
    broadcast({ type: 'policy_clear' });
  }
  store.deletePolicy(req.params.id);
  store.addLog('删除策略', `删除了策略 ID: ${req.params.id}`);
  res.json({ success: true });
});

app.get('/api/devices', (req, res) => {
  res.json(store.getDevices());
});

// 一键下发策略至全机房
app.post('/api/push/:id', (req, res) => {
  const policy = store.getPolicyById(req.params.id);
  if (!policy) {
    return res.status(404).json({ error: '找不到指定策略' });
  }

  policy.isActive = true;
  store.activePolicyId = policy.id;
  store.isGlobalEnforced = true;
  store.saveData();

  const count = broadcast({
    type: 'policy_push',
    payload: policy
  });

  store.addLog('一键下发', `教师下发了策略【${policy.name}】，已即时推送至 ${count} 台在线学生机`);
  res.json({ success: true, deliveredCount: count, policy });
});

// 一键解除全网限制
app.post('/api/clear', (req, res) => {
  store.isGlobalEnforced = false;
  store.activePolicyId = null;
  store.saveData();

  const count = broadcast({
    type: 'policy_clear'
  });

  store.addLog('一键解控', `教师已解除全机房限制，${count} 台学生机恢复自由上网`);
  res.json({ success: true, deliveredCount: count });
});

// 远程机房维护与广播 API
app.post('/api/remote/shutdown', (req, res) => {
  const count = broadcast({
    type: 'remote_command',
    command: 'shutdown'
  });
  store.addLog('远程维护', `教师执行了【全机房统一关机】，已向 ${count} 台在线电脑下发指令`);
  res.json({ success: true, deliveredCount: count });
});

app.post('/api/remote/reboot', (req, res) => {
  const count = broadcast({
    type: 'remote_command',
    command: 'reboot'
  });
  store.addLog('远程维护', `教师执行了【全机房统一重启】，已向 ${count} 台在线电脑下发指令`);
  res.json({ success: true, deliveredCount: count });
});

app.post('/api/remote/notify', (req, res) => {
  const { message } = req.body;
  if (!message || typeof message !== 'string') {
    return res.status(400).json({ error: '通知内容不能为空' });
  }

  const count = broadcast({
    type: 'broadcast_notice',
    message: message.trim()
  });

  store.addLog('课堂广播', `教师发布了广播通知: "${message.trim()}" (已推送至 ${count} 台电脑)`);
  res.json({ success: true, deliveredCount: count });
});

// 管理员密码设置与同步 API
app.get('/api/settings/password', (req, res) => {
  res.json({ adminPassword: store.getAdminPassword() });
});

app.post('/api/settings/password', (req, res) => {
  const { adminPassword } = req.body;
  if (!adminPassword || typeof adminPassword !== 'string' || !adminPassword.trim()) {
    return res.status(400).json({ error: '密码不能为空' });
  }

  const newPwd = store.setAdminPassword(adminPassword.trim());
  const count = broadcast({
    type: 'update_admin_password',
    adminPassword: newPwd
  });

  store.addLog('安全设置', `管理员更新了学生端解锁密码，已即时同步至 ${count} 台在线电脑`);
  res.json({ success: true, deliveredCount: count, adminPassword: newPwd });
});

const ServerDiscovery = require('./discovery');
const discovery = new ServerDiscovery(3000, 3001);

const PORT = process.env.PORT || 3000;

server.on('error', (err) => {
  if (err.code === 'EADDRINUSE') {
    console.error(`\n[错误] 端口 ${PORT} 已被占用！请检查是否已经启动了一个 EduGuard 教师端服务。`);
  } else {
    console.error('\n[错误] HTTP/WebSocket 服务启动失败:', err.message);
  }
  process.exit(1);
});

process.on('uncaughtException', (err) => {
  console.error('\n[未捕获异常]', err.message);
});

process.on('unhandledRejection', (reason) => {
  console.error('\n[未处理Promise拒绝]', reason);
});

server.listen(PORT, () => {
  console.log(`=================================================`);
  console.log(`  EduGuard 云端管控中心与教师后台已就绪!`);
  console.log(`  管理控制台访问入口: http://localhost:${PORT}`);
  console.log(`  学生端 WebSocket 通道: ws://localhost:${PORT}/ws/client`);
  console.log(`=================================================`);
  discovery.start();
});
