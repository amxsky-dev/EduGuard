const fs = require('fs');
const path = require('path');

function normalizeUrlFilter(url) {
  if (!url || typeof url !== 'string') return '';
  let pattern = url.trim();
  // 去除 *. 
  pattern = pattern.replace(/^(\w+:\/\/)\*\./, '$1');
  pattern = pattern.replace(/^\*\./, '');
  // 去除结尾的 /* 或 *
  while (pattern.endsWith('/*')) pattern = pattern.slice(0, -2);
  while (pattern.endsWith('*') && pattern !== '*') pattern = pattern.slice(0, -1);
  return pattern;
}

const defaultPolicies = [
  {
    id: "pol_smartedu",
    name: "国家智慧教育平台专线",
    description: "放行国家中小学/高等教育智慧教育平台及多媒体 CDN 依赖",
    isActive: true,
    urlAllowlist: [
      "smartedu.cn",
      "alicdn.com",
      "bdstatic.com",
      "qq.com",
      "tencent.com",
      "gtimg.com",
      "gtimg.cn",
      "qpic.cn",
      "volces.com",
      "aliyuncs.com"
    ],
    processBlacklist: [
      "chrome", "firefox", "opera", "brave", "360chrome", "360se",
      "sogouexplorer", "qqbrowser", "2345explorer", "steam", "epicgameslauncher", "wegame"
    ],
    disableDevTools: true,
    disableInPrivate: true,
    disableExtensions: true,
    disableNewProfile: true,
    disableDnsOverHttps: true,
    updatedAt: new Date().toISOString()
  },
  {
    id: "pol_mooc",
    name: "大学 MOOC 与自习专线",
    description: "放行中国大学MOOC、学堂在线、智慧树等在线课程",
    isActive: true,
    urlAllowlist: [
      "icourse163.org",
      "mooc.cn",
      "xuetangx.com",
      "zhihuishu.com",
      "163.com",
      "netease.com",
      "alicdn.com"
    ],
    processBlacklist: [
      "chrome", "firefox", "opera", "brave", "360chrome", "360se",
      "sogouexplorer", "qqbrowser", "2345explorer", "steam", "epicgameslauncher", "wegame"
    ],
    disableDevTools: true,
    disableInPrivate: true,
    disableExtensions: true,
    disableNewProfile: true,
    disableDnsOverHttps: true,
    updatedAt: new Date().toISOString()
  },
  {
    id: "pol_coding",
    name: "计算机编程与实训专线",
    description: "放行力扣、GitHub、MDN Web 教学与菜鸟教程 (允许开启 F12 调试)",
    isActive: true,
    urlAllowlist: [
      "leetcode.cn",
      "github.com",
      "githubusercontent.com",
      "developer.mozilla.org",
      "runoob.com",
      "csdn.net"
    ],
    processBlacklist: [
      "steam", "epicgameslauncher", "wegame", "360se", "2345explorer"
    ],
    disableDevTools: false, // 编程课允许开启 F12 调试
    disableInPrivate: true,
    disableExtensions: true,
    disableNewProfile: true,
    disableDnsOverHttps: true,
    updatedAt: new Date().toISOString()
  }
];

class DataStore {
  constructor() {
    this.dataPath = path.join(__dirname, '..', 'data', 'store.json');
    this.policies = [...defaultPolicies];
    this.devices = new Map(); // machineId -> device object
    this.activePolicyId = "pol_smartedu";
    this.isGlobalEnforced = false;
    this.adminPassword = "admin";
    this.logs = [];
    this.lastSaveError = null;

    this.loadData();
  }

  loadData() {
    try {
      if (fs.existsSync(this.dataPath)) {
        const raw = fs.readFileSync(this.dataPath, 'utf-8');
        const json = JSON.parse(raw);
        if (Array.isArray(json.policies)) {
          this.policies = json.policies;
        }
        if (json.activePolicyId !== undefined) {
          this.activePolicyId = json.activePolicyId;
        }
        if (typeof json.isGlobalEnforced === 'boolean') {
          this.isGlobalEnforced = json.isGlobalEnforced;
        }
        if (json.adminPassword) {
          this.adminPassword = json.adminPassword;
        }
      }
    } catch (e) {
      // 先抢救损坏文件的副本，避免下一次 saveData() 用默认值把它永久覆盖掉
      try {
        const corruptPath = `${this.dataPath}.corrupt-${Date.now()}`;
        fs.copyFileSync(this.dataPath, corruptPath);
        console.error(`\n[严重] 本地存储 ${this.dataPath} 解析失败，原始文件已备份至 ${corruptPath}`);
        console.error('[严重] 本次将以默认配置启动；如需恢复自定义策略，请人工检查上述备份文件。\n');
      } catch (backupErr) {
        console.error('[严重] 本地存储解析失败，且备份原始文件失败:', backupErr.message);
      }
      console.error('加载本地存储失败，使用默认配置:', e.message);
    }
  }

