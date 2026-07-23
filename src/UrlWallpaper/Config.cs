using System.Text.Json;

namespace UrlWallpaper;

public sealed class Config
{
    public string Url { get; set; } = "https://subhajitmahata.vercel.app";
    public int ReloadMinutes { get; set; } = 0;
    public bool StartWithWindows { get; set; } = true;

    private static string ConfigPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "url-wallpaper", "config.json");

    public static Config Load()
    {
        try
        {
            var json = File.ReadAllText(ConfigPath);
            return JsonSerializer.Deserialize<Config>(json) ?? new Config();
        }
        catch
        {
            return new Config();
        }
    }

    public void Save()
    {
        var dir = Path.GetDirectoryName(ConfigPath)!;
        Directory.CreateDirectory(dir);
        var json = JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(ConfigPath, json);
    }
}
