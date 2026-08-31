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
    this.isGlobalEnforced = true;
    this.adminPassword = "admin";
    this.logs = [];

    this.loadData();
  }

  loadData() {
    try {
      if (fs.existsSync(this.dataPath)) {
        const raw = fs.readFileSync(this.dataPath, 'utf-8');
        const json = JSON.parse(raw);
        if (Array.isArray(json.policies) && json.policies.length > 0) {
          this.policies = json.policies;
        }
        if (json.activePolicyId) {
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
      fs.writeFileSync(this.dataPath, JSON.stringify(data, null, 2), 'utf-8');
    } catch (e) {
      console.error('保存数据至本地存储失败:', e.message);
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
        policy.id = "pol_" + Date.now();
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
      id: Date.now().toString(),
      time: new Date().toLocaleTimeString(),
      action,
      detail
    };
    this.logs.unshift(logItem);
    if (this.logs.length > 50) {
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
