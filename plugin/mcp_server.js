'use strict';

const fs = require('fs');
const path = require('path');
const os = require('os');
const { spawn } = require('child_process');
const readline = require('readline');

const APP_URI = 'ui://account-switcher/launcher.html';
const SERVER_INFO = { name: 'account-switcher', version: '1.18.0' };
const PROTOCOL_VERSION = '2025-03-26';
const MAX_LOG_BYTES = 256 * 1024;

function readLauncherConfig() {
  const cfgPath = path.join(__dirname, 'launcher-config.json');
  try {
    return JSON.parse(fs.readFileSync(cfgPath, 'utf8'));
  } catch {
    return {};
  }
}

function getSwitcherExe() {
  const cfg = readLauncherConfig();
  if (
    cfg.switcherExePath &&
    typeof cfg.switcherExePath === 'string' &&
    path.isAbsolute(cfg.switcherExePath) &&
    path.basename(cfg.switcherExePath).toLowerCase() === 'antigravity switcher.exe' &&
    fs.existsSync(cfg.switcherExePath)
  ) {
    return cfg.switcherExePath;
  }
  return '';
}

function isValidProfileId(id) {
  return typeof id === 'string' && /^[a-z0-9_][a-z0-9_-]{0,63}$/i.test(id);
}

const EFFORT_SUFFIX_RE = /\s*\(\s*(high|xhigh|medium|low|extra|max|minimal|none|thinking)\s*\)\s*$/i;

function getDistinctBaseModelCount(models) {
  if (!Array.isArray(models)) return 0;
  const seen = new Set();
  for (const raw of models) {
    if (typeof raw !== 'string') continue;
    const trimmed = raw.trim();
    if (!trimmed) continue;
    const cleaned = trimmed.replace(EFFORT_SUFFIX_RE, '').trim() || trimmed;
    seen.add(cleaned.toLowerCase());
  }
  return seen.size;
}

function maskEmail(email) {
  if (!email) return '';
  const s = String(email);
  const at = s.indexOf('@');
  if (at <= 0) return s.length <= 2 ? '••' : s.slice(0, 2) + '••••';
  const local = s.slice(0, at);
  const domain = s.slice(at);
  const prefix = local.length <= 2 ? local.slice(0, 1) : local.slice(0, 2);
  return prefix + '••••' + domain;
}

function getProfilesJsonPath() {
  const localAppData = process.env.LOCALAPPDATA || path.join(os.homedir(), 'AppData', 'Local');
  return path.join(localAppData, 'AntigravitySwitcher', 'profiles.json');
}

function readAccountsSummary() {
  const p = getProfilesJsonPath();
  const exe = getSwitcherExe();
  const base = {
    switcherAvailable: Boolean(exe),
    switcherExePath: exe,
    activeProfileId: '',
    language: 'en',
    themeMode: 'dark',
    accounts: [],
  };
  if (!fs.existsSync(p)) return base;

  try {
    const raw = JSON.parse(fs.readFileSync(p, 'utf8'));
    base.activeProfileId = raw.ActiveProfileId || '';
    base.language = raw.Language === 'fa' ? 'fa' : 'en';
    base.themeMode = raw.ThemeMode || 'dark';
    const privacyMode = Boolean(raw.PrivacyMode);
    const profiles = Array.isArray(raw.Profiles) ? raw.Profiles : [];

    // Return ONLY non-secret display fields & quota summary
    base.accounts = profiles
      .filter((item) => item && typeof item === 'object')
      .map((item) => {
      const hasEmail = Boolean(item.AccountEmail && String(item.AccountEmail).trim());
      const rawEmail = hasEmail ? String(item.AccountEmail).trim() : '';
      const displayName = hasEmail
        ? (privacyMode ? maskEmail(rawEmail) : rawEmail)
        : (item.Name || item.Id);
      const q = item.Quota || null;
      let weeklyPct = null;
      let fiveHourPct = null;
      let modelCount = 0;
      let updatedAt = '';

      if (q && Array.isArray(q.Groups)) {
        updatedAt = q.UpdatedAt || '';
        for (const g of q.Groups) {
          if (!g || !Array.isArray(g.Buckets)) continue;
          for (const b of g.Buckets) {
            if (!b || typeof b.RemainingFraction !== 'number' || b.RemainingFraction < 0) continue;
            const pct = Math.round(Math.max(0, Math.min(1, b.RemainingFraction)) * 100);
            if (String(b.Window).toLowerCase() === 'weekly') weeklyPct = pct;
            if (String(b.Window).toLowerCase() === '5h') fiveHourPct = pct;
          }
        }
        modelCount = getDistinctBaseModelCount(q.AvailableModels);
      }

      return {
        id: item.Id || '',
        displayName,
        isActive: String(item.Id || '').toLowerCase() === String(base.activeProfileId).toLowerCase(),
        weeklyPct,
        fiveHourPct,
        modelCount,
        updatedAt,
      };
    });
  } catch {
    // Keep safe defaults
  }

  return base;
}

