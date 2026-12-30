using System.IO;
using System.Text.Json;
using CLR.Launcher.Models;

namespace CLR.Launcher.Services;

public static class AppPaths
{
    public static string LauncherDir
    {
        get
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CLRLauncher");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    public static string SettingsPath => Path.Combine(LauncherDir, "settings.json");

    public static string DefaultGameDir => Path.Combine(LauncherDir, "minecraft");

    public static string VersionsDir(string gameDir) => Path.Combine(gameDir, "versions");
    public static string LibrariesDir(string gameDir) => Path.Combine(gameDir, "libraries");
    public static string AssetsDir(string gameDir) => Path.Combine(gameDir, "assets");
    public static string NativesDir(string gameDir, string versionId) => Path.Combine(gameDir, "natives", versionId);
}

public class SettingsService
{
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };

    public LauncherSettings Load()
    {
        try
        {
            if (File.Exists(AppPaths.SettingsPath))
            {
                var json = File.ReadAllText(AppPaths.SettingsPath);
                return JsonSerializer.Deserialize<LauncherSettings>(json, JsonOpts) ?? new LauncherSettings();
            }
        }
        catch { }
        return new LauncherSettings();
    }

    public void Save(LauncherSettings settings)
    {
        Directory.CreateDirectory(AppPaths.LauncherDir);
        var json = JsonSerializer.Serialize(settings, JsonOpts);
        File.WriteAllText(AppPaths.SettingsPath, json);
    }
}
