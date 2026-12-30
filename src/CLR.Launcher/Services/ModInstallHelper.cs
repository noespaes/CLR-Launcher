using System.IO;
using System.IO.Compression;
using CLR.Launcher.Models;

namespace CLR.Launcher.Services;

/// <summary>
/// Single source of truth for strict Modrinth compatibility checks:
/// exact Minecraft version + loader + release channel + jar content validation.
/// </summary>
public static class ModInstallHelper
{
    public static string LoaderName(LoaderKind kind) => kind switch
    {
        LoaderKind.Fabric => "fabric",
        LoaderKind.Forge => "forge",
        LoaderKind.NeoForge => "neoforge",
        _ => ""
    };

    public static ModrinthFile? PrimaryFile(ModrinthVersion version)
        => version.Files.FirstOrDefault(f => f.Primary) ?? version.Files.FirstOrDefault();

    public static bool VersionMatches(ModrinthVersion version, string gameVersion, LoaderKind loader)
    {
        if (!string.Equals(version.VersionType, "release", StringComparison.OrdinalIgnoreCase))
            return false;
        if (!string.IsNullOrWhiteSpace(gameVersion) &&
            !version.GameVersions.Any(g => g.Equals(gameVersion, StringComparison.OrdinalIgnoreCase)))
            return false;
        var l = LoaderName(loader);
        if (!string.IsNullOrWhiteSpace(l) &&
            !version.Loaders.Any(x => x.Equals(l, StringComparison.OrdinalIgnoreCase)))
            return false;
        var file = PrimaryFile(version);
        if (file == null || !file.Filename.EndsWith(".jar", StringComparison.OrdinalIgnoreCase))
            return false;
        return ModrinthService.FileMatchesGameVersion(file.Filename, gameVersion);
    }

    public static ModrinthVersion? PickVersion(IEnumerable<ModrinthVersion> versions, string gameVersion, LoaderKind loader)
        => versions.FirstOrDefault(v => VersionMatches(v, gameVersion, loader));

    public static bool ValidateModJar(string path, LoaderKind loader)
    {
        try
        {
            if (!File.Exists(path)) return false;
            using var zip = ZipFile.OpenRead(path);
            if (loader == LoaderKind.Fabric)
                return zip.Entries.Any(e => e.FullName.Equals("fabric.mod.json", StringComparison.OrdinalIgnoreCase));
            return zip.Entries.Any(e =>
                e.FullName.StartsWith("META-INF/mods.toml", StringComparison.OrdinalIgnoreCase) ||
                e.FullName.Equals("mcmod.info", StringComparison.OrdinalIgnoreCase) ||
                e.FullName.Equals("META-INF/mcmod.info", StringComparison.OrdinalIgnoreCase));
        }
        catch { return false; }
    }

    public static bool ValidateShaderZip(string path)
    {
        try
        {
            if (!File.Exists(path)) return false;
            using var zip = ZipFile.OpenRead(path);
            return zip.Entries.Any(e => e.FullName.StartsWith("shaders/", StringComparison.OrdinalIgnoreCase));
        }
        catch { return false; }
    }
}