  saveData() {
    try {
      const dataDir = path.dirname(this.dataPath);
      if (!fs.existsSync(dataDir)) {
        fs.mkdirSync(dataDir, { recursive: true });
      }
      const data = {
        policies: this.policies,
        activePolicyId: this.activePolicyId,
        isGlobalEnforced: this.isGlobalEnforced,
        adminPassword: this.adminPassword
      };
      const tmpPath = `${this.dataPath}.tmp`;
      fs.writeFileSync(tmpPath, JSON.stringify(data, null, 2), 'utf-8');

      // 覆盖前保留上一代备份，便于落盘异常或误操作后人工恢复
      if (fs.existsSync(this.dataPath)) {
        try {
          fs.copyFileSync(this.dataPath, `${this.dataPath}.bak`);
        } catch (bakErr) {
          console.error('[警告] 备份上一代数据失败（不阻断本次保存）:', bakErr.message);
        }
      }

      fs.renameSync(tmpPath, this.dataPath);
      this.lastSaveError = null;
      return true;
    } catch (e) {
      this.lastSaveError = e.message;
      console.error('[错误] 保存数据至本地存储失败，本次修改未被持久化:', e.message);
      return false;
    }
  }

  getAdminPassword() {
    return this.adminPassword || "admin";
  }

  setAdminPassword(pwd) {
    if (pwd && typeof pwd === 'string') {
      this.adminPassword = pwd.trim();
      this.saveData();
    }
    return this.adminPassword;
  }

  getPolicies() {
    return this.policies;
  }

  getPolicyById(id) {
    return this.policies.find(p => p.id === id);
  }

  savePolicy(policy) {
    if (Array.isArray(policy.urlAllowlist)) {
      policy.urlAllowlist = policy.urlAllowlist
        .map(u => normalizeUrlFilter(u))
        .filter(u => u && u.length > 0);
    }
    if (Array.isArray(policy.processBlacklist)) {
      policy.processBlacklist = policy.processBlacklist
        .map(p => (typeof p === 'string' ? p.trim().replace(/\.exe$/i, '') : ''))
        .filter(p => p.length > 0);
    }
    const existingIndex = this.policies.findIndex(p => p.id === policy.id);
    policy.updatedAt = new Date().toISOString();
    let result;
    if (existingIndex >= 0) {
      this.policies[existingIndex] = { ...this.policies[existingIndex], ...policy };
      result = this.policies[existingIndex];
    } else {
      if (!policy.id) {
        policy.id = "pol_" + Date.now() + "_" + Math.random().toString(36).substring(2, 10);
      }
      this.policies.push(policy);
      result = policy;
    }
    this.saveData();
    return result;
  }

  deletePolicy(id) {
    this.policies = this.policies.filter(p => p.id !== id);
    this.saveData();
  }

  upsertDevice(deviceInfo, ws) {
    const machineId = deviceInfo.machineId || deviceInfo.hostname || "unknown";
    const existing = this.devices.get(machineId) || {};
    const updated = {
      ...existing,
      ...deviceInfo,
      machineId,
      ws,
      lastSeen: new Date().toISOString(),
      online: true
    };
    
    // 设备数量超限时淘汰最久远的离线设备
    if (this.devices.size > 500 && !this.devices.has(machineId)) {
      let oldestKey = null;
      let oldestTime = Infinity;
      for (const [k, v] of this.devices.entries()) {
        if (!v.online) {
          const t = new Date(v.lastSeen || 0).getTime();
          if (t < oldestTime) {
            oldestTime = t;
            oldestKey = k;
          }
        }
      }
      // 全部在线时没有离线设备可淘汰，退化为淘汰最久未心跳者，避免 Map 无界增长
      if (!oldestKey) {
        for (const [k, v] of this.devices.entries()) {
          const t = new Date(v.lastSeen || 0).getTime();
          if (t < oldestTime) {
            oldestTime = t;
            oldestKey = k;
          }
        }
      }
      if (oldestKey) this.devices.delete(oldestKey);
    }

    this.devices.set(machineId, updated);
    return updated;
  }

  markDeviceOffline(ws) {
    for (const [id, dev] of this.devices.entries()) {
      if (dev.ws === ws) {
        dev.online = false;
        dev.ws = null;
        dev.lastSeen = new Date().toISOString();
      }
    }
  }

  getDevices() {
    const now = Date.now();
    const list = [];
    for (const dev of this.devices.values()) {
      // 超过 35 秒无心跳自动标记离线
      if (dev.online && dev.lastSeen && (now - new Date(dev.lastSeen).getTime() > 35000)) {
        dev.online = false;
      }
      list.push({
        machineId: dev.machineId,
        hostname: dev.hostname,
        ipAddress: dev.ipAddress,
        osVersion: dev.osVersion,
        isPolicyEnforced: dev.isPolicyEnforced,
        lastSeen: dev.lastSeen,
        online: dev.online
      });
    }
    return list;
  }

  addLog(action, detail) {
    const logItem = {
      id: Date.now().toString() + "_" + Math.random().toString(36).substring(2, 5),
      time: new Date().toLocaleTimeString(),
      action,
      detail
    };
    this.logs.unshift(logItem);
    if (this.logs.length > 100) {
      this.logs.pop();
    }
    return logItem;
  }

  getLogs() {
    return this.logs;
  }
}

const storeInstance = new DataStore();

module.exports = storeInstance;
module.exports.DataStore = DataStore;
module.exports.normalizeUrlFilter = normalizeUrlFilter;
