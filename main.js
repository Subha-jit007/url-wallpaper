const { app, BrowserWindow, Tray, Menu, screen, ipcMain, dialog } = require("electron");
const { spawn, execFile } = require("child_process");
const path = require("path");
const fs = require("fs");
const os = require("os");

const CONFIG_PATH = path.join(app.getPath("userData"), "config.json");
const WINDOW_TITLE = "url-wallpaper-host";

// Only one wallpaper host at a time. A second launch just hands its URL to the
// running instance instead of spawning a duplicate (which caused the cache
// "Access is denied" errors and two windows fighting over the desktop).
const gotLock = app.requestSingleInstanceLock();
if (!gotLock) {
  app.quit();
} else {
  app.on("second-instance", (_e, argv) => {
    const passed = argv.find((a) => a.startsWith("--url="));
    if (passed) setUrl(passed.slice("--url=".length));
    if (win) embedAsWallpaper();
  });
}

function loadConfig() {
  try {
    return JSON.parse(fs.readFileSync(CONFIG_PATH, "utf-8"));
  } catch {
    return { url: "https://subhajitmahata.vercel.app", reloadMinutes: 0, disableGpu: false };
  }
}

// Some machines (notably dual-GPU laptops) render a black wallpaper when the
// Chromium window is reparented into WorkerW. Passing --disable-gpu / config
// disableGpu:true forces software compositing and fixes it. Cheap safety net.
{
  const cfg = loadConfig();
  if (cfg.disableGpu || process.argv.includes("--disable-gpu")) {
    app.disableHardwareAcceleration();
    app.commandLine.appendSwitch("disable-gpu");
    app.commandLine.appendSwitch("disable-gpu-compositing");
  }
}

function saveConfig(cfg) {
  fs.writeFileSync(CONFIG_PATH, JSON.stringify(cfg, null, 2));
}

let win = null;
let tray = null;
let reloadTimer = null;
let autoScrollTimer = null;
let autoScrollDir = 1;
let inputHook = null;

// Manual scrolling: input-hook.ps1 watches for wheel events over the desktop
// and prints "<delta> <x> <y>"; we replay each one into the page. This is what
// makes the wallpaper feel like a real page again -- the icon layer swallows
// the wheel, so without this the only way to move the page is autoScroll.
function startInputForwarding() {
  if (inputHook) return;
  const script = path.join(__dirname, "input-hook.ps1");
  inputHook = spawn(
    "powershell.exe",
    ["-NoProfile", "-ExecutionPolicy", "Bypass", "-File", script],
    { windowsHide: true }
  );

  let buf = "";
  inputHook.stdout.on("data", (chunk) => {
    buf += chunk.toString();
    const lines = buf.split(/\r?\n/);
    buf = lines.pop();
    for (const line of lines) {
      const t = line.trim();
      if (!t || t === "READY") continue;
      const [delta, x, y] = t.split(" ").map(Number);
      if (!Number.isFinite(delta) || !win || win.isDestroyed()) continue;
      // A wheel notch is +/-120 and Electron's deltaY uses the same sign
      // convention, so the delta forwards as-is and one notch of the real
      // wheel moves the page exactly as far as it would in a browser.
      win.webContents.sendInputEvent({
        type: "mouseWheel",
        x: Number.isFinite(x) ? x : 10,
        y: Number.isFinite(y) ? y : 10,
        deltaX: 0,
        deltaY: delta,
        canScroll: true,
      });
    }
  });

  inputHook.stderr.on("data", (d) => console.error("input-hook:", d.toString().trim()));
  inputHook.on("exit", (code) => {
    console.error("input-hook exited", code);
    inputHook = null;
  });
}

