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

// 内存活动会话 Token：token -> 创建时间戳(ms)
// 设过期与数量上限：避免长期运行后无限累积；过期后 401，控制台会提示重新登录
const activeTokens = new Map();
const TOKEN_TTL_MS = 12 * 60 * 60 * 1000;  // 12 小时
const TOKEN_MAX_COUNT = 200;

function generateToken() {
  if (activeTokens.size >= TOKEN_MAX_COUNT) {
    let oldest = null, oldestTime = Infinity;
    for (const [t, ts] of activeTokens) { if (ts < oldestTime) { oldestTime = ts; oldest = t; } }
    if (oldest) activeTokens.delete(oldest);
  }
  const token = crypto.randomBytes(32).toString('hex');
  activeTokens.set(token, Date.now());
  return token;
}

function isTokenValid(token) {
  if (!token) return false;
  const ts = activeTokens.get(token);
  if (!ts) return false;
  if (Date.now() - ts > TOKEN_TTL_MS) {
    activeTokens.delete(token);
    return false;
  }
  return true;
}

// 鉴权拦截中间件：保护管理操作类接口
function requireAuth(req, res, next) {
  const authHeader = req.headers['authorization'];
  const token = (authHeader && authHeader.startsWith('Bearer ')) ? authHeader.slice(7) : req.headers['x-auth-token'];
  if (!isTokenValid(token)) {
    return res.status(401).json({ error: '未登录或登录已过期，请重新登录' });
  }
  next();
}

app.use(cors());
app.use(express.json({ limit: '2mb' }));
app.use(express.static(path.join(__dirname, 'public')));

// 广播消息给所有在线学生端 (直达所有已建立连接的客户端，避免重名覆盖导致的漏发)
function broadcast(message) {
  const json = typeof message === 'string' ? message : JSON.stringify(message);
  let count = 0;
  wss.clients.forEach((ws) => {
    if (ws.readyState === 1) { // 1 = OPEN
      try {
        ws.send(json);
        count++;
      } catch (e) {
        console.error('发送客户端失败:', e.message);
      }
    }
  });
  return count;
}

// 带送达确认的广播：给消息附加 messageId，等待学生端回执（ack）或超时后返回真实送达数。
// 原 deliveredCount 只是 ws.send 入队成功数，半开连接/卡死的客户端也会被算作"已送达"。
const pendingAcks = new Map(); // messageId -> { expected: Set<ws>, acked: Set<ws>, finish: () => void }
const ACK_TIMEOUT_MS = 1500;

