# url-wallpaper

Turn any website into a live, interactive Windows desktop wallpaper.

A single self-contained `.exe`. No runtime to install, no Node, no Electron,
no Rust toolchain. Point it at a URL and your site renders live behind your
desktop icons — scroll, hover, WebGL, video, canvas, anything the page does.

```
url-wallpaper.exe https://your-site.com
```

## Install

Download `url-wallpaper.exe` from
[Releases](https://github.com/Subha-jit007/url-wallpaper/releases) and run it.

Requirements:

- Windows 10 (1809+) or Windows 11
- [WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/)
  — already present on virtually every Windows 11 machine and most Windows 10
  ones, since Edge ships it

That's it. The `.exe` is fully self-contained (~55 MB) — the .NET runtime is
bundled, so there is nothing else to install.

## Usage

```
url-wallpaper.exe https://your-site.com     # set and run
url-wallpaper.exe                            # reuse last URL
url-wallpaper.exe --url=https://example.com  # explicit flag form
url-wallpaper.exe --debug                    # write a diagnostic log
```

A tray icon appears (bottom-right, possibly under the hidden-icons arrow).
Right-click it to change the URL, reload, re-attach to the desktop, toggle
interact mode, toggle start-with-Windows, or quit.

Your URL is remembered and re-applied on next login.

## Interact mode

By default the page sits **behind** your desktop icons, so it is decorative:
your icons and normal desktop clicks work exactly as before. Mouse-wheel
scrolling over empty desktop is forwarded to the page automatically.

For full interaction — clicking links, dragging, precision-touchpad
scrolling — press **Ctrl+Alt+W** (or use the tray menu) to toggle
**interact mode**. The page moves above the icon layer and receives real
input from any device. Press again to send it back behind your icons.

Interact mode exists because precision touchpads route scroll gestures
through Direct Manipulation, which never emits the legacy `WM_MOUSEWHEEL`
message that the automatic passthrough listens for. A regular mouse wheel
works without it; a touchpad needs it.

## How it works

1. `Progman` (the desktop shell window) is sent the undocumented `0x052C`
   message, which asks Explorer to spawn a `WorkerW` window behind the
   desktop icons.
2. A WinForms host window is created **as a `WS_CHILD` of that host from its
   very first `CreateWindowEx` call** — never as a top-level window that is
   re-parented afterward.
3. A WebView2 control fills that window and navigates to your URL.

Step 2 is the whole trick, and it is the part most implementations get wrong.
Creating the window top-level and then calling `SetParent` on it *looks*
correct — Win32 will report the window as visible, correctly sized, and
correctly parented — but Chromium binds its compositor swap chain to the
original top-level `HWND`, and after re-parenting the window silently never
paints again. Being born as a child avoids the failure mode entirely.

On Windows builds where Explorer keeps `SHELLDLL_DefView` directly inside
`Progman` with no separate `WorkerW`, the host falls back to parenting under
`Progman` and inserting immediately behind the icon layer specifically — not
at `HWND_BOTTOM`, which would sink the window beneath Progman's own
background-paint child and hide it.

If `explorer.exe` restarts, a watchdog re-embeds automatically.

## Limitations

- **Windows only.** The entire approach is Win32-specific.
- **Precision touchpad scrolling needs interact mode** (Ctrl+Alt+W); see above.
- **Interact mode needs the fallback desktop layout.** On builds that spawn a
  dedicated sibling `WorkerW`, the wallpaper is not a sibling of the icon
  layer, so the Z-order swap cannot work. The tray item disables itself.
- **It is a real browser.** A heavy WebGL page will use GPU and CPU
  continuously. That is the cost of live rendering rather than a static image.
- Keyboard focus in interact mode is best-effort; the desktop is an unusual
  place to host a focused window.

## Build from source

```
git clone https://github.com/Subha-jit007/url-wallpaper
cd url-wallpaper/src/UrlWallpaper
dotnet publish -c Release
```

Output lands in `bin/Release/net9.0-windows10.0.19041.0/win-x64/publish/`.
Requires the .NET 9 SDK.

## License

MIT
