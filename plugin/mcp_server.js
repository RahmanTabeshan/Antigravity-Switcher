'use strict';

const fs = require('fs');
const path = require('path');
const os = require('os');
const crypto = require('crypto');
const { StringDecoder } = require('string_decoder');
const { spawn } = require('child_process');

const APP_URI = 'ui://account-switcher/launcher.html';
const SERVER_INFO = { name: 'account-switcher', version: '1.22.2' };
const PROTOCOL_VERSION = '2025-03-26';
const MAX_LOG_BYTES = 256 * 1024;
const MAX_STDIN_LINE_BYTES = 1024 * 1024;
const MAX_CHILD_OUTPUT_BYTES = 64 * 1024;
let syncAllInFlight = null;
let syncAllTimedOut = false;
let syncAllChildExited = true;

function getSystemExe(subPath, fallbackName) {
  const sysRoot = process.env.SystemRoot || process.env.WINDIR || 'C:\\Windows';
  const full = path.join(sysRoot, 'System32', subPath);
  return fs.existsSync(full) ? full : fallbackName;
}

function stripBom(s) {
  return (typeof s === 'string' && s.charCodeAt(0) === 0xFEFF) ? s.slice(1) : s;
}

function quoteWin32Arg(arg) {
  const s = String(arg);
  if (s.length > 0 && !/[\s"\t\n\r]/.test(s)) return s;
  let out = '"';
  let bs = 0;
  for (let i = 0; i < s.length; i++) {
    const ch = s[i];
    if (ch === '\\') {
      bs++;
    } else if (ch === '"') {
      out += '\\'.repeat(bs * 2 + 1) + '"';
      bs = 0;
    } else {
      if (bs > 0) {
        out += '\\'.repeat(bs);
        bs = 0;
      }
      out += ch;
    }
  }
  if (bs > 0) out += '\\'.repeat(bs * 2);
  return out + '"';
}

function readLauncherConfig() {
  const cfgPath = path.join(__dirname, 'launcher-config.json');
  try {
    const parsed = JSON.parse(stripBom(fs.readFileSync(cfgPath, 'utf8')));
    return (parsed && typeof parsed === 'object' && !Array.isArray(parsed)) ? parsed : {};
  } catch {
    return {};
  }
}

function isSafeLocalDriveExePath(p) {
  if (!p || typeof p !== 'string') return false;
  if (/^[\\/]{2}/.test(p) || /^\\\?\?\\/.test(p)) return false;
  if (!/^[a-zA-Z]:[\\/]/.test(p)) return false;
  return path.basename(p).toLowerCase() === 'antigravity switcher.exe';
}

function getSwitcherExe() {
  const cfg = readLauncherConfig();
  const raw = cfg.switcherExePath;
  if (!isSafeLocalDriveExePath(raw) || !path.isAbsolute(raw)) {
    return '';
  }
  try {
    const st = fs.lstatSync(raw);
    if (!st.isFile() || st.isSymbolicLink()) return '';
    const realpathFn = (typeof fs.realpathSync.native === 'function') ? fs.realpathSync.native : fs.realpathSync;
    let real = realpathFn(raw);
    if (/^\\\\\?\\UNC\\/i.test(real)) return '';
    if (/^\\\\\?\\[a-zA-Z]:\\/.test(real)) real = real.slice(4);
    if (!isSafeLocalDriveExePath(real)) return '';
    return real;
  } catch {
    return '';
  }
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
    activeProfileId: '',
    language: 'en',
    themeMode: 'dark',
    privacyMode: false,
    accounts: [],
  };
  if (!fs.existsSync(p)) return base;

  try {
    const raw = JSON.parse(stripBom(fs.readFileSync(p, 'utf8')));
    base.activeProfileId = raw.ActiveProfileId || '';
    base.language = raw.Language === 'fa' ? 'fa' : 'en';
    base.themeMode = raw.ThemeMode || 'dark';
    const privacyMode = Boolean(raw.PrivacyMode);
    base.privacyMode = privacyMode;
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
            if (!b || typeof b.RemainingFraction !== 'number' || !Number.isFinite(b.RemainingFraction) || b.RemainingFraction < 0) continue;
            const pct = Math.round(Math.max(0, Math.min(1, b.RemainingFraction)) * 100);
            if (weeklyPct === null && String(b.Window || '').toLowerCase() === 'weekly') weeklyPct = pct;
            if (fiveHourPct === null && String(b.Window || '').toLowerCase() === '5h') fiveHourPct = pct;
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
    base.readError = true;
  }

  return base;
}

function logSwitchEvent(msg) {
  let lockFd = null;
  let lockFile = '';
  let lockToken = '';
  try {
    const localAppData = process.env.LOCALAPPDATA || path.join(os.homedir(), 'AppData', 'Local');
    const dir = path.join(localAppData, 'AntigravitySwitcher');
    fs.mkdirSync(dir, { recursive: true });
    const logPath = path.join(dir, 'switch.log');
    lockFile = path.join(dir, 'switch.log.lock');
    const rand = (crypto && typeof crypto.randomUUID === 'function')
      ? crypto.randomUUID().replace(/-/g, '')
      : String(Math.random()).slice(2);
    lockToken = `${process.pid}|${rand}`;

    // Clear stale lockfile left behind by an abruptly killed process (tombstone rename avoids blind unlink race)
    try {
      if (fs.existsSync(lockFile) && Date.now() - fs.statSync(lockFile).mtimeMs > 5000) {
        const tombstone = `${lockFile}.stale.${rand}`;
        fs.renameSync(lockFile, tombstone);
        try { fs.unlinkSync(tombstone); } catch {}
      }
    } catch {}

    try {
      let attempts = 0;
      while (attempts < 5 && lockFd === null) {
        try {
          lockFd = fs.openSync(lockFile, 'wx');
          try {
            fs.writeFileSync(lockFd, lockToken, 'utf8');
          } catch {
            attempts++;
            try { fs.closeSync(lockFd); } catch {}
            lockFd = null;
            try { fs.unlinkSync(lockFile); } catch {}
          }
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
          // Opportunistically clean up orphaned rotation temp files older than 60s
          try {
            for (const f of fs.readdirSync(dir)) {
              if ((f.startsWith('switch.log.rot.') && f.endsWith('.tmp')) || f.startsWith('switch.log.lock.stale.')) {
                const fp = path.join(dir, f);
                try {
                  if (Date.now() - fs.statSync(fp).mtimeMs > 60000) fs.unlinkSync(fp);
                } catch {}
              }
            }
          } catch {}
          const oldPath = logPath + '.old';
          const tmpOld = `${logPath}.rot.${rand}.tmp`;
          fs.renameSync(logPath, tmpOld);
          try {
            fs.renameSync(tmpOld, oldPath);
          } catch {
            try {
              if (!fs.existsSync(logPath)) fs.renameSync(tmpOld, logPath);
            } catch {}
          }
        }
      } catch {}
    }
    const line = `${new Date().toISOString()} [mcp] ${msg}\n`;
    fs.appendFileSync(logPath, line, 'utf8');
  } catch {} finally {
    if (lockFd !== null) {
      try { fs.closeSync(lockFd); } catch {}
      try {
        if (lockFile && fs.existsSync(lockFile)) {
          const existing = fs.readFileSync(lockFile, 'utf8');
          if (existing === lockToken) fs.unlinkSync(lockFile);
        }
      } catch {}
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
  const quotedArgs = args.map((a) => quoteWin32Arg(a)).join(' ');
  const cmdLine = `${quoteWin32Arg(exe)}${quotedArgs ? ' ' + quotedArgs : ''}`;

  // Primary: launch via WMI Win32_Process.Create passing paths in env vars (zero quote-escaping or curly-quote injection!)
  // so the process runs completely OUTSIDE Antigravity/language_server's Windows Job Object.
  if (process.platform === 'win32') {
    return new Promise((resolve, reject) => {
      const psScript = "$ErrorActionPreference = 'Stop'; try { $r = Invoke-CimMethod -ClassName Win32_Process -MethodName Create -Arguments @{ CommandLine = $env:AGY_CMD; CurrentDirectory = $env:AGY_CWD }; if ($null -eq $r -or $r.ReturnValue -ne 0) { exit 1 } exit 0 } catch { exit 1 }";
      const encoded = Buffer.from(psScript, 'utf16le').toString('base64');
      const psExe = getSystemExe(path.join('WindowsPowerShell', 'v1.0', 'powershell.exe'), 'powershell.exe');
      logSwitchEvent(`spawnOutsideJob START args=[${args.join(',')}]`);

      const ps = spawn(psExe, ['-NoProfile', '-NonInteractive', '-WindowStyle', 'Hidden', '-EncodedCommand', encoded], {
        stdio: 'ignore',
        windowsHide: true,
        env: Object.assign({}, process.env, { AGY_CMD: cmdLine, AGY_CWD: cwd }),
      });
      let fellBack = false;
      let timer = null;
      const fallback = (reason) => {
        if (fellBack) return;
        fellBack = true;
        if (timer) clearTimeout(timer);
        logSwitchEvent(`WMI fallback (${reason})`);
        spawnDetachedChecked(exe, args, cwd, reason).then(resolve, reject);
      };
      timer = setTimeout(() => {
        if (fellBack) return;
        // Do NOT blindly double-launch after WMI dispatch timeout (WmiPrvSE may already be starting the exe)
        fellBack = true;
        try { ps.kill(); } catch {}
        logSwitchEvent('WMI launch timed out (not double-launching fallback)');
        reject(new Error('Timed out waiting for WMI launch confirmation. Please check if Antigravity Switcher opened.'));
      }, 15000);
      ps.once('error', (err) => fallback(String(err && err.message || err)));
      ps.once('exit', (code) => {
        if (fellBack) return;
        if (timer) clearTimeout(timer);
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
  if (syncAllInFlight) {
    if (syncAllTimedOut && !syncAllChildExited) {
      return Promise.resolve({
        ok: false,
        error: 'Previous sync is still terminating. Please wait a moment and try again.',
        summary: readAccountsSummary(),
      });
    }
    return syncAllInFlight;
  }
  const exe = getSwitcherExe();
  if (!exe) {
    return Promise.resolve({ ok: false, error: 'Antigravity Switcher.exe not found' });
  }
  let child;
  try {
    child = spawn(exe, ['--sync-all'], {
      cwd: path.dirname(exe),
      stdio: ['ignore', 'pipe', 'pipe'],
      windowsHide: true,
    });
  } catch (err) {
    return Promise.resolve({
      ok: false,
      error: String(err && err.message || err),
      summary: readAccountsSummary(),
    });
  }

  syncAllTimedOut = false;
  syncAllChildExited = false;
  const p = new Promise((resolve) => {
    const stdoutDecoder = new StringDecoder('utf8');
    const stderrDecoder = new StringDecoder('utf8');
    let stdoutLineCarry = '';
    const skipDetails = [];
    let stderrBuf = '';
    let childExited = false;
    let settled = false;
    let tkTimer = null;
    const clearInFlight = () => {
      if (syncAllInFlight === p) {
        syncAllInFlight = null;
        syncAllTimedOut = false;
      }
    };
    child.once('exit', () => {
      childExited = true;
      if (syncAllInFlight === p) syncAllChildExited = true;
      if (settled) clearInFlight();
    });
    const handleStdoutText = (text) => {
      stdoutLineCarry += text;
      const parts = stdoutLineCarry.split(/\r?\n/);
      stdoutLineCarry = parts.pop() || '';
      if (stdoutLineCarry.length > 4096) stdoutLineCarry = stdoutLineCarry.slice(-4096);
      for (const raw of parts) {
        const l = raw.trim();
        if ((l.startsWith('SKIP\t') || l.startsWith('ERROR')) && skipDetails.length < 32) {
          skipDetails.push(l.replace(/^SKIP\t([^\t]+)\t?/, '$1: ').replace(/^ERROR:?\s*/, '').slice(0, 240));
        }
      }
    };
    if (child.stdout) child.stdout.on('data', (chunk) => handleStdoutText(stdoutDecoder.write(chunk)));
    if (child.stderr) {
      child.stderr.on('data', (d) => {
        const txt = stderrDecoder.write(d);
        if (stderrBuf.length < MAX_CHILD_OUTPUT_BYTES) {
          stderrBuf += txt.slice(0, MAX_CHILD_OUTPUT_BYTES - stderrBuf.length);
        }
      });
    }

    const finish = (result, releaseInFlight) => {
      if (settled) return;
      settled = true;
      clearTimeout(timer);
      if (tkTimer) { clearTimeout(tkTimer); tkTimer = null; }
      if (releaseInFlight) clearInFlight();
      resolve(result);
    };

    const accountCount = Math.max(1, readAccountsSummary().accounts.length);
    const timeoutMs = Math.max(90000, Math.min(600000, accountCount * 80000 + 30000));

    const timer = setTimeout(() => {
      syncAllTimedOut = true;
      const destroyPipes = () => {
        try { if (child.stdout) child.stdout.destroy(); } catch {}
        try { if (child.stderr) child.stderr.destroy(); } catch {}
      };
      const doneTimeout = () => {
        destroyPipes();
        finish({
          ok: false,
          error: 'Sync timed out. Any interrupted swap will recover automatically on the next run.',
          summary: readAccountsSummary(),
        }, childExited);
      };
      try {
        if (childExited) {
          doneTimeout();
          return;
        }
        if (process.platform === 'win32' && child.pid) {
          const tkExe = getSystemExe('taskkill.exe', 'taskkill.exe');
          const tk = spawn(tkExe, ['/T', '/F', '/PID', String(child.pid)], { stdio: 'ignore', windowsHide: true });
          tkTimer = setTimeout(() => { try { tk.kill(); } catch {} doneTimeout(); }, 4000);
          tk.once('error', () => { if (tkTimer) { clearTimeout(tkTimer); tkTimer = null; } doneTimeout(); });
          tk.once('exit', () => { if (tkTimer) { clearTimeout(tkTimer); tkTimer = null; } doneTimeout(); });
          return;
        }
        child.kill();
      } catch {}
      doneTimeout();
    }, timeoutMs);

    child.on('close', (code) => {
      handleStdoutText(stdoutDecoder.end());
      if (stderrBuf.length < MAX_CHILD_OUTPUT_BYTES) stderrBuf += stderrDecoder.end().slice(0, MAX_CHILD_OUTPUT_BYTES - stderrBuf.length);
      if (stdoutLineCarry.trim()) handleStdoutText('\n');
      const wasTimedOut = syncAllTimedOut && syncAllInFlight === p;
      clearInFlight();
      if (settled) return;
      const summary = readAccountsSummary();
      if (wasTimedOut) {
        finish({
          ok: false,
          error: 'Sync timed out. Any interrupted swap will recover automatically on the next run.',
          summary,
        }, true);
      } else if (code === 0) {
        finish({ ok: true, warning: skipDetails.join(' | '), summary }, true);
      } else {
        const errText = skipDetails.join(' | ') || stderrBuf.trim() || `Sync failed (exit code ${code})`;
        logSwitchEvent(`runSyncAll FAILED exit=${code}`);
        finish({ ok: false, error: errText, summary }, true);
      }
    });
    child.on('error', (err) => {
      // Only release syncAllInFlight when spawn itself failed (!child.pid).
      // A kill() error leaves the child running until exit/close fires.
      if (!child.pid) {
        childExited = true;
        if (syncAllInFlight === p) syncAllChildExited = true;
        finish({ ok: false, error: String(err && err.message || err), summary: readAccountsSummary() }, true);
      }
    });
  });
  syncAllInFlight = p;
  return p;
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
  let child;
  try {
    child = spawn(exe, ['--set-language', lang], {
      cwd: path.dirname(exe),
      stdio: ['ignore', 'pipe', 'pipe'],
      windowsHide: true,
    });
  } catch (err) {
    return Promise.resolve({ ok: false, error: String(err && err.message || err) });
  }
  return new Promise((resolve) => {
    const outDec = new StringDecoder('utf8');
    const errDec = new StringDecoder('utf8');
    let out = '';
    let errBuf = '';
    if (child.stdout) child.stdout.on('data', (d) => { const s = outDec.write(d); if (out.length < MAX_CHILD_OUTPUT_BYTES) out += s.slice(0, MAX_CHILD_OUTPUT_BYTES - out.length); });
    if (child.stderr) child.stderr.on('data', (d) => { const s = errDec.write(d); if (errBuf.length < MAX_CHILD_OUTPUT_BYTES) errBuf += s.slice(0, MAX_CHILD_OUTPUT_BYTES - errBuf.length); });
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
      const outTail = outDec.end();
      const errTail = errDec.end();
      if (out.length < MAX_CHILD_OUTPUT_BYTES) out += outTail.slice(0, MAX_CHILD_OUTPUT_BYTES - out.length);
      if (errBuf.length < MAX_CHILD_OUTPUT_BYTES) errBuf += errTail.slice(0, MAX_CHILD_OUTPUT_BYTES - errBuf.length);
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
  if (typeof lang !== 'string' || (lang.toLowerCase() !== 'fa' && lang.toLowerCase() !== 'en')) {
    return { ok: false, error: 'Language must be "fa" or "en".', summary: readAccountsSummary() };
  }
  const normalized = lang.toLowerCase();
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
  const uniq = (crypto && typeof crypto.randomUUID === 'function')
    ? crypto.randomUUID().replace(/-/g, '')
    : `${Date.now()}.${Math.random().toString(16).slice(2)}`;
  const bakTmp = `${backupPath}.${process.pid}.${uniq}.tmp`;
  const tmp = `${p}.${process.pid}.${uniq}.tmp`;
  try {
    const lockFreeBeforeRead = await waitForSwitcherLockIfPresent(lockPath, 5000);
    if (!lockFreeBeforeRead) {
      return {
        ok: false,
        error: 'Another switch or sync operation is currently in progress. Please try again shortly.',
        summary: readAccountsSummary(),
      };
    }

    const originalText = stripBom(fs.readFileSync(p, 'utf8'));
    const raw = JSON.parse(originalText);
    if (!raw || typeof raw !== 'object' || Array.isArray(raw)) {
      throw new Error('Invalid profiles.json structure.');
    }
    raw.Language = normalized;
    const tmpFd = fs.openSync(tmp, 'w');
    try {
      fs.writeFileSync(tmpFd, JSON.stringify(raw, null, 2), 'utf8');
      try { fs.fsyncSync(tmpFd); } catch {}
    } finally {
      fs.closeSync(tmpFd);
    }

    const lockFreeBeforeSwap = await waitForSwitcherLockIfPresent(lockPath, 1000);
    if (!lockFreeBeforeSwap) {
      throw new Error('Another switch or sync operation is currently in progress. Please try again shortly.');
    }

    // Keep profiles.json.bak updated atomically
    try {
      fs.writeFileSync(bakTmp, originalText, 'utf8');
      fs.renameSync(bakTmp, backupPath);
    } catch {
      try { if (fs.existsSync(bakTmp)) fs.unlinkSync(bakTmp); } catch {}
    }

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
<meta http-equiv="Content-Security-Policy" content="default-src 'none'; base-uri 'none'; form-action 'none'; style-src 'unsafe-inline'; script-src 'unsafe-inline'" />
<meta name="viewport" content="width=device-width, initial-scale=1" />
<title>Account Switcher</title>
<style>
  :root, :root[data-theme="dark"] {
    --bg: var(--color-background-primary, #0b0f19);
    --card: var(--color-background-secondary, #141b2b);
    --border: var(--color-border-primary, #27334a);
    --text: var(--color-text-primary, #f8fafc);
    --muted: var(--color-text-secondary, #9cadc4);
    --blue: #2563eb;
    --green: #047857;
    --green-soft: #10b981;
  }
  :root[data-theme="light"] {
    --bg: #f1f5f9;
    --card: #ffffff;
    --border: #cbd5e1;
    --text: #0f172a;
    --muted: #475569;
    --blue: #2563eb;
    --green: #047857;
    --green-soft: #059669;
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
  button:focus-visible { outline: 2px solid #60a5fa; outline-offset: 2px; }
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
      <button type="button" id="btnLang" class="lang" title="Toggle Language / تغییر زبان">EN</button>
      <button type="button" id="btnSync">↻ Sync All</button>
      <button type="button" id="btnDesktop" class="desktop">Desktop App</button>
    </div>
  </div>
  <div id="list" class="list"></div>
  <div id="status" class="status"></div>
<script>
  let rpcId = 1;
  const pending = new Map();
  let lang = 'en';
  let statusClearTimer = null;

  function sendRpc(method, params, timeoutMs) {
    const id = rpcId++;
    const ms = timeoutMs || (method === 'tools/call' && params && params.name === 'app_sync_all' ? 620000 : 20000);
    return new Promise((resolve, reject) => {
      const timer = setTimeout(() => {
        if (pending.has(id)) {
          pending.delete(id);
          reject(new Error('Request timed out.'));
        }
      }, ms);
      pending.set(id, { resolve, reject, timer });
      window.parent.postMessage({ jsonrpc: '2.0', id, method, params: params || {} }, '*');
    });
  }

  function callTool(name, args) {
    return sendRpc('tools/call', { name, arguments: args || {} });
  }

  let switchInFlightId = '';
  let syncInFlight = false;
  function applyThemeFromMode(mode) {
    const m = String(mode || 'dark').toLowerCase();
    if (m === 'light' || m === 'dark') {
      document.documentElement.dataset.theme = m;
    } else if (window.matchMedia && window.matchMedia('(prefers-color-scheme: light)').matches) {
      document.documentElement.dataset.theme = 'light';
    } else {
      document.documentElement.dataset.theme = 'dark';
    }
  }
  window.addEventListener('message', (ev) => {
    if (ev.source !== window.parent) return;
    const msg = ev.data;
    if (!msg || msg.jsonrpc !== '2.0') return;
    if (msg.id !== undefined && msg.id !== null && pending.has(msg.id)) {
      const p = pending.get(msg.id);
      pending.delete(msg.id);
      clearTimeout(p.timer);
      if (msg.error) p.reject(msg.error);
      else p.resolve(msg.result);
      return;
    }
    if (msg.method === 'ui/notifications/tool-result' && msg.params && msg.params.structuredContent) {
      render(msg.params.structuredContent);
    }
    if (msg.method === 'ui/notifications/host-context-changed' && msg.params && (msg.params.theme === 'light' || msg.params.theme === 'dark')) {
      document.documentElement.dataset.theme = msg.params.theme;
    }
  });

  function makeFlagSvg(kind) {
    const ns = 'http://www.w3.org/2000/svg';
    const svg = document.createElementNS(ns, 'svg');
    svg.setAttribute('viewBox', '0 0 18 12');
    svg.setAttribute('aria-hidden', 'true');
    const add = (tag, attrs) => {
      const el = document.createElementNS(ns, tag);
      for (const k of Object.keys(attrs)) el.setAttribute(k, attrs[k]);
      svg.appendChild(el);
    };
    if (kind === 'fa') {
      add('rect', { width: '18', height: '4', fill: '#239f40' });
      add('rect', { y: '4', width: '18', height: '4', fill: '#ffffff' });
      add('rect', { y: '8', width: '18', height: '4', fill: '#da0000' });
      add('circle', { cx: '9', cy: '6', r: '1.4', fill: '#da0000' });
    } else {
      add('rect', { width: '18', height: '12', fill: '#012169' });
      add('path', { d: 'M0 0l18 12M18 0L0 12', stroke: '#fff', 'stroke-width': '2.4' });
      add('path', { d: 'M0 0l18 12M18 0L0 12', stroke: '#c8102e', 'stroke-width': '1.2' });
      add('path', { d: 'M9 0v12M0 6h18', stroke: '#fff', 'stroke-width': '3.6' });
      add('path', { d: 'M9 0v12M0 6h18', stroke: '#c8102e', 'stroke-width': '2' });
    }
    return svg;
  }

  function render(data) {
    if (!data) return;
    lang = data.language === 'fa' ? 'fa' : 'en';
    applyThemeFromMode(data.themeMode);
    document.documentElement.lang = lang;
    document.documentElement.dir = lang === 'en' ? 'ltr' : 'rtl';
    const langBtn = document.getElementById('btnLang');
    langBtn.replaceChildren(makeFlagSvg(lang));
    const langSpan = document.createElement('span');
    langSpan.textContent = lang === 'en' ? 'EN' : 'فارسی';
    langBtn.appendChild(langSpan);
    document.getElementById('btnDesktop').textContent = lang === 'en' ? 'Desktop App' : 'اپ دسکتاپ';
    document.getElementById('btnSync').textContent = lang === 'en' ? '↻ Sync All' : '↻ همگام‌سازی';
    document.getElementById('btnSync').disabled = syncInFlight || Boolean(switchInFlightId);

    const list = document.getElementById('list');
    list.replaceChildren();
    if (data.readError) {
      const errCard = document.createElement('div');
      errCard.className = 'card';
      errCard.style.justifyContent = 'center';
      errCard.style.color = '#f59e0b';
      errCard.style.fontSize = '12px';
      errCard.textContent = lang === 'en'
        ? 'Could not read profiles.json. Open Desktop App to inspect.'
        : 'فایل profiles.json قابل خواندن نبود. برنامهٔ دسکتاپ را باز کنید.';
      list.appendChild(errCard);
      return;
    }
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
      if (typeof acc.fiveHourPct === 'number') parts.push((lang === 'en' ? '5h: ' : '۵ ساعته: ') + acc.fiveHourPct + '%');
      if (typeof acc.weeklyPct === 'number') parts.push((lang === 'en' ? 'Weekly: ' : 'هفتگی: ') + acc.weeklyPct + '%');
      if (typeof acc.modelCount === 'number' && acc.modelCount > 0) parts.push(acc.modelCount + (lang === 'en' ? ' models' : ' مدل'));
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
        btn.type = 'button';
        btn.className = 'primary';
        btn.textContent = lang === 'en' ? 'Switch' : 'سوییچ';
        btn.disabled = syncInFlight || Boolean(switchInFlightId);
        btn.onclick = async () => {
          if (syncInFlight || switchInFlightId) return;
          switchInFlightId = acc.id || '__pending__';
          document.getElementById('btnSync').disabled = true;
          for (const sb of document.querySelectorAll('button.primary')) sb.disabled = true;
          setStatus(lang === 'en' ? 'Opening switch confirmation...' : 'در حال بازکردن پنجرهٔ تأیید سوییچ...');
          try {
            const res = await callTool('app_switch_account', { id: acc.id });
            const msgText = (res && res.content && res.content[0] && res.content[0].text) ? res.content[0].text : '';
            if (res && res.isError) {
              setStatus(msgText || (lang === 'en' ? 'Switch failed.' : 'سوییچ ناموفق بود.'));
            } else {
              setStatus(lang === 'en' ? 'Switch confirmation opened — confirm in the popup window.' : 'پنجرهٔ تأیید سوییچ باز شد — در پنجرهٔ بازشده تأیید کنید.');
            }
          } catch (e) {
            setStatus(String(e && e.message || e));
          } finally {
            switchInFlightId = '';
            document.getElementById('btnSync').disabled = syncInFlight;
            for (const sb of document.querySelectorAll('button.primary')) sb.disabled = syncInFlight;
          }
        };
        card.appendChild(btn);
      }
      list.appendChild(card);
    }
  }

  function setStatus(t, autoClearMs) {
    if (statusClearTimer) { clearTimeout(statusClearTimer); statusClearTimer = null; }
    document.getElementById('status').textContent = t;
    if (autoClearMs && autoClearMs > 0) {
      statusClearTimer = setTimeout(() => {
        statusClearTimer = null;
        document.getElementById('status').textContent = '';
      }, autoClearMs);
    }
  }

  document.getElementById('btnLang').onclick = async () => {
    const b = document.getElementById('btnLang');
    b.disabled = true;
    const next = lang === 'en' ? 'fa' : 'en';
    try {
      const res = await callTool('app_set_language', { language: next });
      if (res && res.structuredContent) render(res.structuredContent);
      if (res && res.isError) {
        const msgText = (res.content && res.content[0] && res.content[0].text) ? res.content[0].text : '';
        setStatus(msgText || (lang === 'en' ? 'Failed to change language.' : 'تغییر زبان ناموفق بود.'));
      }
    } catch (e) {
      setStatus(String(e && e.message || e));
    } finally {
      b.disabled = false;
    }
  };

  document.getElementById('btnDesktop').onclick = async () => {
    const b = document.getElementById('btnDesktop');
    b.disabled = true;
    setStatus(lang === 'en' ? 'Opening desktop app...' : 'در حال بازکردن برنامهٔ دسکتاپ...');
    try {
      const res = await callTool('app_open_desktop', {});
      const msgText = (res && res.content && res.content[0] && res.content[0].text) ? res.content[0].text : '';
      if (res && res.isError) {
        setStatus(msgText || (lang === 'en' ? 'Failed to open desktop app.' : 'بازکردن برنامهٔ دسکتاپ ناموفق بود.'));
      } else if (!syncInFlight) {
        setStatus(lang === 'en' ? 'Opened.' : 'باز شد.', 1800);
      }
    } catch (e) {
      setStatus(String(e && e.message || e));
    } finally {
      b.disabled = false;
    }
  };

  document.getElementById('btnSync').onclick = async () => {
    const b = document.getElementById('btnSync');
    if (syncInFlight || switchInFlightId) return;
    syncInFlight = true;
    b.disabled = true;
    for (const sb of document.querySelectorAll('button.primary')) sb.disabled = true;
    setStatus(lang === 'en'
      ? '⚠ Syncing quota… Please do not interact with Antigravity until finished.'
      : '⚠ در حال همگام‌سازی سهمیه… لطفاً تا پایان کار با Antigravity کار نکنید.');
    try {
      const res = await callTool('app_sync_all', {});
      syncInFlight = false;
      if (res && res.structuredContent) render(res.structuredContent);
      const msgText = (res && res.content && res.content[0] && res.content[0].text) ? res.content[0].text : '';
      if (res && res.isError) {
        setStatus(msgText || (lang === 'en' ? 'Sync failed.' : 'همگام‌سازی ناموفق بود.'));
      } else if (msgText && msgText.indexOf('\\n\\nSkipped: ') >= 0) {
        const skipPart = msgText.slice(msgText.indexOf('\\n\\nSkipped: ') + 2);
        setStatus(skipPart);
      } else {
        setStatus(lang === 'en' ? 'Updated.' : 'به‌روزرسانی شد.', 2000);
      }
    } catch (e) {
      syncInFlight = false;
      setStatus(String(e && e.message || e));
    } finally {
      syncInFlight = false;
      b.disabled = Boolean(switchInFlightId);
      for (const sb of document.querySelectorAll('button.primary')) sb.disabled = Boolean(switchInFlightId);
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
      if (res && res.isError) {
        const msgText = (res.content && res.content[0] && res.content[0].text) ? res.content[0].text : '';
        setStatus(msgText || 'Failed to load accounts.');
      } else if (res && res.structuredContent) {
        render(res.structuredContent);
      }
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
    description: 'Trigger Antigravity Switcher.exe --switch <id> --from-plugin detached so the standalone desktop app handles confirmation, closing, DPAPI swap, and relaunch.',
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
    return `${a.isActive ? '*' : ' '} ${summary.privacyMode ? '' : a.id + ' '} (${a.displayName})${q.length ? ' — ' + q.join(', ') : ''}`.replace(/\s{2,}/g, ' ');
  }).join('\n');
}

function send(obj) {
  try { process.stdout.write(JSON.stringify(obj) + '\n'); } catch {}
}

process.stdout.on('error', (err) => {
  if (err && err.code === 'EPIPE') process.exit(0);
});

async function handleRequest(req) {
  if (!req || typeof req !== 'object' || Array.isArray(req) || req.jsonrpc !== '2.0' || typeof req.method !== 'string') {
    send({ jsonrpc: '2.0', id: null, error: { code: -32600, message: 'Invalid Request' } });
    return;
  }
  const { id, method, params } = req;
  if (id === undefined) return; // Notification
  if (id === null || (typeof id !== 'string' && typeof id !== 'number')) {
    send({ jsonrpc: '2.0', id: null, error: { code: -32600, message: 'Invalid Request: id must be string or number' } });
    return;
  }
  if (params !== undefined && (typeof params !== 'object' || params === null || Array.isArray(params))) {
    send({ jsonrpc: '2.0', id, error: { code: -32602, message: 'Invalid params: must be an object' } });
    return;
  }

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
      const name = params && typeof params.name === 'string' ? params.name : '';
      const rawArgs = params && params.arguments;
      if (rawArgs !== undefined && (typeof rawArgs !== 'object' || rawArgs === null || Array.isArray(rawArgs))) {
        send({ jsonrpc: '2.0', id, error: { code: -32602, message: 'Invalid params: arguments must be an object' } });
        return;
      }
      const args = rawArgs || {};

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
        if (typeof args.id !== 'string') {
          throw new Error('Invalid profile id.');
        }
        const targetId = args.id.trim();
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

      send({ jsonrpc: '2.0', id, error: { code: -32602, message: 'Unknown tool: ' + name } });
      return;
    }

    send({ jsonrpc: '2.0', id, error: { code: -32601, message: 'Method not found: ' + method } });
  } catch (err) {
    if (method === 'tools/call') {
      send({
        jsonrpc: '2.0',
        id,
        result: {
          isError: true,
          content: [{ type: 'text', text: String(err && err.message || err) }],
        },
      });
    } else {
      send({ jsonrpc: '2.0', id, error: { code: -32603, message: String(err && err.message || err) } });
    }
  }
}

let stdinChunks = [];
let stdinCarryLen = 0;
let stdinOverflow = false;
let stdinEnded = false;
let inFlightRequests = 0;
let exitingAfterStdinEnd = false;

function maybeExitAfterStdinEnd() {
  if (stdinEnded && inFlightRequests === 0 && !exitingAfterStdinEnd) {
    exitingAfterStdinEnd = true;
    process.stdout.end(() => process.exit(0));
  }
}

function processStdinLine(lineBuf) {
  const trimmed = lineBuf.toString('utf8').trim();
  if (!trimmed) return;
  let msg;
  try {
    msg = JSON.parse(trimmed);
  } catch {
    send({ jsonrpc: '2.0', id: null, error: { code: -32700, message: 'Parse error' } });
    return;
  }
  inFlightRequests++;
  handleRequest(msg).catch((err) => {
    try {
      if (msg && (typeof msg.id === 'string' || typeof msg.id === 'number')) {
        send({ jsonrpc: '2.0', id: msg.id, error: { code: -32603, message: String(err && err.message || err) } });
      }
    } catch {}
  }).finally(() => {
    inFlightRequests--;
    maybeExitAfterStdinEnd();
  });
}

process.stdin.on('data', (chunk) => {
  let offset = 0;
  while (offset < chunk.length) {
    const nl = chunk.indexOf(0x0A, offset);
    if (nl < 0) {
      const rem = chunk.subarray(offset);
      if (stdinOverflow) {
        offset = chunk.length;
        break;
      }
      if (stdinCarryLen + rem.length > MAX_STDIN_LINE_BYTES) {
        stdinChunks = [];
        stdinCarryLen = 0;
        stdinOverflow = true;
      } else {
        stdinChunks.push(rem);
        stdinCarryLen += rem.length;
      }
      offset = chunk.length;
      break;
    }
    const piece = chunk.subarray(offset, nl);
    offset = nl + 1;
    if (stdinOverflow || stdinCarryLen + piece.length > MAX_STDIN_LINE_BYTES) {
      stdinChunks = [];
      stdinCarryLen = 0;
      stdinOverflow = false;
      send({ jsonrpc: '2.0', id: null, error: { code: -32700, message: 'Parse error: line too large' } });
      continue;
    }
    const lineBuf = stdinChunks.length > 0 ? Buffer.concat(stdinChunks.concat([piece])) : piece;
    stdinChunks = [];
    stdinCarryLen = 0;
    processStdinLine(lineBuf);
  }
});
process.stdin.on('end', () => {
  if (stdinOverflow) {
    stdinChunks = [];
    stdinCarryLen = 0;
    stdinOverflow = false;
    send({ jsonrpc: '2.0', id: null, error: { code: -32700, message: 'Parse error: line too large' } });
  } else if (stdinCarryLen > 0) {
    const tail = Buffer.concat(stdinChunks);
    stdinChunks = [];
    stdinCarryLen = 0;
    processStdinLine(tail);
  }
  stdinEnded = true;
  maybeExitAfterStdinEnd();
});
process.stdin.on('close', () => {
  stdinEnded = true;
  maybeExitAfterStdinEnd();
});
process.stdin.on('error', () => {
  stdinEnded = true;
  maybeExitAfterStdinEnd();
});
