let currentPolicies = [];
let activePolicyId = null;
let isGlobalEnforced = false;

// DOM 元素引用
const serverStatusElem = document.getElementById('server-status');
const onlineCountElem = document.getElementById('online-count');
const totalCountElem = document.getElementById('total-count');
const devicesOnlineNum = document.getElementById('devices-online-num');
const heroBanner = document.getElementById('hero-banner');
const heroTitle = document.getElementById('hero-title');
const heroDesc = document.getElementById('hero-desc');
const heroBadge = document.getElementById('hero-badge');
const policyListElem = document.getElementById('policy-list');
const deviceListElem = document.getElementById('device-list');
const logListElem = document.getElementById('log-list');

// 弹窗元素
const modalOverlay = document.getElementById('policy-modal');
const modalTitle = document.getElementById('modal-title');
const policyForm = document.getElementById('policy-form');
const formPolicyId = document.getElementById('form-policy-id');
const formPolicyName = document.getElementById('form-policy-name');
const formPolicyDesc = document.getElementById('form-policy-desc');
const formPolicyUrls = document.getElementById('form-policy-urls');
const formPolicyProcesses = document.getElementById('form-policy-processes');
const chkDevTools = document.getElementById('chk-devtools');
const chkInPrivate = document.getElementById('chk-inprivate');
const chkExtensions = document.getElementById('chk-extensions');
const chkProfile = document.getElementById('chk-profile');
const chkDoh = document.getElementById('chk-doh');
const chkTaskMgr = document.getElementById('chk-taskmgr');
const chkRegedit = document.getElementById('chk-regedit');

// 登录与鉴权状态管理
const AUTH_TOKEN_KEY = 'eduguard_auth_token';

function getAuthToken() {
  return localStorage.getItem(AUTH_TOKEN_KEY) || '';
}

function setAuthToken(token) {
  if (token) {
    localStorage.setItem(AUTH_TOKEN_KEY, token);
  } else {
    localStorage.removeItem(AUTH_TOKEN_KEY);
  }
}

function clearAuthToken() {
  localStorage.removeItem(AUTH_TOKEN_KEY);
}

// 登录遮罩 DOM 引用
const loginOverlay = document.getElementById('login-overlay');
const loginForm = document.getElementById('login-form');
const loginUsername = document.getElementById('login-username');
const loginPassword = document.getElementById('login-password');
const loginError = document.getElementById('login-error');
const btnLoginSubmit = document.getElementById('btn-login-submit');
const btnLogout = document.getElementById('btn-logout');

function showLoginModal(errorMsg = '') {
  if (loginOverlay) {
    loginOverlay.classList.remove('hidden');
    if (errorMsg) {
      loginError.textContent = errorMsg;
      loginError.style.display = 'block';
    } else {
      loginError.style.display = 'none';
    }
    setTimeout(() => {
      if (loginPassword) loginPassword.focus();
    }, 100);
  }
}

function hideLoginModal() {
  if (loginOverlay) {
    loginOverlay.classList.add('hidden');
    if (loginError) loginError.style.display = 'none';
    if (loginPassword) loginPassword.value = '';
  }
}

function handleUnauthorized() {
  clearAuthToken();
  showLoginModal('登录会话已失效或尚未登录，请验证管理员密码');
}

// Toast 提示
let toastTimer = null;
function showToast(message, isError = false) {
  const toast = document.getElementById('toast');
  if (!toast) return;
  toast.textContent = message;
  toast.style.background = isError ? '#ef4444' : '#1e293b';
  toast.classList.add('show');
  if (toastTimer) clearTimeout(toastTimer);
  toastTimer = setTimeout(() => toast.classList.remove('show'), 3000);
}

// 写操作超时与请求封装
const WRITE_TIMEOUT_MS = 5000;

function makeTimeoutSignal(ms) {
  if (typeof AbortSignal !== 'undefined' && typeof AbortSignal.timeout === 'function') {
    return AbortSignal.timeout(ms);
  }
  return undefined;
}

