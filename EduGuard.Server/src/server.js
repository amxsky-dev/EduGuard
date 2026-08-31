const http = require('http');
const path = require('path');
const express = require('express');
const { WebSocketServer } = require('ws');
const cors = require('cors');
const crypto = require('crypto');
const store = require('./store');

const app = express();
const server = http.createServer(app);
const wss = new WebSocketServer({ server, path: '/ws/client' });

// 内存活动会话 Token 集合
const activeTokens = new Set();

function generateToken() {
  const token = crypto.randomBytes(32).toString('hex');
  activeTokens.add(token);
  return token;
}

// 鉴权拦截中间件：保护管理操作类接口
function requireAuth(req, res, next) {
  const authHeader = req.headers['authorization'];
  const token = (authHeader && authHeader.startsWith('Bearer ')) ? authHeader.slice(7) : req.headers['x-auth-token'];
  if (!token || !activeTokens.has(token)) {
    return res.status(401).json({ error: '未登录或登录已过期，请重新登录' });
  }
  next();
}

app.use(cors());
app.use(express.json({ limit: '2mb' }));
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

// 心跳探活检测 (30秒间隔，防止半开连接堆积)
const heartbeatInterval = setInterval(() => {
  wss.clients.forEach((ws) => {
    if (ws.isAlive === false) {
      store.markDeviceOffline(ws);
      return ws.terminate();
    }
    ws.isAlive = false;
    try {
      ws.ping();
    } catch (e) {}
  });
}, 30000);

wss.on('close', () => {
  clearInterval(heartbeatInterval);
});

wss.on('error', (err) => {
  console.error('[WebSocket Server 错误]:', err.message);
});

