$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
$srcDir = Join-Path $root 'src'
$testFile = Join-Path $PSScriptRoot 'CoreTests.cs'
$tempDir = Join-Path ([System.IO.Path]::GetTempPath()) ("AgySwitcherRunTests_" + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $tempDir -Force | Out-Null

try {
    # 1. Compile and run C# core unit tests in a temp directory
    $cscCandidates = @(
        "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe",
        "$env:WINDIR\Microsoft.NET\Framework\v4.0.30319\csc.exe"
    )
    $csc = $cscCandidates | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
    if (-not $csc) {
        throw "csc.exe (.NET Framework 4.0.30319) not found."
    }

    $testExe = Join-Path $tempDir 'CoreTests.exe'
    $pluginDir = Join-Path $root 'plugin'
    $pluginResources = @(
        "/resource:$(Join-Path $pluginDir 'plugin.json'),plugin.plugin.json",
        "/resource:$(Join-Path $pluginDir 'assets\logo.svg'),plugin.logo.svg",
        "/resource:$(Join-Path $pluginDir 'mcp_server.js'),plugin.mcp_server.js",
        "/resource:$(Join-Path $pluginDir 'skills\account-switcher\SKILL.md'),plugin.SKILL.md"
    )
    $sources = (Get-ChildItem -LiteralPath $srcDir -Filter '*.cs' | Sort-Object Name | ForEach-Object { $_.FullName }) + @($testFile)
    $cscArgs = @(
        '/nologo',
        '/target:exe',
        '/main:AntigravitySwitcherTests.CoreTests',
        '/platform:anycpu',
        '/utf8output',
        "/out:$testExe",
        '/reference:System.dll',
        '/reference:System.Core.dll',
        '/reference:System.Drawing.dll',
        '/reference:System.Windows.Forms.dll',
        '/reference:System.Web.Extensions.dll',
        '/reference:System.Security.dll'
    ) + $pluginResources + $sources

    Write-Host "=== 1. Compiling C# core tests ==="
    & $csc @cscArgs
    if ($LASTEXITCODE -ne 0) {
        throw "Test compilation failed (exit $LASTEXITCODE)."
    }

    Write-Host "=== 2. Running C# core tests ==="
    & $testExe
    if ($LASTEXITCODE -ne 0) {
        throw "C# core tests failed (exit $LASTEXITCODE)."
    }

    # 3. Verify version consistency and UTF-8 without BOM on VERSION
    Write-Host "=== 3. Checking version consistency ==="
    $versionPath = Join-Path $root 'VERSION'
    $versionBytes = [System.IO.File]::ReadAllBytes($versionPath)
    if ($versionBytes.Length -ge 3 -and $versionBytes[0] -eq 0xEF -and $versionBytes[1] -eq 0xBB -and $versionBytes[2] -eq 0xBF) {
        throw "VERSION file must not contain a UTF-8 BOM."
    }
    $expectedVersion = (Get-Content -LiteralPath $versionPath -Raw -Encoding UTF8).Trim()
    $pluginJson = Get-Content -LiteralPath (Join-Path $root 'plugin\plugin.json') -Raw -Encoding UTF8 | ConvertFrom-Json
    if ($pluginJson.version -ne $expectedVersion) {
        throw "plugin/plugin.json version mismatch: '$($pluginJson.version)' != '$expectedVersion'"
    }
    $asmInfo = Get-Content -LiteralPath (Join-Path $root 'src\AssemblyInfo.cs') -Raw -Encoding UTF8
    if ($asmInfo -notmatch [regex]::Escape("AssemblyInformationalVersion(`"$expectedVersion`")")) {
        throw "src/AssemblyInfo.cs version mismatch (expected $expectedVersion)"
    }
    $iss = Get-Content -LiteralPath (Join-Path $root 'installer\AntigravitySwitcher.iss') -Raw -Encoding UTF8
    if ($iss -notmatch [regex]::Escape("#define MyAppVersion `"$expectedVersion`"")) {
        throw "installer/AntigravitySwitcher.iss default version mismatch (expected $expectedVersion)"
    }
    $mcpJs = Get-Content -LiteralPath (Join-Path $root 'plugin\mcp_server.js') -Raw -Encoding UTF8
    if ($mcpJs -notmatch [regex]::Escape("version: '$expectedVersion'")) {
        throw "plugin/mcp_server.js SERVER_INFO.version mismatch (expected $expectedVersion)"
    }
    Write-Host "[PASS] Version consistency verified: $expectedVersion"

    # 4. Syntax-check and JSON-RPC smoke test for plugin/mcp_server.js
    Write-Host "=== 4. Running MCP plugin smoke test ==="
    $node = Get-Command 'node' -ErrorAction SilentlyContinue
    if (-not $node) {
        throw "Node.js is required to test plugin/mcp_server.js."
    }
    $mcpPath = Join-Path $root 'plugin\mcp_server.js'
    & $node.Source --check $mcpPath
    if ($LASTEXITCODE -ne 0) {
        throw "node --check failed on plugin/mcp_server.js"
    }

    $fakeLocalAppData = Join-Path $tempDir 'localappdata'
    $fakeCfgDir = Join-Path $fakeLocalAppData 'AntigravitySwitcher'
    New-Item -ItemType Directory -Path $fakeCfgDir -Force | Out-Null
    $fakeProfiles = @{
        SchemaVersion = 1
        ActiveProfileId = 'default'
        Language = 'en'
        ThemeMode = 'dark'
        Profiles = @(
            @{
                Id = 'default'
                Name = 'Default'
                AccountEmail = 'alpha@example.com'
                Quota = @{
                    UpdatedAt = '2026-12-20T12:00:00Z'
                    Groups = @(
                        @{
                            Name = 'Gemini'
                            Buckets = @(
                                @{ Window = '5h'; RemainingFraction = 0.8 },
                                @{ Window = 'weekly'; RemainingFraction = 0.5 }
                            )
                        }
                    )
                    AvailableModels = @('Gemini Helium (High)', 'Gemini Helium (Low)', 'Gemini Hydrogen (Medium)')
                }
            }
        )
    } | ConvertTo-Json -Depth 10
    [System.IO.File]::WriteAllText((Join-Path $fakeCfgDir 'profiles.json'), $fakeProfiles, (New-Object System.Text.UTF8Encoding($false)))

    $smokeScript = @'
const assert = require('assert');
const { spawn } = require('child_process');
const readline = require('readline');

const serverPath = process.argv[2];
const expectedVersion = process.argv[3];
const fakeLocalAppData = process.argv[4];
const child = spawn(process.execPath, [serverPath], {
  env: { ...process.env, LOCALAPPDATA: fakeLocalAppData },
  stdio: ['pipe', 'pipe', 'pipe']
});

let childStderr = '';
child.stderr.on('data', (d) => { childStderr += d.toString(); });
child.on('error', (err) => { console.error('[FAIL] child error:', err); });

const hardTimeout = setTimeout(() => {
  try { rl.close(); } catch {}
  try { child.kill(); } catch {}
  console.error('[FAIL] MCP smoke test timed out at step:', currentStep, 'stderr:', childStderr);
  process.exit(1);
}, 15000);
let currentStep = 'init';

const rl = readline.createInterface({ input: child.stdout });
const pending = new Map();
const nullErrors = [];
rl.on('line', (line) => {
  const msg = JSON.parse(line);
  if (msg.id === null && msg.error) {
    nullErrors.push(msg.error);
  } else if (msg.id !== undefined && msg.id !== null && pending.has(msg.id)) {
    const resolve = pending.get(msg.id);
    pending.delete(msg.id);
    resolve(msg);
  }
});

function call(id, method, params) {
  return new Promise((resolve) => {
    pending.set(id, resolve);
    child.stdin.write(JSON.stringify({ jsonrpc: '2.0', id, method, params: params || {} }) + '\n');
  });
}

(async () => {
  const fs = require('fs');
  const path = require('path');
  const profilesPath = path.join(fakeLocalAppData, 'AntigravitySwitcher', 'profiles.json');

  currentStep = 'initialize';
  const init = await call(1, 'initialize', {});
  assert.strictEqual(init.result.serverInfo.version, expectedVersion, 'SERVER_INFO version mismatch');

  currentStep = 'tools/list';
  const tools = await call(2, 'tools/list', {});
  const names = tools.result.tools.map((t) => t.name);
  assert(names.includes('open_account_switcher') && names.includes('app_sync_all') && names.includes('app_set_language'));

  currentStep = 'resources';
  const resList = await call(3, 'resources/list', {});
  assert.strictEqual(resList.result.resources.length, 1);

  const resRead = await call(4, 'resources/read', { uri: resList.result.resources[0].uri });
  const html = resRead.result.contents[0].text;
  assert(html.includes("version: '" + expectedVersion + "'"), 'appInfo.version in HTML must match expectedVersion');
  const scriptMatch = html.match(/<script>([\s\S]*?)<\/script>/);
  assert(scriptMatch && scriptMatch[1], 'Launcher HTML must contain inline <script>');
  const inlineJsPath = path.join(path.dirname(serverPath), 'launcher_inline_check.js');
  fs.writeFileSync(inlineJsPath, scriptMatch[1], 'utf8');
  try {
    require('child_process').execFileSync(process.execPath, ['--check', inlineJsPath], { stdio: 'pipe' });
  } finally {
    try { fs.unlinkSync(inlineJsPath); } catch {}
  }
  assert(scriptMatch[1].includes("msgText.indexOf('\\n\\nSkipped: ')"), 'Inline script must keep escaped newline literal for Skipped check');

  currentStep = 'list_accounts';
  const listAcc = await call(5, 'tools/call', { name: 'list_accounts', arguments: {} });
  assert.strictEqual(listAcc.result.structuredContent.accounts.length, 1);
  assert.strictEqual(listAcc.result.structuredContent.accounts[0].displayName, 'alpha@example.com');
  assert.strictEqual(listAcc.result.structuredContent.accounts[0].fiveHourPct, 80);
  assert.strictEqual(listAcc.result.structuredContent.accounts[0].weeklyPct, 50);
  assert.strictEqual(listAcc.result.structuredContent.accounts[0].modelCount, 2, 'modelCount must deduplicate effort levels');

  currentStep = 'app_set_language_fa';
  const setFa = await call(6, 'tools/call', { name: 'app_set_language', arguments: { language: 'fa' } });
  assert.strictEqual(setFa.result.isError, false);
  assert.strictEqual(setFa.result.structuredContent.language, 'fa');
  assert(fs.existsSync(profilesPath + '.bak'), 'app_set_language fallback must keep profiles.json.bak updated');

  currentStep = 'app_set_language_en';
  const setEn = await call(7, 'tools/call', { name: 'app_set_language', arguments: { language: 'en' } });
  assert.strictEqual(setEn.result.isError, false);
  assert.strictEqual(setEn.result.structuredContent.language, 'en');

  // Verify null entries inside Profiles do not crash list_accounts
  currentStep = 'null_profile_entry';
  const nullCfg = JSON.parse(fs.readFileSync(profilesPath, 'utf8'));
  nullCfg.Profiles.unshift(null);
  fs.writeFileSync(profilesPath, JSON.stringify(nullCfg), 'utf8');
  const listNullSafe = await call(13, 'tools/call', { name: 'list_accounts', arguments: {} });
  assert.strictEqual(listNullSafe.result.structuredContent.accounts.length, 1, 'Null entry in Profiles must be filtered safely');
  nullCfg.Profiles.shift();
  fs.writeFileSync(profilesPath, JSON.stringify(nullCfg), 'utf8');

  // Verify PrivacyMode masks emails in plugin summary
  currentStep = 'privacy_mode';
  const privCfg = JSON.parse(fs.readFileSync(profilesPath, 'utf8'));
  privCfg.PrivacyMode = true;
  fs.writeFileSync(profilesPath, JSON.stringify(privCfg), 'utf8');
  const listPriv = await call(8, 'tools/call', { name: 'list_accounts', arguments: {} });
  assert.strictEqual(listPriv.result.structuredContent.accounts[0].displayName, 'al\u2022\u2022\u2022\u2022@example.com', 'PrivacyMode must mask email in plugin');

  currentStep = 'invalid_ids';
  const badId1 = await call(9, 'tools/call', { name: 'switch_account', arguments: { id: '../escape' } });
  assert.strictEqual(badId1.result.isError, true, 'Invalid profile id must fail');
  assert.strictEqual(badId1.result.content[0].text, 'Invalid profile id.');

  const badId2 = await call(10, 'tools/call', { name: 'app_switch_account', arguments: { id: '--install-plugin' } });
  assert.strictEqual(badId2.result.isError, true, 'Flag-like profile id must fail');
  assert.strictEqual(badId2.result.content[0].text, 'Invalid profile id.');

  currentStep = 'sync_missing';
  const syncMissing = await call(11, 'tools/call', { name: 'app_sync_all', arguments: {} });
  assert.strictEqual(syncMissing.result.isError, true, 'app_sync_all without configured exe must report isError');

  // Verify app_set_language reports isError when profiles.json is corrupt
  currentStep = 'set_language_corrupt';
  fs.writeFileSync(profilesPath, '{corrupt', 'utf8');
  const setErr = await call(12, 'tools/call', { name: 'app_set_language', arguments: { language: 'fa' } });
  assert.strictEqual(setErr.result.isError, true, 'app_set_language must report error when profiles.json cannot be updated');

  // Verify switch.log rotation at 256 KB
  currentStep = 'log_rotation';
  const logDir = path.join(fakeLocalAppData, 'AntigravitySwitcher');
  fs.writeFileSync(path.join(logDir, 'switch.log'), 'x'.repeat(262144), 'utf8');
  const staleRot = path.join(logDir, 'switch.log.rot.stale123.tmp');
  fs.writeFileSync(staleRot, 'old', 'utf8');
  const past = new Date(Date.now() - 120000);
  fs.utimesSync(staleRot, past, past);
  const vm = require('vm');
  const src = fs.readFileSync(serverPath, 'utf8');
  const maxMatch = src.match(/const MAX_LOG_BYTES = \d+ \* \d+;/);
  const fnMatch = src.match(/function logSwitchEvent\([\s\S]*?\n\}/);
  assert(maxMatch && fnMatch, 'MAX_LOG_BYTES and logSwitchEvent must exist');
  const ctx = {
    fs, path, os: require('os'), crypto: require('crypto'),
    process: { pid: 12345, env: { LOCALAPPDATA: fakeLocalAppData } },
    Date,
  };
  vm.runInNewContext(maxMatch[0] + '\n' + fnMatch[0] + '\nlogSwitchEvent("rotate-test");', ctx);
  assert(fs.existsSync(path.join(logDir, 'switch.log.old')), 'switch.log.old must be created after 256 KB rotation');
  const rotatedSize = fs.statSync(path.join(logDir, 'switch.log')).size;
  assert(rotatedSize < 1024, 'New switch.log should contain only the rotated entry');
  assert(!fs.existsSync(path.join(logDir, 'switch.log.lock')), 'switch.log.lock must be cleaned up');
  assert(!fs.existsSync(staleRot), 'Stale switch.log.rot.*.tmp must be cleaned up on rotation');

  currentStep = 'sync_all_no_latch';
  const syncFnMatch = src.match(/function runSyncAll\([\s\S]*?\n\}/);
  assert(syncFnMatch, 'runSyncAll must exist');
  const EventEmitter = require('events');
  let exeValue = '';
  let spawnCalls = 0;
  const syncCtx = {
    syncAllInFlight: null,
    syncAllTimedOut: false,
    syncAllChildExited: true,
    MAX_CHILD_OUTPUT_BYTES: 65536,
    StringDecoder: require('string_decoder').StringDecoder,
    path, process, setTimeout, clearTimeout,
    getSwitcherExe: () => exeValue,
    readAccountsSummary: () => ({ accounts: [] }),
    logSwitchEvent: () => {},
    getSystemExe: (a, b) => b,
    spawn: () => {
      spawnCalls++;
      if (spawnCalls === 1) throw new Error('spawn EACCES');
      const ee = new EventEmitter();
      ee.stdout = null; ee.stderr = null;
      process.nextTick(() => { ee.emit('exit', 0); ee.emit('close', 0); });
      return ee;
    },
  };
  await vm.runInNewContext(
    syncFnMatch[0] + '\n(async () => { ' +
    'const r1 = await runSyncAll(); if (r1.ok) throw new Error("r1 should fail"); ' +
    'setExe("C:\\\\fake\\\\Antigravity Switcher.exe"); ' +
    'const r2 = await runSyncAll(); if (r2.ok) throw new Error("r2 should fail"); ' +
    'const r3 = await runSyncAll(); if (!r3.ok) throw new Error("r3 should succeed after unlatched retry: " + r3.error); ' +
    '})()',
    Object.assign(syncCtx, { setExe: (v) => { exeValue = v; } })
  ).catch((e) => { throw new Error('sync_all_no_latch failed: ' + e.message); });

  currentStep = 'jsonrpc_null_and_oversized';
  child.stdin.write('null\n');
  child.stdin.write('{"jsonrpc":"2.0","id":null,"method":"ping"}\n');
  child.stdin.write(' '.repeat(1024 * 1024 + 16) + '\n');
  const pingAfter = await call(0, 'ping', {});
  assert(pingAfter && pingAfter.id === 0 && pingAfter.result, 'Server must stay alive after null & oversized lines and handle id=0');
  assert(nullErrors.filter((e) => e.code === -32600).length >= 2, 'Expected -32600 for bare null and id:null request');
  assert(nullErrors.filter((e) => e.code === -32700).length >= 1, 'Expected -32700 for oversized stdin line');

  clearTimeout(hardTimeout);
  rl.close();
  child.kill();
  await new Promise((r) => { child.once('exit', r); setTimeout(r, 1500); });
  console.log('[PASS] MCP plugin JSON-RPC smoke test');
  process.exit(0);
})().catch((err) => {
  clearTimeout(hardTimeout);
  rl.close();
  child.kill();
  console.error('[FAIL] MCP smoke test:', err);
  process.exit(1);
});
'@
    $smokePath = Join-Path $tempDir 'mcp_smoke.js'
    # Copy mcp_server.js into $tempDir so a local plugin/launcher-config.json can NEVER leak into real %LOCALAPPDATA%
    $isolatedMcpPath = Join-Path $tempDir 'mcp_server.js'
    Copy-Item -LiteralPath $mcpPath -Destination $isolatedMcpPath -Force
    [System.IO.File]::WriteAllText($smokePath, $smokeScript, (New-Object System.Text.UTF8Encoding($false)))
    & $node.Source $smokePath $isolatedMcpPath $expectedVersion $fakeLocalAppData
    if ($LASTEXITCODE -ne 0) {
        throw "MCP plugin smoke test failed."
    }

    Write-Host "ALL TESTS PASSED."
}
finally {
    if (Test-Path -LiteralPath $tempDir) {
        Remove-Item -LiteralPath $tempDir -Recurse -Force -ErrorAction SilentlyContinue
    }
}
