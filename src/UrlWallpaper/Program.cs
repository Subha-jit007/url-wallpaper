namespace UrlWallpaper;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        // Single-instance guard: running the tool twice would fight over
        // the same WorkerW slot and produce two flickering overlays.
        using var singleInstanceMutex = new Mutex(initiallyOwned: true, "Global\\UrlWallpaper.SingleInstance", out var isNew);
        if (!isNew)
        {
            MessageBox.Show("url-wallpaper is already running. Use the tray icon to change its URL.",
                "url-wallpaper", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return;
        }

        ApplicationConfiguration.Initialize();

        Log.Enabled = args.Any(a => a.Equals("--debug", StringComparison.OrdinalIgnoreCase))
            || Environment.GetEnvironmentVariable("URLWALLPAPER_DEBUG") == "1";

        var config = Config.Load();

        var urlArg = args.FirstOrDefault(a => a.StartsWith("--url=", StringComparison.OrdinalIgnoreCase));
        if (urlArg is not null)
        {
            config.Url = urlArg["--url=".Length..];
        }
        else if (args.FirstOrDefault(a => !a.StartsWith('-')) is { } positional)
        {
            // `url-wallpaper.exe https://example.com` shorthand, which must
            // still work when combined with flags like --debug.
            config.Url = positional;
        }
        config.Save();

        if (config.StartWithWindows && !Startup.IsEnabled())
        {
            Startup.SetEnabled(true);
        }

        Application.Run(new TrayContext(config));
    }
}
