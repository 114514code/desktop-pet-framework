// 桌宠「观察者」：看你在干什么，过一阵让桌宠说一句。
// 用真 Node（node.exe）而不是 PowerShell 跑主循环，原因是本机 .NET/SChannel 的 TLS 坏了
// （PowerShell 调 https://api.deepseek.com 报「接收时发生错误」），而 Node 自带的 fetch 正常。
//
//   node pet-watch.mjs            常驻
//   node pet-watch.mjs --test     立刻生成一句并投递
//   node pet-watch.mjs --once     只打印一次活动判定
//   node pet-watch.mjs --debug    日志同时打到控制台
//   node pet-watch.mjs --activity "EXCEL|预算表.xlsx"   用假活动测试（跳过窗口探测）

import { spawnSync } from 'node:child_process';
import { readFileSync, writeFileSync, existsSync, appendFileSync, statSync, renameSync, rmSync } from 'node:fs';
import { fileURLToPath } from 'node:url';
import { dirname, join } from 'node:path';
import { homedir } from 'node:os';

const HERE = dirname(fileURLToPath(import.meta.url));
const HARNESS = dirname(HERE);
const CONFIG_PATH = join(HERE, 'config.json');
const LOG_PATH = join(HERE, 'watch.log');
const STATE_PATH = join(HERE, 'state.json');
const PID_PATH = join(HERE, 'watch.pid');
const WINDOW_INFO = join(HERE, 'window-info.ps1');

// 记事本 / PowerShell 写出来的文件常带 BOM，JSON.parse 会直接失败，统一先剥掉
const readText = (p) => readFileSync(p, 'utf8').replace(/^\uFEFF/, '');

const argv = process.argv.slice(2);
// cmd 里传 -Test / -test / --test 都认：去掉前导减号、忽略大小写
const norm = (a) => a.replace(/^-+/, '').toLowerCase();
const has = (f) => argv.some((a) => a.startsWith('-') && norm(a) === norm(f));
const argOf = (f) => {
  const i = argv.findIndex((a) => a.startsWith('-') && norm(a) === norm(f));
  return i >= 0 && argv[i + 1] && !argv[i + 1].startsWith('-') ? argv[i + 1] : '';
};
const DEBUG = has('--debug');
const ONCE = has('--once');
const TEST = has('--test');
const FAKE_ACTIVITY = argOf('--activity');

const DEFAULT_CONFIG = {
  enabled: true,
  pollSec: 15,
  sustainSec: 45,
  minGapSec: 240,
  idleResetSec: 600,
  petId: 'main',
  sayDurationMs: 9000,
  api: {
    baseUrl: 'https://api.deepseek.com',
    model: 'deepseek-flash',
    apiKey: '',
    timeoutSec: 25,
    maxTokens: 200
  },
  categories: {
    WINWORD: '写 Word', EXCEL: '弄 Excel', POWERPNT: '做 PPT',
    wps: '写文档', et: '弄表格', wpp: '做演示',
    Code: '写代码', Cursor: '写代码', devenv: '写代码', pycharm64: '写代码', idea64: '写代码',
    WindowsTerminal: '敲命令', pwsh: '敲命令', powershell: '敲命令', cmd: '敲命令', conhost: '敲命令',
    msedge: '上网', chrome: '上网', firefox: '上网',
    explorer: '翻文件',
    Spotify: '听歌', QQMusic: '听歌', cloudmusic: '听歌', foobar2000: '听歌',
    PotPlayerMini64: '看视频', vlc: '看视频', 'mpc-hc64': '看视频'
  },
  games: [
    'dontstarve_steam', "Don't Starve Together", 'Terraria', 'Stardew Valley',
    'Minecraft.Windows', 'GenshinImpact', 'YuanShen', 'StarRail', 'BlueArchive',
    'LeagueClient', 'League of Legends', 'cs2', 'dota2', 'RocketLeague',
    'EscapeFromTarkov', 'Valheim', 'palia', 'hk4e'
  ],
  chatApps: ['WeChat', 'Weixin', 'QQ', 'TIM', 'DingTalk', 'Feishu', 'WeCom', 'Telegram', 'Discord', 'Slack'],
  secretPatterns: ['密码', 'password', '银行', '支付', '转账', '验证码', '身份证', '病历', '工资', '合同'],
  quietOnFullscreen: true,
  memoryLines: 5
};