// An embedded wallpaper gets NO input: once the window is parented under
// Progman/WorkerW the icon layer owns every click and wheel event, so a
// scroll-driven site would sit on its hero frame forever. Drive it from here.
// Real mouseWheel input events (not window.scrollTo) so smooth-scroll libs
// like Lenis and GSAP ScrollTrigger react exactly as they do to a real wheel.
function startAutoScroll(cfg) {
  if (autoScrollTimer) clearInterval(autoScrollTimer);
  // Opt-IN. Manual wheel forwarding is the default way to move the page;
  // auto-scroll is the "leave it running as ambient motion" mode.
  if (cfg.autoScroll !== true) return;

  const step = cfg.autoScrollSpeed || 2; // px per tick @ ~30fps
  let sinceCheck = 0;

  autoScrollTimer = setInterval(async () => {
    if (!win || win.isDestroyed()) return;
    win.webContents.sendInputEvent({
      type: "mouseWheel",
      x: 10,
      y: 10,
      deltaX: 0,
      deltaY: -step * autoScrollDir,
      canScroll: true,
    });

    // Every ~1s, ping-pong at the ends instead of jumping back to the top,
    // which would hard-cut every scroll animation on the page.
    if (++sinceCheck < 30) return;
    sinceCheck = 0;
    try {
      const atEnd = await win.webContents.executeJavaScript(
        "(() => { const d=document.documentElement;" +
          " const y=window.scrollY||d.scrollTop||0;" +
          " const max=(d.scrollHeight||0)-window.innerHeight;" +
          " if (max <= 0) return 0;" +
          " if (y >= max - 4) return 1; if (y <= 4) return -1; return 0; })()",
        true
      );
      if (atEnd === 1) autoScrollDir = -1;
      else if (atEnd === -1) autoScrollDir = 1;
    } catch {
      /* page navigating or not ready — keep scrolling, retry next tick */
    }
  }, 33);
}

function embedAsWallpaper(attempt = 1) {
  const MAX_ATTEMPTS = 4;
  const script = path.join(__dirname, "embed.ps1");
  execFile(
    "powershell.exe",
    ["-NoProfile", "-ExecutionPolicy", "Bypass", "-File", script, "-WindowTitle", WINDOW_TITLE],
    (err, stdout, stderr) => {
      const out = (stdout || "").trim();
      const ok = !err && out.startsWith("OK");
      if (ok) {
        console.log(out);
        return;
      }
      // The WorkerW layer isn't always ready on the first try (slow shells,
      // fresh logins). Retry with backoff before giving up.
      console.error(`embed attempt ${attempt} failed:`, out || err, stderr || "");
      if (attempt < MAX_ATTEMPTS) {
        setTimeout(() => embedAsWallpaper(attempt + 1), attempt * 700);
      }
    }
  );
}

function createWindow(url) {
  const primary = screen.getPrimaryDisplay();
  // Full display bounds, NOT workAreaSize: workArea excludes the taskbar, and
  // with resizable:false that size gets pinned as the min/max, so embed.ps1's
  // full-screen MoveWindow was clamped and left a strip of desktop uncovered.
  const { width, height } = primary.size;

  win = new BrowserWindow({
    title: WINDOW_TITLE,
    width,
    height,
    x: 0,
    y: 0,
    frame: false,
    resizable: false,
    movable: false,
    minimizable: false,
    maximizable: false,
    closable: true,
    skipTaskbar: true,
    show: true,
    backgroundColor: "#000000",
    webPreferences: {
      contextIsolation: true,
      backgroundThrottling: false,
    },
  });

  win.setMenuBarVisibility(false);

  // Keep the OS window title fixed to WINDOW_TITLE. Otherwise the loaded page's
  // <title> overwrites it and embed.ps1 can't reliably find the window to
  // reparent (this was the intermittent "could not find window" failure).
  win.on("page-title-updated", (e) => e.preventDefault());

  win.loadURL(url);

  win.webContents.on("did-finish-load", () => {
    setTimeout(() => embedAsWallpaper(), 500);
    // Restart from the top on every (re)load so a reload can't leave the
    // ping-pong stuck driving against an end it already reached.
    autoScrollDir = 1;
    setTimeout(() => startAutoScroll(loadConfig()), 1500);
  });

  // Re-embed if the display arrangement or resolution changes (unplugging a
  // monitor, DPI change) — otherwise the window detaches and floats.
  screen.on("display-metrics-changed", () => {
    const p = screen.getPrimaryDisplay().size;
    if (win) win.setBounds({ x: 0, y: 0, width: p.width, height: p.height });
    setTimeout(() => embedAsWallpaper(), 300);
  });

  win.webContents.on("did-fail-load", (_e, code, desc) => {
    console.error("failed to load", url, code, desc);
  });

  win.on("closed", () => {
    win = null;
  });
}