function logSwitchEvent(msg) {
  let lockFd = null;
  let lockFile = '';
  try {
    const localAppData = process.env.LOCALAPPDATA || path.join(os.homedir(), 'AppData', 'Local');
    const dir = path.join(localAppData, 'AntigravitySwitcher');
    fs.mkdirSync(dir, { recursive: true });
    const logPath = path.join(dir, 'switch.log');
    lockFile = path.join(dir, 'switch.log.lock');

    // Clear stale lockfile left behind by an abruptly killed process
    try {
      if (fs.existsSync(lockFile) && Date.now() - fs.statSync(lockFile).mtimeMs > 5000) {
        fs.unlinkSync(lockFile);
      }
    } catch {}

    try {
      let attempts = 0;
      while (attempts < 5 && lockFd === null) {
        try {
          lockFd = fs.openSync(lockFile, 'wx');
        } catch {
          attempts++;
          if (attempts < 5 && typeof Atomics !== 'undefined' && typeof SharedArrayBuffer !== 'undefined') {
            try { Atomics.wait(new Int32Array(new SharedArrayBuffer(4)), 0, 0, 20); } catch {}
          }
        }
      }
    } catch {}

    if (lockFd !== null) {
      try {
        if (fs.existsSync(logPath) && fs.statSync(logPath).size >= MAX_LOG_BYTES) {
          const oldPath = logPath + '.old';
          if (fs.existsSync(oldPath)) fs.unlinkSync(oldPath);
          fs.renameSync(logPath, oldPath);
        }
      } catch {}
    }
    const line = `${new Date().toISOString()} [mcp] ${msg}\n`;
    fs.appendFileSync(logPath, line, 'utf8');
  } catch {} finally {
    if (lockFd !== null) {
      try { fs.closeSync(lockFd); } catch {}
      try { fs.unlinkSync(lockFile); } catch {}
    }
  }
}

function spawnDetachedChecked(exe, args, cwd, label) {
  return new Promise((resolve, reject) => {
    let settled = false;
    const finishOk = () => {
      if (settled) return;
      settled = true;
      resolve();
    };
    const finishErr = (err) => {
      if (settled) return;
      settled = true;
      reject(new Error(`Failed to launch Antigravity Switcher.exe${label ? ' (' + label + ')' : ''}: ` + String(err && err.message || err)));
    };
    try {
      const child = spawn(exe, args, { cwd, detached: true, stdio: 'ignore', windowsHide: false });
      child.once('error', finishErr);
      child.once('spawn', () => {
        try { child.unref(); } catch {}
        finishOk();
      });
    } catch (err) {
      finishErr(err);
    }
  });
}