async function requestJson(url, method, body) {
  const options = { method };
  const signal = makeTimeoutSignal(WRITE_TIMEOUT_MS);
  if (signal) options.signal = signal;
  
  const headers = {};
  const token = getAuthToken();
  if (token) {
    headers['Authorization'] = `Bearer ${token}`;
  }

  if (body !== undefined) {
    headers['Content-Type'] = 'application/json';
    options.body = JSON.stringify(body);
  }
  options.headers = headers;

  const res = await fetch(url, options);
  if (res.status === 401 && !url.includes('/api/login')) {
    handleUnauthorized();
  }
  return res;
}

// 1. 获取全局状态
async function fetchStatus() {
  try {
    const res = await fetch('/api/status', { signal: makeTimeoutSignal(2500) });
    if (!res.ok) throw new Error('HTTP ' + res.status);
    const data = await res.json();

    const statusText = document.getElementById('status-text');
    const pulseDot = document.querySelector('.pulse-dot');
    if (statusText) statusText.textContent = '服务正常运行中';
    if (pulseDot) pulseDot.style.display = 'inline-block';
    if (serverStatusElem) {
      serverStatusElem.style.background = '#dcfce7';
      serverStatusElem.style.color = '#15803d';
    }

    onlineCountElem.textContent = data.onlineDevices;
    totalCountElem.textContent = data.totalDevices;
    devicesOnlineNum.textContent = data.onlineDevices;

    const teacherIpText = document.getElementById('teacher-ip-text');
    if (teacherIpText) {
      const currentHost = window.location.hostname;
      if (currentHost && currentHost !== 'localhost' && currentHost !== '127.0.0.1') {
        teacherIpText.textContent = `${currentHost}:3000`;
      } else if (Array.isArray(data.serverIps) && data.serverIps.length > 0) {
        const mainIp = data.serverIps.find(i => i.ip.startsWith('192.168.')) || data.serverIps[0];
        teacherIpText.textContent = `${mainIp.ip}:3000`;
      }
    }

    isGlobalEnforced = data.isGlobalEnforced;
    activePolicyId = data.activePolicy?.id || null;

    if (isGlobalEnforced && data.activePolicy) {
      heroBanner.classList.remove('unlocked');
      heroBadge.textContent = '🛡️ 管控已生效';
      heroBadge.style.background = 'rgba(16, 185, 129, 0.25)';
      heroTitle.textContent = `当前执行策略：${data.activePolicy.name}`;
      heroDesc.textContent = `Edge 浏览器仅放行 ${data.activePolicy.urlAllowlist?.length || 0} 个教学网址，其余外网与娱乐应用已全量阻断。`;
    } else {
      heroBanner.classList.add('unlocked');
      heroBadge.textContent = '🌐 自由上网模式';
      heroBadge.style.background = 'rgba(245, 158, 11, 0.3)';
      heroTitle.textContent = '当前处于自由上网模式';
      heroDesc.textContent = '所有学生机已解除 Edge 拦截限制，允许全网访问。';
    }

    renderLogs(data.logs || []);
  } catch (err) {
    console.error('获取系统状态失败:', err);
    const statusText = document.getElementById('status-text');
    const pulseDot = document.querySelector('.pulse-dot');
    if (statusText) statusText.textContent = '服务连接中断';
    if (pulseDot) pulseDot.style.display = 'none';
    if (serverStatusElem) {
      serverStatusElem.style.background = '#fee2e2';
      serverStatusElem.style.color = '#b91c1c';
    }
    // 必须清空计数：否则断线后仍显示最后一次的在线台数，教师会据此误判机房状态
    if (onlineCountElem) onlineCountElem.textContent = '--';
    if (totalCountElem) totalCountElem.textContent = '--';
    if (devicesOnlineNum) devicesOnlineNum.textContent = '--';
    if (deviceListElem) deviceListElem.innerHTML =
      '<div style="grid-column: 1 / -1; padding: 24px; text-align: center; color: #b91c1c; background: #fef2f2; border-radius: 8px; border: 1px dashed #fca5a5;">无法连接到教师端服务，请检查服务是否已启动</div>';
  }
}

// 2. 获取并渲染策略列表
async function fetchPolicies() {
  try {
    const res = await fetch('/api/policies', { signal: makeTimeoutSignal(3000) });
    currentPolicies = await res.json();
    renderPolicies(currentPolicies);
  } catch (err) {
    console.error('获取策略列表失败:', err);
  }
}

