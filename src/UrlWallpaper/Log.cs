namespace UrlWallpaper;

internal static class Log
{
    private static readonly string Path_ = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "url-wallpaper", "debug.log");

    /// <summary>
    /// Off unless explicitly requested. The mouse hook can fire hundreds of
    /// times a second, and a shipped build must not touch disk on every one.
    /// </summary>
    public static bool Enabled { get; set; }

    public static void Write(string message)
    {
        if (!Enabled) return;
        try
        {
            var dir = System.IO.Path.GetDirectoryName(Path_)!;
            Directory.CreateDirectory(dir);
            File.AppendAllText(Path_, $"[{DateTime.Now:HH:mm:ss.fff}] {message}{Environment.NewLine}");
        }
        catch
        {
            // logging must never be the thing that crashes the app
        }
    }
}