// WebSocket 连接处理
wss.on('connection', (ws, req) => {
  const clientIp = req.socket.remoteAddress;
  ws.isAlive = true;
  console.log(`[WebSocket] 新客户端建立连接: ${clientIp}`);

  ws.on('pong', () => {
    ws.isAlive = true;
  });

  ws.on('message', (data) => {
    try {
      const msg = JSON.parse(data.toString());
      if (msg.type === 'register') {
        const payload = msg.payload || {};
        store.upsertDevice(payload, ws);
        store.addLog('学生机上线', `${payload.hostname || '设备'} (${payload.ipAddress || clientIp}) 已上线`);
        console.log(`[WebSocket] 设备注册: ${payload.hostname}`);

        // 逐条发送并各自校验连接状态：任一发送失败不影响后续，避免学生端拿不到管理员密码
        const send = (payload) => {
          try {
            if (ws.readyState === 1) {
              ws.send(JSON.stringify(payload));
            }
          } catch (e) {
            console.error('向学生端下发数据失败:', e.message);
          }
        };

        // 自动下发当前全局策略或解控指令
        if (store.isGlobalEnforced && store.activePolicyId) {
          const currentPolicy = store.getPolicyById(store.activePolicyId);
          if (currentPolicy) {
            send({ type: 'policy_push', payload: currentPolicy });
          }
        } else {
          send({ type: 'policy_clear' });
        }

        // 自动同步当前管理员密码
        send({ type: 'update_admin_password', adminPassword: store.getAdminPassword() });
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

// 登录与鉴权 API
app.post('/api/login', (req, res) => {
  const { username, password } = req.body || {};
  const currentPassword = store.getAdminPassword();
  
  if ((username === 'admin' || !username) && password === currentPassword) {
    const token = generateToken();
    store.addLog('系统安全', `管理员成功登录控制台 (IP: ${req.ip || '未知'})`);
    return res.json({ success: true, token, adminPassword: currentPassword });
  }
  return res.status(401).json({ error: '账号或密码错误，请重新输入' });
});

app.post('/api/logout', (req, res) => {
  const authHeader = req.headers['authorization'];
  const token = (authHeader && authHeader.startsWith('Bearer ')) ? authHeader.slice(7) : req.headers['x-auth-token'];
  if (token) activeTokens.delete(token);
  res.json({ success: true });
});

app.get('/api/check-auth', requireAuth, (req, res) => {
  res.json({ authenticated: true, adminPassword: store.getAdminPassword() });
});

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

app.post('/api/policies', requireAuth, (req, res) => {
  const policy = req.body;
  if (!policy.name || !Array.isArray(policy.urlAllowlist)) {
    return res.status(400).json({ error: '策略格式不正确，需提供名称和白名单列表' });
  }
  if (policy.urlAllowlist.length === 0) {
    return res.status(400).json({ error: '白名单不能为空：空白名单会导致学生机无法访问任何网址' });
  }
  const saved = store.savePolicy(policy);
  if (store.lastSaveError) {
    return res.status(500).json({ error: '策略已生效但写入磁盘失败，教师端重启后会丢失：' + store.lastSaveError });
  }
  store.addLog('保存策略', `修改/创建了策略: ${saved.name}`);
  res.json(saved);
});

app.delete('/api/policies/:id', requireAuth, (req, res) => {
  const target = store.getPolicyById(req.params.id);
  if (!target) {
    return res.status(404).json({ error: '找不到指定策略，未执行删除' });
  }
  if (store.activePolicyId === req.params.id) {
    store.activePolicyId = null;
    store.isGlobalEnforced = false;
    broadcast({ type: 'policy_clear' });
  }
  store.deletePolicy(req.params.id);
  if (store.lastSaveError) {
    return res.status(500).json({ error: '策略已删除但写入磁盘失败，教师端重启后会恢复：' + store.lastSaveError });
  }
  store.addLog('删除策略', `删除了策略: ${target.name} (ID: ${req.params.id})`);
  res.json({ success: true });
});

app.get('/api/devices', (req, res) => {
  res.json(store.getDevices());
});

// 一键下发策略至全机房
app.post('/api/push/:id', requireAuth, (req, res) => {
  const policy = store.getPolicyById(req.params.id);
  if (!policy) {
    return res.status(404).json({ error: '找不到指定策略' });
  }

  policy.isActive = true;
  store.activePolicyId = policy.id;
  store.isGlobalEnforced = true;
  if (!store.saveData()) {
    return res.status(500).json({ error: '已下发策略，但管控状态写入磁盘失败，教师端重启后会回滚：' + store.lastSaveError });
  }

  const count = broadcast({
    type: 'policy_push',
    payload: policy
  });

  store.addLog('一键下发', `教师下发了策略【${policy.name}】，已即时推送至 ${count} 台在线学生机`);
  res.json({ success: true, deliveredCount: count, policy });
});

// 一键解除全网限制
app.post('/api/clear', requireAuth, (req, res) => {
  store.isGlobalEnforced = false;
  store.activePolicyId = null;
  if (!store.saveData()) {
    return res.status(500).json({ error: '已下发解控指令，但管控状态写入磁盘失败，教师端重启后会重新管控：' + store.lastSaveError });
  }

  const count = broadcast({
    type: 'policy_clear'
  });

  store.addLog('一键解控', `教师已解除全机房限制，${count} 台学生机恢复自由上网`);
  res.json({ success: true, deliveredCount: count });
});

// 远程机房维护与广播 API
app.post('/api/remote/shutdown', requireAuth, (req, res) => {
  const count = broadcast({
    type: 'remote_command',
    command: 'shutdown'
  });
  store.addLog('远程维护', `教师执行了【全机房统一关机】，已向 ${count} 台在线电脑下发指令`);
  res.json({ success: true, deliveredCount: count });
});

app.post('/api/remote/reboot', requireAuth, (req, res) => {
  const count = broadcast({
    type: 'remote_command',
    command: 'reboot'
  });
  store.addLog('远程维护', `教师执行了【全机房统一重启】，已向 ${count} 台在线电脑下发指令`);
  res.json({ success: true, deliveredCount: count });
});

app.post('/api/remote/notify', requireAuth, (req, res) => {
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
app.get('/api/settings/password', requireAuth, (req, res) => {
  res.json({ adminPassword: store.getAdminPassword() });
});

app.post('/api/settings/password', requireAuth, (req, res) => {
  const { adminPassword } = req.body;
  if (!adminPassword || typeof adminPassword !== 'string' || !adminPassword.trim()) {
    return res.status(400).json({ error: '密码不能为空' });
  }

  const newPwd = store.setAdminPassword(adminPassword.trim());
  if (store.lastSaveError) {
    return res.status(500).json({ error: '密码已同步至在线学生机，但教师端写入磁盘失败，重启后会回退为旧密码：' + store.lastSaveError });
  }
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