function setUrl(newUrl) {
  const cfg = loadConfig();
  cfg.url = newUrl;
  saveConfig(cfg);
  if (win) {
    win.loadURL(newUrl);
  }
}

function scheduleReload(minutes) {
  if (reloadTimer) clearInterval(reloadTimer);
  if (minutes > 0) {
    reloadTimer = setInterval(() => {
      if (win) win.reload();
    }, minutes * 60 * 1000);
  }
}

function buildTray() {
  tray = new Tray(path.join(__dirname, "assets", "tray.ico"));
  const cfg = loadConfig();

  const menu = Menu.buildFromTemplate([
    { label: `Current: ${cfg.url}`, enabled: false },
    { type: "separator" },
    {
      label: "Change wallpaper URL...",
      click: () => promptForUrl(),
    },
    {
      label: "Reload",
      click: () => {
        if (win) win.reload();
      },
    },
    {
      label: "Re-attach to desktop",
      click: () => embedAsWallpaper(),
    },
    {
      label: "Auto-scroll",
      type: "checkbox",
      checked: cfg.autoScroll === true,
      click: (item) => {
        const c = loadConfig();
        c.autoScroll = item.checked;
        saveConfig(c);
        if (item.checked) startAutoScroll(c);
        else if (autoScrollTimer) clearInterval(autoScrollTimer);
      },
    },
    { type: "separator" },
    {
      label: "Start with Windows",
      type: "checkbox",
      checked: app.getLoginItemSettings().openAtLogin,
      click: (item) => {
        app.setLoginItemSettings({ openAtLogin: item.checked });
      },
    },
    { type: "separator" },
    { label: "Quit", click: () => app.quit() },
  ]);

  tray.setToolTip("url-wallpaper");
  tray.setContextMenu(menu);
}

function promptForUrl() {
  // simple prompt via a tiny BrowserWindow form (no native input-box in Electron)
  const promptWin = new BrowserWindow({
    width: 480,
    height: 160,
    resizable: false,
    minimizable: false,
    maximizable: false,
    title: "Set wallpaper URL",
    webPreferences: { contextIsolation: true, preload: path.join(__dirname, "preload.js") },
  });
  promptWin.setMenuBarVisibility(false);
  promptWin.loadFile(path.join(__dirname, "prompt.html"));
}

ipcMain.on("set-url", (_evt, url) => {
  setUrl(url);
});

function getUrlFromArgs() {
  const arg = process.argv.find((a) => a.startsWith("--url="));
  return arg ? arg.slice("--url=".length) : null;
}

app.whenReady().then(() => {
  const cfg = loadConfig();
  const argUrl = getUrlFromArgs();
  if (argUrl) {
    cfg.url = argUrl;
    saveConfig(cfg);
  }
  createWindow(cfg.url);
  startInputForwarding();
  buildTray();
  scheduleReload(cfg.reloadMinutes || 0);

  if (!app.getLoginItemSettings().openAtLogin) {
    app.setLoginItemSettings({
      openAtLogin: true,
      args: [__dirname, `--url=${cfg.url}`],
    });
  }
});

app.on("will-quit", () => {
  // The hook helper is a detached powershell process; without this it would
  // outlive the app and keep a global mouse hook installed for nothing.
  if (inputHook) inputHook.kill();
});

app.on("window-all-closed", () => {
  // keep running via tray even if the wallpaper window is closed
});