function spawnOutsideJob(args) {
  const exe = getSwitcherExe();
  if (!exe) {
    return Promise.reject(new Error('Antigravity Switcher.exe path is not configured. Re-add the shortcut from the desktop app.'));
  }
  const cwd = path.dirname(exe);
  const quotedArgs = args.map((a) => `"${String(a).replace(/"/g, '')}"`).join(' ');
  const cmdLine = `"${exe}"${quotedArgs ? ' ' + quotedArgs : ''}`;

  // Primary: launch via WMI Win32_Process.Create using -EncodedCommand (zero quote-escaping issues)
  // so the process runs completely OUTSIDE Antigravity/language_server's Windows Job Object.
  if (process.platform === 'win32') {
    return new Promise((resolve, reject) => {
      const psEsc = (s) => String(s).replace(/'/g, "''");
      const psScript = `$r = Invoke-CimMethod -ClassName Win32_Process -MethodName Create -Arguments @{ CommandLine = '${psEsc(cmdLine)}'; CurrentDirectory = '${psEsc(cwd)}' }; if ($r.ReturnValue -ne 0) { exit $r.ReturnValue }`;
      const encoded = Buffer.from(psScript, 'utf16le').toString('base64');
      logSwitchEvent(`spawnOutsideJob START args=[${args.join(',')}]`);

      const ps = spawn('powershell.exe', ['-NoProfile', '-NonInteractive', '-WindowStyle', 'Hidden', '-EncodedCommand', encoded], {
        stdio: 'ignore',
        windowsHide: true,
      });
      let fellBack = false;
      const fallback = (reason) => {
        if (fellBack) return;
        fellBack = true;
        logSwitchEvent(`WMI fallback (${reason})`);
        spawnDetachedChecked(exe, args, cwd, reason).then(resolve, reject);
      };
      ps.once('error', (err) => fallback(String(err && err.message || err)));
      ps.once('exit', (code) => {
        if (code === 0) {
          logSwitchEvent(`WMI OK args=[${args.join(',')}]`);
          resolve();
        } else {
          fallback(`exit=${code}`);
        }
      });
    });
  }

  return spawnDetachedChecked(exe, args, cwd, '');
}

function runSyncAll() {
  return new Promise((resolve) => {
    const exe = getSwitcherExe();
    if (!exe) {
      resolve({ ok: false, error: 'Antigravity Switcher.exe not found' });
      return;
    }
    const child = spawn(exe, ['--sync-all'], {
      cwd: path.dirname(exe),
      stdio: ['ignore', 'pipe', 'pipe'],
      windowsHide: true,
    });
    let stdoutBuf = '';
    let stderrBuf = '';
    const appendCapped = (cur, chunk) => {
      const next = cur + chunk.toString('utf8');
      return next.length > 8192 ? next.slice(next.length - 8192) : next;
    };
    if (child.stdout) child.stdout.on('data', (d) => { stdoutBuf = appendCapped(stdoutBuf, d); });
    if (child.stderr) child.stderr.on('data', (d) => { stderrBuf = appendCapped(stderrBuf, d); });

    let settled = false;
    const finish = (result) => {
      if (settled) return;
      settled = true;
      clearTimeout(timer);
      resolve(result);
    };

    const accountCount = Math.max(1, readAccountsSummary().accounts.length);
    const timeoutMs = Math.max(60000, Math.min(300000, accountCount * 35000 + 15000));

    const timer = setTimeout(() => {
      try {
        if (process.platform === 'win32' && child.pid) {
          const tk = spawn('taskkill.exe', ['/T', '/F', '/PID', String(child.pid)], { stdio: 'ignore', windowsHide: true });
          tk.on('error', () => {});
        } else {
          child.kill();
        }
      } catch {}
      finish({ ok: false, error: 'Sync timed out. Any interrupted swap will recover automatically on the next run.', summary: readAccountsSummary() });
    }, timeoutMs);

    child.on('close', (code) => {
      const summary = readAccountsSummary();
      const lines = (stdoutBuf || '').split(/\r?\n/).map((l) => l.trim()).filter(Boolean);
      const skipDetails = lines
        .filter((l) => l.startsWith('SKIP\t') || l.startsWith('ERROR'))
        .map((l) => l.replace(/^SKIP\t([^\t]+)\t?/, '$1: ').replace(/^ERROR:?\s*/, ''));
      if (code === 0) {
        finish({ ok: true, warning: skipDetails.join(' | '), summary });
      } else {
        const errText = skipDetails.join(' | ') || stderrBuf.trim() || `Sync failed (exit code ${code})`;
        logSwitchEvent(`runSyncAll FAILED exit=${code}`);
        finish({ ok: false, error: errText, summary });
      }
    });
    child.on('error', (err) => {
      finish({ ok: false, error: String(err && err.message || err), summary: readAccountsSummary() });
    });
  });
}

function delay(ms) {
  return new Promise((resolve) => setTimeout(resolve, ms));
}

async function waitForSwitcherLockIfPresent(lockPath, maxWaitMs) {
  if (!fs.existsSync(lockPath)) return true;
  const deadline = Date.now() + maxWaitMs;
  while (Date.now() < deadline) {
    try {
      const fd = fs.openSync(lockPath, 'r+');
      fs.closeSync(fd);
      return true;
    } catch (err) {
      const code = err && err.code;
      if (code === 'ENOENT') return true;
      if (code !== 'EBUSY' && code !== 'EPERM' && code !== 'EACCES') return true;
      await delay(60);
    }
  }
  return false;
}

function runSetLanguageCli(exe, lang) {
  return new Promise((resolve) => {
    const child = spawn(exe, ['--set-language', lang], {
      cwd: path.dirname(exe),
      stdio: ['ignore', 'pipe', 'pipe'],
      windowsHide: true,
    });
    let out = '';
    let errBuf = '';
    if (child.stdout) child.stdout.on('data', (d) => { out += d.toString('utf8'); });
    if (child.stderr) child.stderr.on('data', (d) => { errBuf += d.toString('utf8'); });
    let settled = false;
    const finish = (res) => {
      if (settled) return;
      settled = true;
      clearTimeout(timer);
      resolve(res);
    };
    const timer = setTimeout(() => {
      try { child.kill(); } catch {}
      finish({ ok: false, error: 'Timed out updating language.' });
    }, 10000);
    child.on('close', (code) => {
      if (code === 0) {
        finish({ ok: true });
      } else {
        const msg = out.trim().replace(/^ERROR:\s*/, '') || errBuf.trim() || `Exit code ${code}`;
        finish({ ok: false, error: msg });
      }
    });
    child.on('error', (err) => finish({ ok: false, error: String(err && err.message || err) }));
  });
}

async function updateLanguageSetting(lang) {
  const normalized = String(lang || '').toLowerCase() === 'fa' ? 'fa' : 'en';
  const exe = getSwitcherExe();
  if (exe) {
    const cliRes = await runSetLanguageCli(exe, normalized);
    return {
      ok: cliRes.ok,
      error: cliRes.error,
      summary: readAccountsSummary(),
    };
  }

  const p = getProfilesJsonPath();
  if (!fs.existsSync(p)) {
    return { ok: false, error: 'profiles.json not found.', summary: readAccountsSummary() };
  }
  const lockPath = path.join(path.dirname(p), 'switcher.agylock');
  const backupPath = p + '.bak';
  const tmp = `${p}.${process.pid}.${Date.now()}.tmp`;
  try {
    const lockFreeBeforeRead = await waitForSwitcherLockIfPresent(lockPath, 5000);
    if (!lockFreeBeforeRead) {
      return {
        ok: false,
        error: 'Another switch or sync operation is currently in progress. Please try again shortly.',
        summary: readAccountsSummary(),
      };
    }

    const originalText = fs.readFileSync(p, 'utf8');
    const raw = JSON.parse(originalText);
    if (!raw || typeof raw !== 'object' || Array.isArray(raw)) {
      throw new Error('Invalid profiles.json structure.');
    }
    raw.Language = normalized;
    fs.writeFileSync(tmp, JSON.stringify(raw, null, 2), 'utf8');

    const lockFreeBeforeSwap = await waitForSwitcherLockIfPresent(lockPath, 1000);
    if (!lockFreeBeforeSwap) {
      throw new Error('Another switch or sync operation is currently in progress. Please try again shortly.');
    }

    // Keep profiles.json.bak synchronized with the validated previous snapshot
    try { fs.writeFileSync(backupPath, originalText, 'utf8'); } catch {}

    let lastErr = null;
    for (let attempt = 1; attempt <= 6; attempt++) {
      try {
        fs.renameSync(tmp, p);
        lastErr = null;
        break;
      } catch (err) {
        lastErr = err;
        const code = err && err.code;
        if (code !== 'EBUSY' && code !== 'EPERM' && code !== 'EACCES') break;
        await delay(60 * attempt);
      }
    }
    if (lastErr) throw lastErr;
    return { ok: true, summary: readAccountsSummary() };
  } catch (err) {
    try { if (fs.existsSync(tmp)) fs.unlinkSync(tmp); } catch {}
    return { ok: false, error: String(err && err.message || err), summary: readAccountsSummary() };
  }
}

function buildLauncherHtml() {
  return `<!DOCTYPE html>
<html lang="en" dir="ltr">
<head>
<meta charset="utf-8" />
<meta name="viewport" content="width=device-width, initial-scale=1" />
<title>Account Switcher</title>
<style>
  :root {
    --bg: var(--color-background-primary, #0b0f19);
    --card: var(--color-background-secondary, #141b2b);
    --border: var(--color-border-primary, #27334a);
    --text: var(--color-text-primary, #f8fafc);
    --muted: var(--color-text-secondary, #9cadc4);
    --blue: #2563eb;
    --green: #047857;
    --green-soft: #10b981;
  }
  * { box-sizing: border-box; margin: 0; padding: 0; }
  body {
    background: var(--bg);
    color: var(--text);
    font-family: var(--font-sans, "Vazirmatn", "Segoe UI", sans-serif);
    padding: 14px;
    font-size: 13px;
  }
  .top {
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 8px;
    margin-bottom: 12px;
  }
  .title { font-weight: 700; font-size: 14px; direction: ltr; }
  .actions { display: flex; gap: 6px; }
  button {
    border: 1px solid var(--border);
    background: var(--card);
    color: var(--text);
    padding: 6px 10px;
    border-radius: 8px;
    cursor: pointer;
    font-family: inherit;
    font-size: 12px;
    font-weight: 600;
  }
  button.primary { background: var(--blue); border-color: var(--blue); color: #fff; }
  button.desktop { background: var(--green); border-color: var(--green); color: #fff; }
  button.lang { display: inline-flex; align-items: center; gap: 5px; padding: 5px 8px; }
  button.lang svg { width: 16px; height: 11px; border-radius: 2px; display: block; border: 1px solid rgba(255,255,255,0.22); }
  button:disabled { opacity: 0.55; cursor: default; }
  .list { display: flex; flex-direction: column; gap: 8px; }
  .card {
    background: var(--card);
    border: 1px solid var(--border);
    border-radius: 10px;
    padding: 10px 12px;
    display: flex;
    align-items: center;
    justify-content: space-between;
    gap: 10px;
  }
  .card.active { border-color: #3b82f6; }
  .info { min-width: 0; flex: 1; }
  .email {
    direction: ltr;
    text-align: right;
    font-weight: 700;
    font-size: 12.5px;
    white-space: nowrap;
    overflow: hidden;
    text-overflow: ellipsis;
  }
  .meta { color: var(--muted); font-size: 11px; margin-top: 3px; }
  .badge {
    display: inline-block;
    font-size: 10px;
    font-weight: 700;
    padding: 2px 7px;
    border-radius: 99px;
    background: rgba(16,185,129,0.16);
    color: var(--green-soft);
    margin-inline-start: 6px;
  }
  .status { margin-top: 10px; font-size: 11px; color: var(--muted); text-align: center; min-height: 16px; }
</style>
</head>
<body>
  <div class="top">
    <div class="title">Account Switcher</div>
    <div class="actions">
      <button id="btnLang" class="lang" title="Toggle Language / تغییر زبان"></button>
      <button id="btnSync">↻ Sync All</button>
      <button id="btnDesktop" class="desktop">Desktop App</button>
    </div>
  </div>
  <div id="list" class="list"></div>
  <div id="status" class="status"></div>
<script>
  let rpcId = 1;
  const pending = new Map();
  let lang = 'en';

  function sendRpc(method, params) {
    const id = rpcId++;
    return new Promise((resolve, reject) => {
      pending.set(id, { resolve, reject });
      window.parent.postMessage({ jsonrpc: '2.0', id, method, params: params || {} }, '*');
    });
  }

  function callTool(name, args) {
    return sendRpc('tools/call', { name, arguments: args || {} });
  }

  window.addEventListener('message', (ev) => {
    const msg = ev.data;
    if (!msg || msg.jsonrpc !== '2.0') return;
    if (msg.id && pending.has(msg.id)) {
      const p = pending.get(msg.id);
      pending.delete(msg.id);
      if (msg.error) p.reject(msg.error);
      else p.resolve(msg.result);
      return;
    }
    if (msg.method === 'ui/notifications/tool-result' && msg.params && msg.params.structuredContent) {
      render(msg.params.structuredContent);
    }
    if (msg.method === 'ui/notifications/host-context-changed' && msg.params && msg.params.theme) {
      document.documentElement.dataset.theme = msg.params.theme;
    }
  });

  const FLAG_IR = '<svg viewBox="0 0 18 12"><rect width="18" height="4" fill="#239f40"/><rect y="4" width="18" height="4" fill="#ffffff"/><rect y="8" width="18" height="4" fill="#da0000"/><circle cx="9" cy="6" r="1.4" fill="#da0000"/></svg>';
  const FLAG_GB = '<svg viewBox="0 0 18 12"><rect width="18" height="12" fill="#012169"/><path d="M0 0l18 12M18 0L0 12" stroke="#fff" stroke-width="2.4"/><path d="M0 0l18 12M18 0L0 12" stroke="#c8102e" stroke-width="1.2"/><path d="M9 0v12M0 6h18" stroke="#fff" stroke-width="3.6"/><path d="M9 0v12M0 6h18" stroke="#c8102e" stroke-width="2"/></svg>';

  function render(data) {
    if (!data) return;
    lang = data.language === 'fa' ? 'fa' : 'en';
    document.documentElement.lang = lang;
    document.documentElement.dir = lang === 'en' ? 'ltr' : 'rtl';
    document.getElementById('btnLang').innerHTML = (lang === 'en' ? FLAG_GB + '<span>EN</span>' : FLAG_IR + '<span>فارسی</span>');
    document.getElementById('btnDesktop').textContent = lang === 'en' ? 'Desktop App' : 'اپ دسکتاپ';
    document.getElementById('btnSync').textContent = lang === 'en' ? '↻ Sync All' : '↻ همگام‌سازی';

    const list = document.getElementById('list');
    list.innerHTML = '';
    const accounts = Array.isArray(data.accounts) ? data.accounts : [];
    if (!accounts.length) {
      const empty = document.createElement('div');
      empty.className = 'card';
      empty.style.justifyContent = 'center';
      empty.style.color = 'var(--muted)';
      empty.style.fontSize = '12px';
      empty.textContent = lang === 'en'
        ? 'No accounts saved yet — open Desktop App to add one.'
        : 'هنوز اکانتی ذخیره نشده است — برای افزودن اکانت، اپ دسکتاپ را باز کنید.';
      list.appendChild(empty);
      return;
    }
    for (const acc of accounts) {
      const card = document.createElement('div');
      card.className = 'card' + (acc.isActive ? ' active' : '');
      const info = document.createElement('div');
      info.className = 'info';

      const emailRow = document.createElement('div');
      emailRow.className = 'email';
      emailRow.textContent = acc.displayName;
      if (lang === 'en') emailRow.style.textAlign = 'left';
      info.appendChild(emailRow);

      const meta = document.createElement('div');
      meta.className = 'meta';
      const parts = [];
      if (acc.fiveHourPct !== null) parts.push((lang === 'en' ? '5h: ' : '۵ ساعته: ') + acc.fiveHourPct + '%');
      if (acc.weeklyPct !== null) parts.push((lang === 'en' ? 'Weekly: ' : 'هفتگی: ') + acc.weeklyPct + '%');
      if (acc.modelCount > 0) parts.push(acc.modelCount + (lang === 'en' ? ' models' : ' مدل'));
      meta.textContent = parts.length ? parts.join(' • ') : (lang === 'en' ? 'Not synced yet' : 'همگام‌سازی نشده');
      info.appendChild(meta);
      card.appendChild(info);

      if (acc.isActive) {
        const badge = document.createElement('span');
        badge.className = 'badge';
        badge.textContent = lang === 'en' ? 'Active' : 'فعال';
        card.appendChild(badge);
      } else {
        const btn = document.createElement('button');
        btn.className = 'primary';
        btn.textContent = lang === 'en' ? 'Switch' : 'سوییچ';
        btn.onclick = async () => {
          setStatus(lang === 'en' ? 'Opening switch confirmation...' : 'در حال بازکردن پنجرهٔ تأیید سوییچ...');
          try {
            await callTool('app_switch_account', { id: acc.id });
            setStatus(lang === 'en' ? 'Switch confirmation opened — confirm in the popup window.' : 'پنجرهٔ تأیید سوییچ باز شد — در پنجرهٔ بازشده تأیید کنید.');
          } catch (e) {
            setStatus(String(e && e.message || e));
          }
        };
        card.appendChild(btn);
      }
      list.appendChild(card);
    }
  }

  function setStatus(t) { document.getElementById('status').textContent = t; }

  document.getElementById('btnLang').onclick = async () => {
    const next = lang === 'en' ? 'fa' : 'en';
    try {
      const res = await callTool('app_set_language', { language: next });
      if (res && res.structuredContent) render(res.structuredContent);
    } catch (e) {
      setStatus(String(e && e.message || e));
    }
  };

  document.getElementById('btnDesktop').onclick = async () => {
    setStatus(lang === 'en' ? 'Opening desktop app...' : 'در حال بازکردن برنامهٔ دسکتاپ...');
    try { await callTool('app_open_desktop', {}); setTimeout(() => setStatus(''), 1800); }
    catch (e) { setStatus(String(e && e.message || e)); }
  };

  document.getElementById('btnSync').onclick = async () => {
    const b = document.getElementById('btnSync');
    b.disabled = true;
    setStatus(lang === 'en' ? 'Syncing all accounts...' : 'در حال همگام‌سازی همهٔ اکانت‌ها...');
    try {
      const res = await callTool('app_sync_all', {});
      if (res && res.structuredContent) render(res.structuredContent);
      const msgText = (res && res.content && res.content[0] && res.content[0].text) ? res.content[0].text : '';
      if (res && res.isError) {
        setStatus(msgText || (lang === 'en' ? 'Sync failed.' : 'همگام‌سازی ناموفق بود.'));
      } else {
        setStatus(lang === 'en' ? 'Updated.' : 'به‌روزرسانی شد.');
        setTimeout(() => setStatus(''), 2000);
      }
    } catch (e) {
      setStatus(String(e && e.message || e));
    } finally {
      b.disabled = false;
    }
  };

  (async () => {
    try {
      await sendRpc('ui/initialize', {
        appInfo: { name: 'account-switcher', version: '${SERVER_INFO.version}' },
        appCapabilities: {},
        protocolVersion: '2026-01-26'
      });
      window.parent.postMessage({ jsonrpc: '2.0', method: 'ui/notifications/initialized', params: {} }, '*');
      const res = await callTool('app_list_accounts', {});
      if (res && res.structuredContent) render(res.structuredContent);
    } catch (e) {
      setStatus(String(e && e.message || e));
    }
  })();
</script>
</body>
</html>`;
}

const TOOLS = [
  {
    name: 'open_account_switcher',
    title: 'Account Switcher',
    description: 'Open the Account Switcher shortcut panel showing saved accounts, quota summary, Switch actions, and a button to launch the desktop app.',
    inputSchema: { type: 'object', properties: {} },
    _meta: {
      ui: { resourceUri: APP_URI },
      'com.google.antigravity/ui': {
        entrypoints: [
          { type: 'aux_pane', title: 'Account Switcher' },
          { type: 'global', title: 'Account Switcher' },
        ],
      },
    },
  },
  {
    name: 'open_switcher',
    title: 'Open Antigravity Switcher Desktop App',
    description: 'Launch the standalone Antigravity Switcher.exe Windows desktop app.',
    inputSchema: { type: 'object', properties: {} },
  },
  {
    name: 'list_accounts',
    title: 'List Saved Accounts',
    description: 'List saved Antigravity account emails, active status, and cached quota percentages (no secrets).',
    inputSchema: { type: 'object', properties: {} },
  },
  {
    name: 'switch_account',
    title: 'Switch Antigravity Account',
    description: 'Trigger Antigravity Switcher.exe --switch <id> detached so the standalone desktop app handles confirmation, closing, DPAPI swap, and relaunch.',
    inputSchema: {
      type: 'object',
      properties: { id: { type: 'string', description: 'Profile id to switch to' } },
      required: ['id'],
    },
  },
  {
    name: 'app_list_accounts',
    description: 'App-only: list saved accounts.',
    inputSchema: { type: 'object', properties: {} },
    _meta: { ui: { visibility: ['app'] } },
  },
  {
    name: 'app_open_desktop',
    description: 'App-only: launch Antigravity Switcher.exe.',
    inputSchema: { type: 'object', properties: {} },
    _meta: { ui: { visibility: ['app'] } },
  },
  {
    name: 'app_switch_account',
    description: 'App-only: switch account detached.',
    inputSchema: {
      type: 'object',
      properties: { id: { type: 'string' } },
      required: ['id'],
    },
    _meta: { ui: { visibility: ['app'] } },
  },
  {
    name: 'app_sync_all',
    description: 'App-only: run --sync-all and return updated account summaries.',
    inputSchema: { type: 'object', properties: {} },
    _meta: { ui: { visibility: ['app'] } },
  },
  {
    name: 'app_set_language',
    description: 'App-only: switch display language between fa and en in profiles.json.',
    inputSchema: {
      type: 'object',
      properties: { language: { type: 'string', enum: ['fa', 'en'] } },
      required: ['language'],
    },
    _meta: { ui: { visibility: ['app'] } },
  },
];

function formatTextSummary(summary) {
  if (!summary.accounts.length) return 'No saved accounts found.';
  return summary.accounts.map((a) => {
    const q = [];
    if (a.fiveHourPct !== null) q.push('5h ' + a.fiveHourPct + '%');
    if (a.weeklyPct !== null) q.push('Weekly ' + a.weeklyPct + '%');
    return `${a.isActive ? '*' : ' '} ${a.id} (${a.displayName})${q.length ? ' — ' + q.join(', ') : ''}`;
  }).join('\n');
}

function send(obj) {
  process.stdout.write(JSON.stringify(obj) + '\n');
}

async function handleRequest(req) {
  const { id, method, params } = req;
  if (id === undefined || id === null) return; // Notification

  try {
    if (method === 'initialize') {
      send({
        jsonrpc: '2.0',
        id,
        result: {
          protocolVersion: PROTOCOL_VERSION,
          capabilities: { tools: {}, resources: {} },
          serverInfo: SERVER_INFO,
        },
      });
      return;
    }

    if (method === 'ping') {
      send({ jsonrpc: '2.0', id, result: {} });
      return;
    }

    if (method === 'tools/list') {
      send({ jsonrpc: '2.0', id, result: { tools: TOOLS } });
      return;
    }

    if (method === 'resources/list') {
      send({
        jsonrpc: '2.0',
        id,
        result: {
          resources: [
            {
              uri: APP_URI,
              name: 'Account Switcher',
              mimeType: 'text/html;profile=mcp-app',
              _meta: { ui: { prefersBorder: false } },
            },
          ],
        },
      });
      return;
    }

    if (method === 'resources/read') {
      const uri = params && params.uri;
      if (uri === APP_URI) {
        send({
          jsonrpc: '2.0',
          id,
          result: {
            contents: [
              {
                uri: APP_URI,
                mimeType: 'text/html;profile=mcp-app',
                text: buildLauncherHtml(),
                _meta: { ui: { prefersBorder: false } },
              },
            ],
          },
        });
        return;
      }
      send({ jsonrpc: '2.0', id, error: { code: -32002, message: 'Resource not found' } });
      return;
    }

    if (method === 'tools/call') {
      const name = params && params.name;
      const args = (params && params.arguments) || {};

      if (name === 'open_account_switcher' || name === 'list_accounts' || name === 'app_list_accounts') {
        const summary = readAccountsSummary();
        send({
          jsonrpc: '2.0',
          id,
          result: {
            content: [{ type: 'text', text: formatTextSummary(summary) }],
            structuredContent: summary,
          },
        });
        return;
      }

      if (name === 'open_switcher' || name === 'app_open_desktop') {
        await spawnOutsideJob([]);
        send({
          jsonrpc: '2.0',
          id,
          result: {
            content: [{ type: 'text', text: 'Launched Antigravity Switcher desktop app.' }],
          },
        });
        return;
      }

      if (name === 'switch_account' || name === 'app_switch_account') {
        const targetId = String(args.id || '').trim();
        if (!isValidProfileId(targetId)) {
          throw new Error('Invalid profile id.');
        }
        await spawnOutsideJob(['--switch', targetId, '--from-plugin']);
        send({
          jsonrpc: '2.0',
          id,
          result: {
            content: [{ type: 'text', text: 'Started safe switch to profile: ' + targetId }],
          },
        });
        return;
      }

      if (name === 'app_sync_all') {
        const r = await runSyncAll();
        const summary = r.summary || readAccountsSummary();
        const text = r.ok
          ? (r.warning ? formatTextSummary(summary) + '\n\nSkipped: ' + r.warning : formatTextSummary(summary))
          : (r.error || 'Sync failed');
        send({
          jsonrpc: '2.0',
          id,
          result: {
            isError: !r.ok,
            content: [{ type: 'text', text }],
            structuredContent: summary,
          },
        });
        return;
      }

      if (name === 'app_set_language') {
        const res = await updateLanguageSetting(args.language);
        send({
          jsonrpc: '2.0',
          id,
          result: {
            isError: !res.ok,
            content: [{ type: 'text', text: res.ok ? ('Language set to ' + res.summary.language) : ('Failed to update language: ' + res.error) }],
            structuredContent: res.summary,
          },
        });
        return;
      }

      send({ jsonrpc: '2.0', id, error: { code: -32601, message: 'Unknown tool: ' + name } });
      return;
    }

    send({ jsonrpc: '2.0', id, error: { code: -32601, message: 'Method not found: ' + method } });
  } catch (err) {
    send({
      jsonrpc: '2.0',
      id,
      result: {
        isError: true,
        content: [{ type: 'text', text: String(err && err.message || err) }],
      },
    });
  }
}

const rl = readline.createInterface({ input: process.stdin, crlfDelay: Infinity });
rl.on('line', (line) => {
  const trimmed = line.trim();
  if (!trimmed) return;
  let msg;
  try {
    msg = JSON.parse(trimmed);
  } catch {
    return;
  }
  handleRequest(msg);
});