function log(msg) {
  const line = `[${new Date().toLocaleString('zh-CN', { hour12: false })}] ${msg}`;
  try {
    if (existsSync(LOG_PATH) && statSync(LOG_PATH).size > 512 * 1024) {
      try { rmSync(`${LOG_PATH}.1`, { force: true }); } catch {}
      renameSync(LOG_PATH, `${LOG_PATH}.1`);
    }
    appendFileSync(LOG_PATH, line + '\n', 'utf8');
  } catch {}
  if (DEBUG) console.log(line);
}

function loadConfig() {
  if (!existsSync(CONFIG_PATH)) {
    writeFileSync(CONFIG_PATH, JSON.stringify(DEFAULT_CONFIG, null, 4), 'utf8');
    return DEFAULT_CONFIG;
  }
  try {
    const cfg = JSON.parse(readFileSync(CONFIG_PATH, 'utf8'));
    return { ...DEFAULT_CONFIG, ...cfg, api: { ...DEFAULT_CONFIG.api, ...(cfg.api || {}) } };
  } catch (e) {
    log(`config.json 读不了（${e.message}），用默认值`);
    return DEFAULT_CONFIG;
  }
}

const cfg = loadConfig();

// ---------- 单实例 ----------
function pidAlive(pid) {
  try { process.kill(pid, 0); return true; } catch (e) { return e.code === 'EPERM'; }
}

if (existsSync(PID_PATH) && !ONCE && !TEST) {
  const old = parseInt(readFileSync(PID_PATH, 'utf8').trim(), 10);
  if (old && old !== process.pid && pidAlive(old)) {
    console.log(`观察者已经在运行了（pid=${old}）。要重启就先结束它，或删掉 ${PID_PATH}`);
    process.exit(0);
  }
}
if (!ONCE && !TEST) writeFileSync(PID_PATH, String(process.pid), 'utf8');
process.on('exit', () => {
  if (!ONCE && !TEST) {
    try { if (readFileSync(PID_PATH, 'utf8').trim() === String(process.pid)) rmSync(PID_PATH, { force: true }); } catch {}
  }
});

// ---------- 读当前活动 ----------
function readActivity() {
  if (FAKE_ACTIVITY) {
    const [exe, title] = FAKE_ACTIVITY.split('|');
    return { ok: true, exe: exe || '', title: title || '', fullscreen: false, idleSec: 0, pid: 0 };
  }
  const r = spawnSync('powershell.exe', [
    '-NoProfile', '-NonInteractive', '-ExecutionPolicy', 'Bypass', '-File', WINDOW_INFO
  ], { encoding: 'utf8', timeout: 8000, windowsHide: true });
  if (r.error) { log(`窗口探针启动失败：${r.error.message}`); return null; }
  const out = (r.stdout || '').trim().split(/\r?\n/).filter(Boolean).pop();
  if (!out) { log(`窗口探针没有输出（stderr: ${(r.stderr || '').trim().slice(0, 200)}）`); return null; }
  try { return JSON.parse(out); } catch (e) { log(`窗口探针输出解析失败：${out.slice(0, 200)}`); return null; }
}

function classify(activity) {
  const exe = activity.exe || '';
  const title = activity.title || '';
  let category = '其他';
  if (exe) {
    if (cfg.games.some((g) => g.toLowerCase() === exe.toLowerCase())) category = '打游戏';
    else if (Object.prototype.hasOwnProperty.call(cfg.categories, exe)) category = cfg.categories[exe];
    else if (/deepseek|harness/i.test(title)) category = '折腾 DSH';
  }
  const isChat = cfg.chatApps.some((c) => c.toLowerCase() === exe.toLowerCase());
  let safeTitle = title;
  if (cfg.secretPatterns.some((p) => title.includes(p))) safeTitle = '（已隐藏）';
  if (isChat) safeTitle = '（聊天窗口，标题不外发）';
  return {
    exe, category, title: safeTitle,
    fullscreen: !!activity.fullscreen,
    idleSec: Number(activity.idleSec || 0),
    sig: `${category}|${exe}|${safeTitle}`
  };
}

// ---------- 桌宠 ----------
function findRuntime() {
  const candidates = [];
  if (process.env.DSH_HOME) candidates.push(join(process.env.DSH_HOME, 'dsh-pet', 'standalone-runtime.json'));
  candidates.push(join(HARNESS, 'dsh-pet-standalone-home', 'dsh-pet', 'standalone-runtime.json'));
  candidates.push(join(homedir(), '.dsh', 'dsh-pet', 'standalone-runtime.json'));
  return candidates;
}

