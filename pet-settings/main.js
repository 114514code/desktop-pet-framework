/**
 * 桌宠 AI 设置窗口。
 *
 * 用法：electron.exe --no-sandbox [--user-data-dir=<dir>] main.js --dsh-home="<DSH_HOME>"
 *       （也兼容直接传一个 http(s) 地址）
 *
 * 为什么不在命令行里传带 #token= 的地址：令牌会出现在进程列表和崩溃日志里。
 * 这里改为自己读 <DSH_HOME>\dsh-pet\standalone-runtime.json，命令行只留目录。
 */
'use strict';

const fs = require('node:fs');
const path = require('node:path');
const { app, BrowserWindow } = require('electron');

const RUNTIME_REL = path.join('dsh-pet', 'standalone-runtime.json');

function settingsUrlFromHome(home) {
  const file = path.join(home, RUNTIME_REL);
  const runtime = JSON.parse(fs.readFileSync(file, 'utf8'));
  if (runtime && typeof runtime.settingsUrl === 'string' && runtime.settingsUrl) return runtime.settingsUrl;
  if (runtime && runtime.token && runtime.port) {
    return `http://127.0.0.1:${runtime.port}/standalone-ai/#token=${runtime.token}`;
  }
  return null;
}

function resolveTarget(argv) {
  const direct = argv.find((arg) => /^https?:\/\//.test(arg));
  if (direct) return direct;
  const homeArg = argv.find((arg) => arg.startsWith('--dsh-home='));
  if (!homeArg) return null;
  return settingsUrlFromHome(homeArg.slice('--dsh-home='.length));
}

const target = resolveTarget(process.argv.slice(2));
if (!target) {
  console.error('[pet-settings] 启动参数里既没有设置页地址，也没有可用的 --dsh-home= 目录');
  app.exit(2);
} else {
  app.disableHardwareAcceleration();
  app.whenReady().then(async () => {
    const win = new BrowserWindow({
      width: 920,
      height: 800,
      minWidth: 620,
      minHeight: 520,
      title: '桌宠 AI 设置',
      autoHideMenuBar: true,
      backgroundColor: '#f6f7fb',
      show: false,
    });
    win.once('ready-to-show', () => win.show());
    win.webContents.setWindowOpenHandler(() => ({ action: 'deny' }));
    const origin = new URL(target).origin;
    win.webContents.on('will-navigate', (event, next) => {
      let ok = false;
      try { ok = new URL(next).origin === origin; } catch { ok = false; }
      if (!ok) event.preventDefault();
    });
    win.webContents.on('render-process-gone', (_event, details) => {
      console.error('[pet-settings] 渲染进程退出:', details && details.reason);
    });
    try {
      await win.loadURL(target);
    } catch (error) {
      // 只打错误类型，不打地址——地址里带令牌。
      console.error('[pet-settings] 打开设置页失败:', (error && error.message) || String(error));
      app.exit(1);
      return;
    }
    console.error('[pet-settings] 设置页已加载');
  });
  app.on('window-all-closed', () => app.quit());
}