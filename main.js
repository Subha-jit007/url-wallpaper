const { app, BrowserWindow, Tray, Menu, screen, ipcMain, dialog } = require("electron");
const { spawn, execFile } = require("child_process");
const path = require("path");
const fs = require("fs");
const os = require("os");

const CONFIG_PATH = path.join(app.getPath("userData"), "config.json");
const WINDOW_TITLE = "url-wallpaper-host";

function loadConfig() {
  try {
    return JSON.parse(fs.readFileSync(CONFIG_PATH, "utf-8"));
  } catch {
    return { url: "https://subhajitmahata.vercel.app", reloadMinutes: 0 };
  }
}

function saveConfig(cfg) {
  fs.writeFileSync(CONFIG_PATH, JSON.stringify(cfg, null, 2));
}

let win = null;
let tray = null;
let reloadTimer = null;

function embedAsWallpaper() {
  const script = path.join(__dirname, "embed.ps1");
  execFile(
    "powershell.exe",
    ["-NoProfile", "-ExecutionPolicy", "Bypass", "-File", script, "-WindowTitle", WINDOW_TITLE],
    (err, stdout, stderr) => {
      if (err) {
        console.error("embed failed:", err, stderr);
        return;
      }
      console.log(stdout.trim());
    }
  );
}

function createWindow(url) {
  const primary = screen.getPrimaryDisplay();
  const { width, height } = primary.workAreaSize;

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
  win.loadURL(url);

  win.webContents.on("did-finish-load", () => {
    setTimeout(embedAsWallpaper, 500);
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
