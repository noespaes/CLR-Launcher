using System.IO;
using System.Windows;

namespace CLR.Launcher.Visuals;

/// <summary>
/// Installs the client-side cosmetic CLR Visuals Fabric mod (TargetHUD, NameTags,
/// ArmorHUD, HitMarker) into the shared game directory for Minecraft 26.3+.
/// </summary>
public static class ClrVisualsModPack
{
    public const string ModFileName = "clr-visuals-1.0.4.jar";
    private const string LogicalPath = "pack://application:,,,/Assets/Mods/clr-visuals-1.0.4.jar";

    public static void EnsureInstalled(string gameDirectory, string versionId)
    {
        // The Java mod targets the 26.x client rendering API (Mojang mappings).
        if (!versionId.Contains("26.3") && !versionId.Contains("26.4")) return;
        try
        {
            var modsDir = Path.Combine(gameDirectory, "mods");
            Directory.CreateDirectory(modsDir);
            var target = Path.Combine(modsDir, ModFileName);
            using var stream = Application.GetResourceStream(new Uri(LogicalPath, UriKind.Absolute))?.Stream;
            if (stream == null) return;
            using var ms = new MemoryStream();
            stream.CopyTo(ms);
            byte[] data = ms.ToArray();
            if (data.Length < 1000) return;
            if (!File.Exists(target) || new FileInfo(target).Length != data.Length)
                File.WriteAllBytes(target, data);
        }
        catch { }
    }
}
