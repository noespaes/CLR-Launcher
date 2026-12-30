using System.IO;
using System.IO.Compression;
using System.Windows;
using System.Text.Json;

namespace CLR.Launcher.Branding;

/// <summary>
/// Installs and enables a cosmetic resource pack that replaces the Minecraft
/// title-screen panorama and logo with CLR Launcher branding. Works on vanilla
/// and all mod loaders without modifying the game jar.
/// </summary>
public static class ClrBrandPack
{
    public const string PackFileName = "CLR-Launcher-Brand.zip";
    private const string PackId = "file/" + PackFileName;

    public static bool EnsureInstalled(string gameDir, string? versionId)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(gameDir)) return false;
            Directory.CreateDirectory(gameDir);
            int format = DetectPackFormat(gameDir, versionId);
            string packPath = Path.Combine(gameDir, "resourcepacks", PackFileName);
            Directory.CreateDirectory(Path.GetDirectoryName(packPath)!);

            string meta = "{\"pack\":{\"pack_format\":" + format +
                          ",\"min_format\":" + format + ",\"max_format\":" + format +
                          ",\"description\":\"CLR Launcher · логотип и панорама avok4do studio\"}}";
            // Always rebuild so embedded branding updates reach existing installations.
            {
                using var zip = new ZipArchive(new FileStream(packPath, FileMode.Create, FileAccess.Write), ZipArchiveMode.Create);
                WriteString(zip, "pack.mcmeta", meta);
                for (int i = 0; i < 6; i++)
                    WriteImage(zip, $"Assets/Brand/panorama_{i}.png",
                        $"assets/minecraft/textures/gui/title/background/panorama_{i}.png");
                WriteImage(zip, "Assets/Brand/minecraft.png", "assets/minecraft/textures/gui/title/minecraft.png");
                WriteImage(zip, "Assets/Brand/edition.png", "assets/minecraft/textures/gui/title/edition.png");
            }

            return EnableInOptions(gameDir);
        }
        catch
        {
            return false;
        }
    }

    private static void WriteImage(ZipArchive zip, string resourceName, string entryPath)
    {
        var uri = new Uri("pack://application:,,,/" + resourceName, UriKind.Absolute);
        var info = Application.GetResourceStream(uri);
        if (info == null) return;
        var entry = zip.CreateEntry(entryPath, CompressionLevel.Optimal);
        using var dst = entry.Open();
        info.Stream.CopyTo(dst);
    }

    private static void WriteString(ZipArchive zip, string entryPath, string text)
    {
        var entry = zip.CreateEntry(entryPath, CompressionLevel.Optimal);
        using var w = new StreamWriter(entry.Open());
        w.Write(text);
    }

    private static int DetectPackFormat(string gameDir, string? versionId)
    {
        try
        {
            var candidates = new List<string>();
            if (!string.IsNullOrWhiteSpace(versionId))
                candidates.Add(Path.Combine(gameDir, "versions", versionId, versionId + ".jar"));
            string versionsDir = Path.Combine(gameDir, "versions");
            if (Directory.Exists(versionsDir))
            {
                foreach (var dir in Directory.GetDirectories(versionsDir))
                    foreach (var jar in Directory.GetFiles(dir, "*.jar"))
                        if (!candidates.Contains(jar)) candidates.Add(jar);
            }
            foreach (var jar in candidates)
            {
                if (!File.Exists(jar)) continue;
                using var zip = ZipFile.OpenRead(jar);
                var entry = zip.GetEntry("version.json");
                if (entry == null) continue;
                using var r = new StreamReader(entry.Open());
                using var doc = JsonDocument.Parse(r.ReadToEnd());
                if (doc.RootElement.TryGetProperty("pack_version", out var pv) &&
                    pv.TryGetProperty("resource_major", out var rm) && rm.TryGetInt32(out int fmt))
                    return fmt;
            }
        }
        catch { }
        return 75;
    }

    private static bool EnableInOptions(string gameDir)
    {
        string path = Path.Combine(gameDir, "options.txt");
        var lines = File.Exists(path)
            ? File.ReadAllLines(path).ToList()
            : new List<string>();
        int idx = lines.FindIndex(l => l.StartsWith("resourcePacks:", StringComparison.OrdinalIgnoreCase));
        string current = idx >= 0 ? lines[idx]["resourcePacks:".Length..].Trim() : "[]";
        List<string> list;
        try
        {
            list = JsonSerializer.Deserialize<List<string>>(current) ?? new List<string>();
        }
        catch { list = new List<string>(); }
        if (!list.Contains("vanilla")) list.Insert(0, "vanilla");
        if (!list.Contains(PackId)) list.Add(PackId);
        string line = "resourcePacks:" + JsonSerializer.Serialize(list);
        if (idx >= 0) lines[idx] = line; else lines.Add(line);
        File.WriteAllLines(path, lines, new System.Text.UTF8Encoding(false));
        return true;
    }
}
