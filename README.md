# url-wallpaper

Turn any website into a live, interactive Windows desktop wallpaper.

No native modules, no Rust toolchain required, just Electron + a PowerShell
script doing the classic WorkerW desktop-embed trick (with a fallback for
newer Windows 11 builds that dropped the separate WorkerW layer).

```
npx url-wallpaper https://your-site.com
```

That's it. Your site now renders live, behind your desktop icons, full
interactivity included (scroll, hover, WebGL, video, anything the page does).

## Why

Wallpaper Engine and similar tools are great but paid and closed-source for
this specific use case. This is a ~250-line, MIT, single-purpose tool: point
it at a URL, get a live wallpaper.

## Requirements

- Windows 10/11
- Node.js 18+

## Usage

**Quick run (no install):**
```
npx url-wallpaper https://subhajitmahata.vercel.app
```

**From source:**
```
git clone https://github.com/Subha-jit007/url-wallpaper
cd url-wallpaper
npm install
npm start -- --url=https://your-site.com
```

**Easiest (Windows, no terminal):**
```
powershell -ExecutionPolicy Bypass -File install.ps1
```
This installs dependencies if needed and drops a **URL Wallpaper** shortcut on
your desktop. Double-click it to start (launches with no console window). You
can also just double-click **`Start Wallpaper.bat`** in the folder.

**Black wallpaper on a dual-GPU laptop?** Set `"disableGpu": true` in
`%APPDATA%\url-wallpaper\config.json`, or launch with `--disable-gpu`. That
forces software compositing and fixes the reparented-window black screen.

Once running, a tray icon appears (bottom-right, may be under the hidden
icons arrow). Right-click it to:
- change the wallpaper URL
- force a reload
- re-attach to the desktop (if Explorer restarted and it detached)
- toggle "start with Windows"
- quit

The app remembers your URL and re-applies it automatically on next login.

## How it works

1. An Electron `BrowserWindow` loads your URL, frameless, sized to your
   primary display.
2. `embed.ps1` sends the desktop `Progman` window the undocumented
   `0x052C` message, which asks it to spawn a `WorkerW` window behind the
   desktop icons.
3. The script enumerates top-level windows and picks the **empty `WorkerW`**
   (a `WorkerW` with no `SHELLDLL_DefView` child) — that's the layer painted
   *behind* the icons. The Electron window is `SetParent`-ed into it, sized to
   the full screen via `GetSystemMetrics`, and pushed to the bottom of the
   z-order, so the desktop icons stay on top and clickable.
4. On builds where no separate `WorkerW` exists, it falls back to reparenting
   into `Progman` directly (again at the bottom of the z-order) rather than
   into the icon host, which keeps the icons visible.

The Electron window title is pinned to `url-wallpaper-host` (the loaded page's
`<title>` is prevented from overwriting it) so the embed script can reliably
find the window every time. A single-instance lock stops duplicate hosts, and
the embed retries a few times to survive slow logins.

## Wallpaper vanished? Run the doctor

```
powershell -ExecutionPolicy Bypass -File doctor.ps1
```

Only **one** app can own the desktop wallpaper layer. Every disappearance so far
has been another live-wallpaper app grabbing that layer first at login, not a
bug in the embed. `doctor.ps1` lists the squatters, shows which autostart
entries will re-take the layer at next boot, and confirms whether we are
actually embedded.

To evict them, and to stop them coming back at boot:

```
powershell -ExecutionPolicy Bypass -File doctor.ps1 -Fix -RemoveAutostart
```

`-RemoveAutostart` prints each `HKCU\...\CurrentVersion\Run` value before
deleting it, so you can re-add it later if you change your mind.

Known squatters:

- **Lively Wallpaper** — auto-starts at login and typically wins the race by
  ~10 seconds. Kill order matters: `Lively.Watchdog` first, then
  `Lively.Player.WebView2`, then `Lively` (the watchdog respawns the player).
- **Wallpaper Engine** — same conflict.
- **`url-wallpaper.exe` from a `bin\Debug` path** — the parked C#/WebView2
  rewrite of this tool (branch `csharp-webview2-rewrite`). A stale Run entry
  can keep launching it alongside the Electron host.

**Two things that look like failure but aren't:**

- `FindWindow` returning 0 for `url-wallpaper-host`. Once embedded, the host is
  a *child* of `Progman`, and `FindWindow` only walks top-level windows.
  Enumerate `Progman`'s children instead (what `doctor.ps1` does).
- Running `embed.ps1` by hand and getting `could not find window`. That is the
  same top-level-only lookup — the message means *already embedded*.

The embed also retries a few times after launch, so a check run immediately
after starting the app can report "not embedded" and then be fine a second
later. Re-run the doctor before concluding anything.

## Limitations

- Windows only (the whole trick is Win32-specific).
- If `explorer.exe` restarts (crash, "Restart Explorer" in Task Manager),
  the wallpaper window can detach. Use "Re-attach to desktop" from the tray,
  or just restart the app.
- Heavy pages (big WebGL scenes) will use GPU/CPU continuously since it's a
  real live browser render, not a static image. Close it if you need the
  headroom.

## License

MIT