async function getLiveRuntime() {
  for (const path of findRuntime()) {
    if (!existsSync(path)) continue;
    try {
      const rt = JSON.parse(readFileSync(path, 'utf8'));
      const res = await fetch(`http://127.0.0.1:${rt.port}/health`, { signal: AbortSignal.timeout(3000) });
      if (!res.ok) continue;
      const health = await res.json();
      if (health.name === 'dsh-pet-standalone') return rt;
    } catch {}
  }
  return null;
}

async function say(text) {
  const rt = await getLiveRuntime();
  if (!rt) { log('桌宠没在运行，这句跳过'); return false; }
  const url = `http://127.0.0.1:${rt.port}/dsh-pet-7340/broadcast?pet=${encodeURIComponent(cfg.petId)}&surface=any`;
  try {
    const res = await fetch(url, {
      method: 'POST',
      headers: { 'Content-Type': 'application/json; charset=utf-8', 'X-DSH-Pet-Token': rt.token },
      body: JSON.stringify({ text, duration: Number(cfg.sayDurationMs || 9000), surface: 'any' }),
      signal: AbortSignal.timeout(5000)
    });
    const body = await res.text();
    if (res.ok && /"ok"\s*:\s*true/.test(body)) { log(`已投递：${text}`); return true; }
    log(`投递被拒（${res.status}）：${body.slice(0, 200)}`);
    return false;
  } catch (e) {
    log(`投递失败：${e.message}`);
    return false;
  }
}

// ---------- 台词 ----------
function readState() {
  try { return JSON.parse(readFileSync(STATE_PATH, 'utf8')); } catch { return {}; }
}
function writeState(state) {
  try { writeFileSync(STATE_PATH, JSON.stringify(state, null, 2), 'utf8'); } catch {}
}

function findApiKey() {
  if (cfg.api.apiKey) return cfg.api.apiKey;
  const files = [
    join(HARNESS, 'dsh-pet-standalone-home', 'dsh-pet', 'standalone-ai.json'),
    join(homedir(), '.dsh', 'dsh-pet', 'standalone-ai.json')
  ];
  for (const f of files) {
    if (!existsSync(f)) continue;
    try {
      const ai = JSON.parse(readFileSync(f, 'utf8'));
      if (ai.apiKey) return ai.apiKey;
      if (ai.deepseekApiKey) return ai.deepseekApiKey;
    } catch {}
  }
  return '';
}