function broadcastWithAck(message, timeoutMs = ACK_TIMEOUT_MS) {
  const msg = { ...message, messageId: crypto.randomBytes(8).toString('hex') };
  const json = JSON.stringify(msg);
  const expected = new Set();
  wss.clients.forEach((ws) => {
    if (ws.readyState === 1) {
      try {
        ws.send(json);
        expected.add(ws);
      } catch (e) {
        console.error('发送客户端失败:', e.message);
      }
    }
  });
  const sentCount = expected.size;
  if (sentCount === 0) return Promise.resolve({ sentCount: 0, ackedCount: 0 });

  return new Promise((resolve) => {
    const entry = { expected, acked: new Set(), finish: null };
    let timer = null;
    entry.finish = () => {
      clearTimeout(timer);
      pendingAcks.delete(msg.messageId);
      resolve({ sentCount, ackedCount: entry.acked.size });
    };
    timer = setTimeout(entry.finish, timeoutMs);
    pendingAcks.set(msg.messageId, entry);
  });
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
        const payload = (msg.payload && typeof msg.payload === 'object' && !Array.isArray(msg.payload)) ? msg.payload : {};
        store.upsertDevice(payload, ws);
        store.addLog('学生机上线', `${payload.hostname || '设备'} (${payload.ipAddress || clientIp}) 已上线`);
        console.log(`[WebSocket] 设备注册: ${payload.hostname || '未知设备'}`);

        // 逐条发送并各自校验连接状态：任一发送失败不影响后续，避免学生端拿不到管理员密码
        const send = (p) => {
          try {
            if (ws.readyState === 1) {
              ws.send(JSON.stringify(p));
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
        const payload = (msg.payload && typeof msg.payload === 'object' && !Array.isArray(msg.payload)) ? msg.payload : {};
        store.upsertDevice(payload, ws);
      } else if (msg.type === 'ack') {
        // 学生端收到指令后的送达回执
        const ackId = msg.payload && msg.payload.ackMessageId;
        const pending = typeof ackId === 'string' ? pendingAcks.get(ackId) : null;
        if (pending && pending.expected.has(ws)) {
          pending.acked.add(ws);
          if (pending.acked.size >= pending.expected.size) pending.finish();
        }
      } else {
        console.log(`[WebSocket] 收到未知类型消息: ${msg.type}`);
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
  const user = store.validateUser(username || 'admin', password);
  
  if (user) {
    const token = generateToken();
    store.addLog('系统安全', `教师/管理员【${user.name}】(${user.username}) 成功登录控制台 (IP: ${req.ip || '未知'})`);
    return res.json({
      success: true,
      token,
      user: { username: user.username, name: user.name },
      adminPassword: store.getAdminPassword()
    });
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

// 多账号管理 API
app.get('/api/users', requireAuth, (req, res) => {
  res.json(store.getUsers());
});

app.post('/api/users', requireAuth, (req, res) => {
  const { username, password, name } = req.body || {};
  if (!username) {
    return res.status(400).json({ error: '账号不能为空' });
  }
  try {
    const isOldAdmin = username.trim().toLowerCase() === 'admin';
    const oldAdminPwd = store.getAdminPassword();
    const saved = store.saveUser({ username, password, name });
    if (store.lastSaveError) {
      return res.status(500).json({ error: '账号已修改但写入磁盘失败：' + store.lastSaveError });
    }

    // 若更新了 admin 密码，自动广播同步给在线学生机
    let adminPasswordChanged = false;
    if (isOldAdmin && password && password.trim() !== oldAdminPwd) {
      const count = broadcast({
        type: 'update_admin_password',
        adminPassword: password.trim()
      });
      adminPasswordChanged = true;
      store.addLog('安全设置', `主管理员更新了学生端解锁密码，已同步至 ${count} 台在线电脑`);
    }

    store.addLog('账号管理', `维护了教师账号: ${saved.name} (${saved.username})`);
    res.json({ success: true, user: saved, users: store.getUsers(), adminPasswordChanged });
  } catch (err) {
    res.status(400).json({ error: err.message });
  }
});

app.delete('/api/users/:username', requireAuth, (req, res) => {
  const username = req.params.username;
  try {
    const success = store.deleteUser(username);
    if (!success) {
      return res.status(404).json({ error: '指定账号不存在' });
    }
    if (store.lastSaveError) {
      return res.status(500).json({ error: '删除成功但写入磁盘失败：' + store.lastSaveError });
    }
    store.addLog('账号管理', `删除了教师账号: ${username}`);
    return res.json({ success: true, users: store.getUsers() });
  } catch (err) {
    return res.status(400).json({ error: err.message });
  }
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
  // savePolicy 在策略数量达 50 上限时抛错：捕获后返回 409，而不是让 Express 兜底成 HTML 500
  let saved;
  try {
    saved = store.savePolicy(policy);
  } catch (e) {
    return res.status(409).json({ error: e.message });
  }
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
  const wasActive = store.activePolicyId === req.params.id;
  if (wasActive) {
    store.activePolicyId = null;
    store.isGlobalEnforced = false;
  }
  store.deletePolicy(req.params.id);
  if (store.lastSaveError) {
    return res.status(500).json({ error: '策略已删除但写入磁盘失败，教师端重启后会恢复：' + store.lastSaveError });
  }
  // 落盘成功后再广播解控（与 push/clear 的"先落盘后广播"约定一致）；
  // 此前先广播后落盘，落盘失败时学生机已被解控而教师端报错，状态不一致
  if (wasActive) {
    broadcast({ type: 'policy_clear' });
  }
  store.addLog('删除策略', `删除了策略: ${target.name} (ID: ${req.params.id})`);
  res.json({ success: true });
});

app.get('/api/devices', (req, res) => {
  res.json(store.getDevices());
});

// 一键下发策略至全机房
app.post('/api/push/:id', requireAuth, async (req, res) => {
  const policy = store.getPolicyById(req.params.id);
  if (!policy) {
    return res.status(404).json({ error: '找不到指定策略' });
  }

  const prevActive = policy.isActive;
  const prevActivePolicyId = store.activePolicyId;
  const prevIsGlobalEnforced = store.isGlobalEnforced;

  policy.isActive = true;
  store.activePolicyId = policy.id;
  store.isGlobalEnforced = true;
  if (!store.saveData()) {
    // 写入失败时还原内存状态，避免控制台谎报虚假管控状态
    policy.isActive = prevActive;
    store.activePolicyId = prevActivePolicyId;
    store.isGlobalEnforced = prevIsGlobalEnforced;
    return res.status(500).json({ error: '管控状态写入磁盘失败，操作已取消：' + store.lastSaveError });
  }

  const { sentCount, ackedCount } = await broadcastWithAck({
    type: 'policy_push',
    payload: policy
  });

  store.addLog('一键下发', `教师下发了策略【${policy.name}】，已确认送达 ${ackedCount} 台在线学生机（共发送 ${sentCount} 台）`);
  res.json({ success: true, deliveredCount: ackedCount, sentCount, policy });
});

// 一键解除全网限制
app.post('/api/clear', requireAuth, async (req, res) => {
  const prevActivePolicyId = store.activePolicyId;
  const prevIsGlobalEnforced = store.isGlobalEnforced;

  store.isGlobalEnforced = false;
  store.activePolicyId = null;
  if (!store.saveData()) {
    // 写入失败时还原内存状态
    store.activePolicyId = prevActivePolicyId;
    store.isGlobalEnforced = prevIsGlobalEnforced;
    return res.status(500).json({ error: '解控状态写入磁盘失败，操作已取消：' + store.lastSaveError });
  }

  const { sentCount, ackedCount } = await broadcastWithAck({
    type: 'policy_clear'
  });

  store.addLog('一键解控', `教师已解除全机房限制，已确认送达 ${ackedCount} 台在线学生机（共发送 ${sentCount} 台）`);
  res.json({ success: true, deliveredCount: ackedCount, sentCount });
});

// 远程机房维护与广播 API
app.post('/api/remote/shutdown', requireAuth, async (req, res) => {
  const { sentCount, ackedCount } = await broadcastWithAck({
    type: 'remote_command',
    command: 'shutdown'
  });
  store.addLog('远程维护', `教师执行了【全机房统一关机】，已确认送达 ${ackedCount} 台在线电脑（共发送 ${sentCount} 台）`);
  res.json({ success: true, deliveredCount: ackedCount, sentCount });
});

app.post('/api/remote/reboot', requireAuth, async (req, res) => {
  const { sentCount, ackedCount } = await broadcastWithAck({
    type: 'remote_command',
    command: 'reboot'
  });
  store.addLog('远程维护', `教师执行了【全机房统一重启】，已确认送达 ${ackedCount} 台在线电脑（共发送 ${sentCount} 台）`);
  res.json({ success: true, deliveredCount: ackedCount, sentCount });
});

app.post('/api/remote/notify', requireAuth, async (req, res) => {
  const { message } = req.body;
  if (!message || typeof message !== 'string') {
    return res.status(400).json({ error: '通知内容不能为空' });
  }

  const { sentCount, ackedCount } = await broadcastWithAck({
    type: 'broadcast_notice',
    message: message.trim()
  });

  store.addLog('课堂广播', `教师发布了广播通知: "${message.trim()}"（已确认送达 ${ackedCount} 台，共发送 ${sentCount} 台）`);
  res.json({ success: true, deliveredCount: ackedCount, sentCount });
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

  const oldPwd = store.getAdminPassword();
  const newPwd = store.setAdminPassword(adminPassword.trim());
  if (store.lastSaveError) {
    // 此前文案谎称"已同步至在线学生机"，但 broadcast 在 return 之后根本未执行
    return res.status(500).json({ error: '密码写入磁盘失败，本次修改未生效，重启后仍为旧密码：' + store.lastSaveError });
  }

  const changed = newPwd !== oldPwd;
  let count = 0;
  if (changed) {
    count = broadcast({ type: 'update_admin_password', adminPassword: newPwd });
    store.addLog('安全设置', `管理员更新了学生端解锁密码，已同步至 ${count} 台在线电脑`);
  } else {
    store.addLog('安全设置', `管理员密码未变化，未触发同步`);
  }
  res.json({ success: true, changed, deliveredCount: count, adminPassword: newPwd });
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

// 未捕获异常必须退出：否则进程带病存活、状态失真，教师端会持续显示"成功"而实际无效果
process.on('uncaughtException', (err) => {
  console.error('\n[未捕获异常]', err);
  console.error('[未捕获异常] 进程将退出以避免状态失真，教师可重新启动 start_server.bat');
  process.exit(1);
});

process.on('unhandledRejection', (reason) => {
  console.error('\n[未处理Promise拒绝]', reason);
  process.exit(1);
});

server.listen(PORT, () => {
  console.log(`=================================================`);
  console.log(`  EduGuard 云端管控中心与教师后台已就绪!`);
  console.log(`  管理控制台访问入口: http://localhost:${PORT}`);
  console.log(`  学生端 WebSocket 通道: ws://localhost:${PORT}/ws/client`);
  console.log(`=================================================`);
  discovery.start();
});