function escapeHtml(str) {
  if (!str) return '';
  return String(str)
    .replace(/&/g, '&amp;')
    .replace(/</g, '&lt;')
    .replace(/>/g, '&gt;')
    .replace(/"/g, '&quot;')
    .replace(/'/g, '&#039;');
}

function renderPolicies(policies) {
  policyListElem.innerHTML = '';

  policies.forEach(p => {
    const isRunning = isGlobalEnforced && activePolicyId === p.id;
    const card = document.createElement('div');
    card.className = `policy-item-card ${isRunning ? 'active-running' : ''}`;

    const urls = p.urlAllowlist || [];
    const urlTagsHtml = urls.slice(0, 5).map(u => `<span class="url-tag" title="${escapeHtml(u)}">${escapeHtml(u)}</span>`).join('') +
      (urls.length > 5 ? `<span class="url-tag">+${urls.length - 5} 个...</span>` : '');

    card.innerHTML = `
      <div class="policy-top">
        <div class="policy-title-wrap">
          <span class="policy-name">${escapeHtml(p.name)}</span>
          ${isRunning ? '<span class="policy-badge badge-active">正在全机房运行</span>' : ''}
        </div>
      </div>
      <p class="policy-desc">${escapeHtml(p.description || '无详细说明')}</p>
      <div class="url-tags">${urlTagsHtml}</div>
      <div class="policy-actions">
        <div>
          <button class="btn btn-primary" onclick="pushPolicy('${escapeHtml(p.id)}')">
            立即推送到全机房
          </button>
        </div>
        <div class="policy-action-btns">
          <button class="btn btn-outline-sm" onclick="openEditModal('${escapeHtml(p.id)}')">编辑</button>
          <button class="btn btn-outline-sm" onclick="deletePolicy('${escapeHtml(p.id)}')" style="color: #ef4444;">🗑️</button>
        </div>
      </div>
    `;
    policyListElem.appendChild(card);
  });
}

// 3. 获取并渲染设备列表
async function fetchDevices() {
  try {
    const res = await fetch('/api/devices', { signal: makeTimeoutSignal(3000) });
    const devices = await res.json();
    renderDevices(devices);
  } catch (err) {
    console.error('获取设备列表失败:', err);
  }
}

function renderDevices(devices) {
  deviceListElem.innerHTML = '';
  if (devices.length === 0) {
    deviceListElem.innerHTML = `
      <div style="grid-column: 1 / -1; padding: 24px; text-align: center; color: #94a3b8; background: #f8fafc; border-radius: 8px; border: 1px dashed #cbd5e1;">
        <p>暂无连接的学生机。请在学生电脑运行 <strong>EduGuard.Tray.exe</strong></p>
      </div>
    `;
    return;
  }

  devices.forEach(dev => {
    const card = document.createElement('div');
    card.className = `device-card ${dev.online ? 'online' : 'offline'}`;
    const safeHost = escapeHtml(dev.hostname || dev.machineId || '设备');
    const safeIp = escapeHtml(dev.ipAddress || '127.0.0.1');
    card.innerHTML = `
      <div class="device-header">
        <span class="device-name">🖥️ ${safeHost}</span>
        <span class="device-status-dot ${dev.online ? 'dot-online' : 'dot-offline'}" title="${dev.online ? '在线' : '离线'}"></span>
      </div>
      <div class="device-meta">
        <div>IP: <code>${safeIp}</code></div>
        <div>状态: ${dev.online ? (dev.isPolicyEnforced ? 'Edge 策略锁定中' : '正常') : '已离线'}</div>
        <div style="font-size: 11px; color: #94a3b8;">最近心跳: ${dev.lastSeen ? new Date(dev.lastSeen).toLocaleTimeString() : '刚刚'}</div>
      </div>
    `;
    deviceListElem.appendChild(card);
  });
}

let lastLogsSignature = '';
function renderLogs(logs) {
  // 日志未变化时不重建 DOM，避免每 3 秒轮询把滚动位置重置回顶部
  const signature = (logs || []).map(l => l.id).join('|');
  if (signature === lastLogsSignature) return;
  lastLogsSignature = signature;
  const prevScrollTop = logListElem.scrollTop;
  logListElem.innerHTML = '';
  if (logs.length === 0) {
    logListElem.innerHTML = '<div style="color: #94a3b8; font-size: 12px;">暂无管控广播记录</div>';
    return;
  }
  logs.forEach(log => {
    const item = document.createElement('div');
    item.className = 'log-entry';
    item.innerHTML = `
      <span class="log-time">${escapeHtml(log.time)}</span>
      <span class="log-action">[${escapeHtml(log.action)}]</span>
      <span class="log-detail">${escapeHtml(log.detail)}</span>
    `;
    logListElem.appendChild(item);
  });
  logListElem.scrollTop = prevScrollTop;
}

// 统一描述送达结果：deliveredCount 是收到学生端回执（ack）的台数，sentCount 是实际发出消息的台数
function formatDelivery(data) {
  const acked = data.deliveredCount || 0;
  const sent = typeof data.sentCount === 'number' ? data.sentCount : acked;
  if (sent === 0) return '当前没有在线学生机';
  if (acked >= sent) return `${acked} 台在线学生机已确认收到`;
  return `已发送至 ${sent} 台，其中 ${acked} 台已确认收到（其余可能正忙或连接异常）`;
}

// 4. 操作函数：下发与解除
window.pushPolicy = async function(id) {
  try {
    const res = await requestJson(`/api/push/${id}`, 'POST');
    const data = await res.json();
    if (res.ok && data.success) {
      showToast(`策略【${data.policy.name}】已下发：${formatDelivery(data)}`);
      await fetchStatus();
      await fetchPolicies();
    } else {
      showToast(data.error || '下发策略失败', true);
    }
  } catch (err) {
    showToast('下发策略失败: ' + err.message, true);
  }
};

window.deletePolicy = async function(id) {
  if (!confirm('确定要删除该策略模板吗？')) return;
  try {
    const res = await requestJson(`/api/policies/${id}`, 'DELETE');
    if (res.ok) {
      showToast('策略已删除');
      await fetchPolicies();
      await fetchStatus();
    } else {
      const errData = await res.json().catch(() => ({}));
      showToast(errData.error || '删除失败', true);
    }
  } catch (err) {
    showToast('删除失败: ' + err.message, true);
  }
};

document.getElementById('btn-global-clear').addEventListener('click', async () => {
  if (!confirm('确定要一键解除全机房所有电脑的上网限制吗？学生将恢复全网自由访问。')) return;
  try {
    const res = await requestJson('/api/clear', 'POST');
    const data = await res.json();
    if (res.ok && data.success) {
      showToast(`解除限制指令已下发：${formatDelivery(data)}`);
      await fetchStatus();
      await fetchPolicies();
    } else {
      showToast(data.error || '解除限制失败', true);
    }
  } catch (err) {
    showToast('解除限制失败: ' + err.message, true);
  }
});

// 5. 模态弹窗逻辑
document.getElementById('btn-create-policy').addEventListener('click', () => {
  modalTitle.textContent = '新建课程白名单策略';
  formPolicyId.value = '';
  formPolicyName.value = '';
  formPolicyDesc.value = '';
  formPolicyUrls.value = "smartedu.cn\nicourse163.org\nalicdn.com\nbdstatic.com";
  formPolicyProcesses.value = "chrome\nfirefox\nopera\nbrave\n360chrome\n360se\nsogouexplorer\nqqbrowser\n2345explorer\nsteam\nepicgameslauncher\nwegame";
  chkDevTools.checked = true;
  chkInPrivate.checked = true;
  chkExtensions.checked = true;
  chkProfile.checked = true;
  chkDoh.checked = true;
  chkTaskMgr.checked = false;
  chkRegedit.checked = false;
  modalOverlay.style.display = 'flex';
});

window.openEditModal = function(id) {
  const policy = currentPolicies.find(p => p.id === id);
  if (!policy) return;

  modalTitle.textContent = '编辑课程白名单策略';
  formPolicyId.value = policy.id;
  formPolicyName.value = policy.name;
  formPolicyDesc.value = policy.description || '';
  formPolicyUrls.value = (policy.urlAllowlist || []).join('\n');
  formPolicyProcesses.value = (policy.processBlacklist || [
    "chrome", "firefox", "opera", "brave", "360chrome", "360se",
    "sogouexplorer", "qqbrowser", "2345explorer", "steam", "epicgameslauncher", "wegame"
  ]).join('\n');
  chkDevTools.checked = policy.disableDevTools !== false;
  chkInPrivate.checked = policy.disableInPrivate !== false;
  chkExtensions.checked = policy.disableExtensions !== false;
  chkProfile.checked = policy.disableNewProfile !== false;
  chkDoh.checked = policy.disableDnsOverHttps !== false;
  chkTaskMgr.checked = policy.disableTaskManager === true;
  chkRegedit.checked = policy.disableRegedit === true;

  modalOverlay.style.display = 'flex';
};

document.getElementById('btn-close-modal').addEventListener('click', () => {
  modalOverlay.style.display = 'none';
});
document.getElementById('btn-cancel-modal').addEventListener('click', () => {
  modalOverlay.style.display = 'none';
});

policyForm.addEventListener('submit', async (e) => {
  e.preventDefault();

  const urls = formPolicyUrls.value
    .split('\n')
    .map(u => u.trim())
    .filter(u => u.length > 0);

  const processes = formPolicyProcesses.value
    .split('\n')
    .map(p => p.trim())
    .filter(p => p.length > 0);

  if (urls.length === 0) {
    showToast('请至少输入一个放行网址', true);
    return;
  }

  const payload = {
    id: formPolicyId.value || undefined,
    name: formPolicyName.value.trim(),
    description: formPolicyDesc.value.trim(),
    urlAllowlist: urls,
    processBlacklist: processes,
    disableDevTools: chkDevTools.checked,
    disableInPrivate: chkInPrivate.checked,
    disableExtensions: chkExtensions.checked,
    disableNewProfile: chkProfile.checked,
    disableDnsOverHttps: chkDoh.checked,
    disableTaskManager: chkTaskMgr.checked,
    disableRegedit: chkRegedit.checked,
    isActive: true
  };

  try {
    const res = await requestJson('/api/policies', 'POST', payload);
    if (res.ok) {
      showToast('策略已成功保存！');
      modalOverlay.style.display = 'none';
      await fetchPolicies();
    } else {
      const errData = await res.json().catch(() => ({}));
      showToast(errData.error || '保存策略失败', true);
    }
  } catch (err) {
    showToast('保存策略失败: ' + err.message, true);
  }
});

document.getElementById('btn-refresh-devices').addEventListener('click', () => {
  fetchDevices();
  showToast('已刷新设备列表');
});

// 课堂广播与全机房控制
document.getElementById('btn-send-broadcast').addEventListener('click', async () => {
  const input = document.getElementById('input-broadcast-msg');
  const msg = input.value.trim();
  if (!msg) {
    showToast('请输入广播通知内容', true);
    return;
  }

  try {
    const res = await requestJson('/api/remote/notify', 'POST', { message: msg });
    const data = await res.json();
    if (res.ok) {
      showToast(`广播已发送：${formatDelivery(data)}`);
      input.value = '';
    } else {
      showToast(data.error || '发送失败', true);
    }
  } catch (err) {
    showToast('发送广播失败: ' + err.message, true);
  }
});

document.getElementById('btn-remote-reboot').addEventListener('click', async () => {
  if (!confirm('⚠️ 确定要向全机房所有在线电脑发送【统一重启】指令吗？\n学生机将在 10 秒后自动重启。')) return;

  try {
    const res = await requestJson('/api/remote/reboot', 'POST');
    const data = await res.json();
    if (res.ok) {
      showToast(`重启指令已下发：${formatDelivery(data)}`);
    } else {
      showToast(data.error || '下发重启指令失败', true);
    }
  } catch (err) {
    showToast('下发重启指令失败: ' + err.message, true);
  }
});

document.getElementById('btn-remote-shutdown').addEventListener('click', async () => {
  if (!confirm('⚠️ 确定要向全机房所有在线电脑发送【统一关机】指令吗？\n学生机将在 10 秒后自动关机。')) return;

  try {
    const res = await requestJson('/api/remote/shutdown', 'POST');
    const data = await res.json();
    if (res.ok) {
      showToast(`关机指令已下发：${formatDelivery(data)}`);
    } else {
      showToast(data.error || '下发关机指令失败', true);
    }
  } catch (err) {
    showToast('下发关机指令失败: ' + err.message, true);
  }
});

// 6. 教师账号与权限管理弹窗逻辑
const usersModal = document.getElementById('users-modal');
const usersListContainer = document.getElementById('users-list-container');
const userForm = document.getElementById('user-form');
const inputUserUsername = document.getElementById('input-user-username');
const inputUserName = document.getElementById('input-user-name');
const inputUserPassword = document.getElementById('input-user-password');
const userFormTitle = document.getElementById('user-form-title');

async function fetchUsers() {
  try {
    const res = await requestJson('/api/users', 'GET');
    if (res.ok) {
      const users = await res.json();
      renderUsers(users);
    }
  } catch (err) {
    console.error('获取教师账号列表失败:', err);
  }
}

function renderUsers(users) {
  if (!usersListContainer) return;
  usersListContainer.innerHTML = '';
  if (!Array.isArray(users) || users.length === 0) {
    usersListContainer.innerHTML = '<div style="color: #94a3b8; font-size: 13px; text-align: center; padding: 12px;">暂无账号数据</div>';
    return;
  }

  users.forEach(u => {
    const row = document.createElement('div');
    row.className = 'user-item-row';
    const isAdmin = (u.username || '').toLowerCase() === 'admin';

    const infoMain = document.createElement('div');
    infoMain.className = 'user-info-main';
    infoMain.innerHTML = `
      <span class="user-name-text">👤 ${escapeHtml(u.name || u.username)}</span>
      <span class="user-username-badge">${escapeHtml(u.username)}</span>
      <span class="${isAdmin ? 'user-tag-admin' : 'user-tag-teacher'}">${isAdmin ? '🛡️ 主管理员' : '任课教师'}</span>
    `;

    const actions = document.createElement('div');
    actions.className = 'user-row-actions';

    const editBtn = document.createElement('button');
    editBtn.className = 'btn btn-outline-sm';
    editBtn.style.fontSize = '11px';
    editBtn.textContent = '修改密码';
    editBtn.onclick = () => window.editUser(u.username, u.name || '');
    actions.appendChild(editBtn);

    if (!isAdmin) {
      const delBtn = document.createElement('button');
      delBtn.className = 'btn btn-outline-sm';
      delBtn.style.color = '#ef4444';
      delBtn.style.fontSize = '11px';
      delBtn.textContent = '🗑️ 删除';
      delBtn.onclick = () => window.deleteUser(u.username);
      actions.appendChild(delBtn);
    }

    row.appendChild(infoMain);
    row.appendChild(actions);
    usersListContainer.appendChild(row);
  });
}

window.editUser = function(username, name) {
  if (inputUserUsername) {
    inputUserUsername.value = username;
    inputUserUsername.readOnly = true;
  }
  if (inputUserName) inputUserName.value = name;
  if (inputUserPassword) {
    inputUserPassword.value = '';
    inputUserPassword.focus();
  }
  if (userFormTitle) userFormTitle.textContent = `🔑 修改账号【${username}】密码`;
};

window.deleteUser = async function(username) {
  if (!confirm(`确定要删除教师账号【${username}】吗？`)) return;
  try {
    const res = await requestJson(`/api/users/${encodeURIComponent(username)}`, 'DELETE');
    const data = await res.json();
    if (res.ok) {
      showToast(`已删除教师账号: ${username}`);
      renderUsers(data.users || []);
    } else {
      showToast(data.error || '删除失败', true);
    }
  } catch (err) {
    showToast('删除账号失败: ' + err.message, true);
  }
};

const btnOpenUsersModal = document.getElementById('btn-open-users-modal');
if (btnOpenUsersModal) {
  btnOpenUsersModal.addEventListener('click', async () => {
    if (userForm) userForm.reset();
    if (inputUserUsername) inputUserUsername.readOnly = false;
    if (userFormTitle) userFormTitle.textContent = '➕ 开通 / 修改教师账号';
    await fetchUsers();
    if (usersModal) usersModal.style.display = 'flex';
  });
}

document.getElementById('btn-close-users-modal')?.addEventListener('click', () => {
  if (usersModal) usersModal.style.display = 'none';
});

document.getElementById('btn-cancel-users-modal')?.addEventListener('click', () => {
  if (usersModal) usersModal.style.display = 'none';
});

if (userForm) {
  userForm.addEventListener('submit', async (e) => {
    e.preventDefault();
    const username = inputUserUsername.value.trim();
    const name = inputUserName.value.trim();
    const password = inputUserPassword.value.trim();

    if (!username || !password) {
      showToast('账号和密码不能为空', true);
      return;
    }

    try {
      const res = await requestJson('/api/users', 'POST', { username, name, password });
      const data = await res.json();
      if (res.ok) {
        const isAdmin = username.toLowerCase() === 'admin';
        showToast(isAdmin
          ? (data.adminPasswordChanged
              ? `主管理员密码已更新，并已即时同步至全机房学生端！`
              : `主管理员账号信息已保存（密码未变化，未触发同步）`)
          : `教师账号【${username}】保存成功！`);
        userForm.reset();
        inputUserUsername.readOnly = false;
        if (userFormTitle) userFormTitle.textContent = '➕ 开通 / 修改教师账号';
        renderUsers(data.users || []);
      } else {
        showToast(data.error || '保存账号失败', true);
      }
    } catch (err) {
      showToast('保存账号失败: ' + err.message, true);
    }
  });
}

// 7. 登录与退出逻辑
if (loginForm) {
  loginForm.addEventListener('submit', async (e) => {
    e.preventDefault();
    const username = (loginUsername ? loginUsername.value.trim() : 'admin') || 'admin';
    const password = loginPassword ? loginPassword.value : '';

    if (!password) {
      if (loginError) {
        loginError.textContent = '请输入管理员密码';
        loginError.style.display = 'block';
      }
      return;
    }

    const btnText = btnLoginSubmit?.querySelector('.btn-login-text');
    const btnSpinner = btnLoginSubmit?.querySelector('.btn-login-spinner');
    if (btnText) btnText.style.display = 'none';
    if (btnSpinner) btnSpinner.style.display = 'inline';
    if (btnLoginSubmit) btnLoginSubmit.disabled = true;

    try {
      const res = await fetch('/api/login', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({ username, password })
      });
      const data = await res.json();
      if (res.ok && data.success && data.token) {
        setAuthToken(data.token);
        hideLoginModal();
        const welcomeName = data.user?.name || data.user?.username || '教师';
        showToast(`登录成功！欢迎【${welcomeName}】进入 EduGuard 教师控制台`);
        startDashboard();
      } else {
        if (loginError) {
          loginError.textContent = data.error || '账号或密码错误';
          loginError.style.display = 'block';
        }
        if (loginPassword) {
          loginPassword.focus();
          loginPassword.select();
        }
      }
    } catch (err) {
      if (loginError) {
        loginError.textContent = '连接服务器失败: ' + err.message;
        loginError.style.display = 'block';
      }
    } finally {
      if (btnText) btnText.style.display = 'inline';
      if (btnSpinner) btnSpinner.style.display = 'none';
      if (btnLoginSubmit) btnLoginSubmit.disabled = false;
    }
  });
}

if (btnLogout) {
  btnLogout.addEventListener('click', async () => {
    if (!confirm('确定要退出当前管理控制台吗？')) return;
    try {
      await requestJson('/api/logout', 'POST');
    } catch {}
    clearAuthToken();
    showLoginModal();
    showToast('已安全退出管理后台');
  });
}

// 8. 控制台启动与鉴权探测
let isPolling = false;
let pollTimer = null;

async function startDashboard() {
  await fetchStatus();
  await fetchPolicies();
  await fetchDevices();

  if (!pollTimer) {
    pollTimer = setInterval(async () => {
      if (isPolling) return;
      if (!getAuthToken()) return;
      isPolling = true;
      try {
        await fetchStatus();
        await fetchDevices();
      } catch (e) {
      } finally {
        isPolling = false;
      }
    }, 3000);
  }
}

async function checkAuthAndInit() {
  const token = getAuthToken();
  if (!token) {
    showLoginModal();
    // 允许未登录状态下先渲染基础状态
    fetchStatus().catch(() => {});
    return;
  }

  try {
    const res = await requestJson('/api/check-auth', 'GET');
    if (res.ok) {
      hideLoginModal();
      startDashboard();
    } else {
      clearAuthToken();
      showLoginModal('登录凭据已过期，请重新登录');
      fetchStatus().catch(() => {});
    }
  } catch (err) {
    // 若服务临时无响应，先展示登录
    showLoginModal();
  }
}

checkAuthAndInit();
