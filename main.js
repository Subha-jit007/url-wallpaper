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
  buildTray();
  scheduleReload(cfg.reloadMinutes || 0);

  if (!app.getLoginItemSettings().openAtLogin) {
    app.setLoginItemSettings({
      openAtLogin: true,
      args: [__dirname, `--url=${cfg.url}`],
    });
  }
});

app.on("window-all-closed", () => {
  // keep running via tray even if the wallpaper window is closed
});