async function makeLine(activity, minutes) {
  const key = findApiKey();
  if (!key) { log('没有 API key（config.json 与 standalone-ai.json 都没读到）'); return ''; }
  const state = readState();
  const recent = Array.isArray(state.recent) ? state.recent.slice(-(cfg.memoryLines || 5)) : [];
  const history = recent.length ? `最近说过：${recent.join(' / ')}` : '最近没说过话。';
  const now = new Date().toLocaleTimeString('zh-CN', { hour: '2-digit', minute: '2-digit', hour12: false });
  const scene = `现在是 ${now}。主人正在「${activity.category}」，前台程序 ${activity.exe || '未知'}，窗口标题：${activity.title || '（无标题）'}，已经这样 ${minutes} 分钟。${history}`;

  const body = {
    model: cfg.api.model,
    messages: [
      { role: 'system', content: '你是一只趴在 Windows 桌面上的蓝色小桌宠（原型是爱吃零食的蓝发小女仆），说话短、口语、有点黏人但不说教。每次只说一句话，不超过 32 个汉字，不加引号、不解释、不复述任务。看到主人换了事情做，就顺着场景随口说一句，像在旁边陪着。不要每次都用「又在…啊」这种句式。' },
      { role: 'user', content: scene }
    ],
    temperature: 1.1,
    max_tokens: Number(cfg.api.maxTokens || 200)
  };

  try {
    const res = await fetch(String(cfg.api.baseUrl).replace(/\/+$/, '') + '/chat/completions', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json', Authorization: `Bearer ${key}` },
      body: JSON.stringify(body),
      signal: AbortSignal.timeout(Number(cfg.api.timeoutSec || 25) * 1000)
    });
    const text = await res.text();
    if (!res.ok) { log(`API ${res.status}：${text.slice(0, 200)}`); return ''; }
    const data = JSON.parse(text);
    let line = (data?.choices?.[0]?.message?.content || '').replace(/[\r\n]+/g, ' ').trim();
    line = line.replace(/^["“「']+|["”」']+$/g, '').trim();
    if (!line) { log('API 返回空内容'); return ''; }
    if (line.length > 60) line = line.slice(0, 60);
    log(`生成：${line}`);
    return line;
  } catch (e) {
    log(`API 调用失败：${e.message}`);
    return '';
  }
}

// ---------- 模式 ----------
async function runOnce() {
  const raw = readActivity();
  if (!raw || raw.ok === false) { console.log('没有前台窗口'); return; }
  const a = classify(raw);
  console.log(JSON.stringify({ exe: a.exe, category: a.category, title: a.title, fullscreen: a.fullscreen, idleSec: a.idleSec }, null, 2));
}

async function runTest() {
  const raw = readActivity();
  const a = raw && raw.ok !== false
    ? classify(raw)
    : { exe: '', category: '其他', title: '', fullscreen: false, idleSec: 0 };
  log(`测试：${a.category} / ${a.exe} / ${a.title}`);
  const line = await makeLine(a, 3);
  if (!line) { console.log('没能生成台词，看 watch.log'); process.exitCode = 1; return; }
  const ok = await say(line);
  if (ok) { console.log('已投递：' + line); return; }
  console.log('生成成功但投递失败，检查桌宠是否在跑');
  process.exitCode = 2;
}

async function loop() {
  console.log('');
  console.log('  dsh-pet 观察者');
  console.log('  ------------------------------------------------------------');
  console.log(`  每 ${cfg.pollSec}s 看一次前台窗口，同一活动持续 ${cfg.sustainSec}s 才算数`);
  console.log(`  两句之间至少隔 ${cfg.minGapSec}s；全屏时${cfg.quietOnFullscreen ? '不打扰' : '照常说'}`);
  console.log(`  日志：${LOG_PATH}`);
  console.log('  Ctrl+C 或关掉这个窗口 = 停止观察');
  console.log('  ------------------------------------------------------------');
  console.log('');
  log(`观察者启动（pid=${process.pid}）：轮询 ${cfg.pollSec}s / 持续 ${cfg.sustainSec}s / 间隔 ${cfg.minGapSec}s`);

  const state = readState();
  let lastSpokenAt = state.lastSpokenAt ? new Date(state.lastSpokenAt) : new Date(0);
  let lastSpokenSig = state.lastSpokenSig || '';
  let candSig = '';
  let candSince = null;
  let activeSince = new Date();
  let lastIdle = 0;
  let petDownLoggedAt = 0;

  for (;;) {
    try {
      if (cfg.enabled === false) { await sleep(30000); continue; }
      const raw = readActivity();
      if (!raw) { await sleep(cfg.pollSec * 1000); continue; }
      if (raw.ok === false) { await sleep(cfg.pollSec * 1000); continue; }

      const a = classify(raw);

      if (lastIdle >= Number(cfg.idleResetSec) && a.idleSec < 30) {
        log('主人回来了');
        candSig = ''; candSince = null; activeSince = new Date();
      }
      lastIdle = a.idleSec;

      if (a.sig !== candSig) { candSig = a.sig; candSince = new Date(); activeSince = new Date(); }

      const sustained = candSince && (Date.now() - candSince.getTime()) / 1000 >= Number(cfg.sustainSec);
      const gapOk = (Date.now() - lastSpokenAt.getTime()) / 1000 >= Number(cfg.minGapSec);
      const quiet = cfg.quietOnFullscreen && a.fullscreen;

      if (sustained && gapOk && !quiet && a.sig !== lastSpokenSig && a.idleSec < 120) {
        const minutes = Math.max(1, Math.round((Date.now() - activeSince.getTime()) / 60000));
        const line = await makeLine(a, minutes);
        if (line && await say(line)) {
          lastSpokenAt = new Date();
          lastSpokenSig = a.sig;
          const st = readState();
          const recent = (Array.isArray(st.recent) ? st.recent : []).concat(line).slice(-20);
          writeState({ recent, lastSpokenAt: lastSpokenAt.toISOString(), lastSpokenSig });
        }
      }

      if (!(await getLiveRuntime())) {
        if (Date.now() - petDownLoggedAt > 600000) { log('桌宠没在运行，先不打扰'); petDownLoggedAt = Date.now(); }
      }
    } catch (e) {
      log(`轮询出错：${e.message}`);
    }
    await sleep(Number(cfg.pollSec) * 1000);
  }
}

function sleep(ms) { return new Promise((r) => setTimeout(r, ms)); }

if (ONCE) { await runOnce(); }
else if (TEST) { await runTest(); }
else { await loop(); }
