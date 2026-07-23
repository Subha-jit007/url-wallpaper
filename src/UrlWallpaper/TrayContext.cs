namespace UrlWallpaper;

public sealed class TrayContext : ApplicationContext
{
    private readonly NotifyIcon _trayIcon;
    private readonly Config _config;
    private readonly System.Windows.Forms.Timer _watchdog;
    private readonly InputForwarder _inputForwarder;
    private readonly HotkeyWindow _hotkeyWindow;
    private WallpaperForm? _wallpaperForm;

    public TrayContext(Config config)
    {
        _config = config;

        _trayIcon = new NotifyIcon
        {
            Icon = LoadTrayIcon(),
            Visible = true,
            Text = "url-wallpaper",
        };
        RebuildMenu();

        EmbedWallpaper();

        _inputForwarder = new InputForwarder(
            isDesktopReady: () => _wallpaperForm?.IsReadyForInput ?? false,
            onWheelOverDesktop: delta => _wallpaperForm?.ScrollBy(delta));
        _inputForwarder.Install();

        // Ctrl+Alt+W toggles interact mode. Needed because precision
        // touchpads never emit the legacy wheel messages the hook above
        // relies on, so pointer-device users need a real input path.
        _hotkeyWindow = new HotkeyWindow();
        _hotkeyWindow.Pressed += ToggleInteractive;
        _hotkeyWindow.Register(Native.MOD_CONTROL | Native.MOD_ALT, (uint)Keys.W);

        // explorer.exe can crash or be restarted by the user, which
        // destroys the WorkerW/Progman host our window lives inside.
        // Poll cheaply and re-embed if that ever happens.
        _watchdog = new System.Windows.Forms.Timer { Interval = 5000 };
        _watchdog.Tick += (_, _) => CheckHealth();
        _watchdog.Start();
    }

    private void ToggleInteractive()
    {
        if (_wallpaperForm is null) return;

        if (!_wallpaperForm.SupportsInteractiveMode)
        {
            _trayIcon.ShowBalloonTip(4000, "url-wallpaper",
                "Interact mode isn't available on this Windows desktop layout.", ToolTipIcon.Info);
            return;
        }

        var turningOn = !_wallpaperForm.IsInteractive;
        _wallpaperForm.SetInteractive(turningOn);
        RebuildMenu();

        _trayIcon.ShowBalloonTip(2000, "url-wallpaper",
            turningOn
                ? "Interact mode ON - the page is above your icons. Ctrl+Alt+W to exit."
                : "Interact mode OFF - back behind your icons.",
            ToolTipIcon.Info);
    }

    private void EmbedWallpaper()
    {
        var host = Native.FindWorkerW();
        if (host is null)
        {
            _trayIcon.ShowBalloonTip(4000, "url-wallpaper",
                "Could not locate the desktop icon layer. Will keep retrying.", ToolTipIcon.Warning);
            return;
        }

        _wallpaperForm?.Dispose();
        _wallpaperForm = new WallpaperForm(host.Value, _config.Url);
        _wallpaperForm.Show();
    }

    private void CheckHealth()
    {
        if (_wallpaperForm is null || _wallpaperForm.IsDisposed || !Native.IsWindow(_wallpaperForm.Handle))
        {
            EmbedWallpaper();
        }
    }

    private void RebuildMenu()
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add($"Current: {_config.Url}", null, null).Enabled = false;
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Change wallpaper URL...", null, OnChangeUrl);
        menu.Items.Add("Reload", null, (_, _) => _wallpaperForm?.Reload());
        menu.Items.Add("Re-attach to desktop", null, (_, _) => EmbedWallpaper());
        menu.Items.Add(new ToolStripSeparator());

        var interactItem = new ToolStripMenuItem("Interact mode\tCtrl+Alt+W", null, (_, _) => ToggleInteractive())
        {
            Checked = _wallpaperForm?.IsInteractive ?? false,
            Enabled = _wallpaperForm?.SupportsInteractiveMode ?? false,
        };
        menu.Items.Add(interactItem);
        menu.Items.Add(new ToolStripSeparator());

        var startupItem = new ToolStripMenuItem("Start with Windows")
        {
            CheckOnClick = true,
            Checked = Startup.IsEnabled(),
        };
        startupItem.CheckedChanged += (_, _) =>
        {
            Startup.SetEnabled(startupItem.Checked);
            _config.StartWithWindows = startupItem.Checked;
            _config.Save();
        };
        menu.Items.Add(startupItem);

        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Quit", null, (_, _) =>
        {
            _watchdog.Stop();
            _inputForwarder.Dispose();
            _hotkeyWindow.Dispose();
            _trayIcon.Visible = false;
            Application.Exit();
        });

        _trayIcon.ContextMenuStrip = menu;
    }

    private void OnChangeUrl(object? sender, EventArgs e)
    {
        using var prompt = new UrlPromptForm(_config.Url);
        if (prompt.ShowDialog() == DialogResult.OK && !string.IsNullOrWhiteSpace(prompt.ResultUrl))
        {
            _config.Url = prompt.ResultUrl;
            _config.Save();
            _wallpaperForm?.NavigateTo(_config.Url);
            RebuildMenu();
        }
    }

    private static Icon LoadTrayIcon()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "tray.ico");
        return File.Exists(path) ? new Icon(path) : SystemIcons.Application;
    }
}
