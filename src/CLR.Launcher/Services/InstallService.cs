using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using CLR.Launcher.Models;

namespace CLR.Launcher.Services;

public class InstallProgress
{
    public string Stage { get; set; } = "";
    public int Current { get; set; }
    public int Total { get; set; }
    public string? CurrentFile { get; set; }
}

public class ResolvedVersion
{
    public VersionDetails Details { get; set; } = new();
    public string JarId { get; set; } = "";
}

public class InstallService
{
    private readonly VersionService _versions;

    public InstallService(VersionService versions) => _versions = versions;

    public async Task<ResolvedVersion> EnsureVersionInstalledAsync(
        string gameDir,
        MinecraftVersionInfo versionInfo,
        IProgress<InstallProgress>? progress = null,
        CancellationToken ct = default)
    {
        var versionDir = Path.Combine(AppPaths.VersionsDir(gameDir), versionInfo.Id);
        Directory.CreateDirectory(versionDir);
        var versionJsonPath = Path.Combine(versionDir, versionInfo.Id + ".json");

        if (!File.Exists(versionJsonPath))
        {
            var url = versionInfo.Url;
            if (string.IsNullOrWhiteSpace(url))
            {
                var manifest = await _versions.GetManifestAsync(ct);
                url = manifest.Versions.FirstOrDefault(v => v.Id == versionInfo.Id)?.Url;
            }
            if (string.IsNullOrWhiteSpace(url))
                throw new InvalidOperationException($"Локальная версия '{versionInfo.Id}' не найдена. Установите её через меню загрузчиков.");
            status(progress, "Загрузка описания версии", 0, 1, versionInfo.Id);
            var fetched = await _versions.GetVersionDetailsAsync(url, ct);
            var raw = JsonSerializer.Serialize(fetched, new JsonSerializerOptions { WriteIndented = true });
            await File.WriteAllTextAsync(versionJsonPath, raw, ct);
        }

        // Fabric/Forge/NeoForge profiles use "inheritsFrom" to point at the vanilla version.
        // Without the parent JSON the client jar, libraries and asset index are missing, so Minecraft
        // dies instantly with "missing client jar" / "--assetIndex legacy".
        await EnsureParentChainAsync(gameDir, versionInfo.Id, progress, ct);

        var resolved = await ResolveVersionAsync(gameDir, versionInfo.Id, ct);
        var details = resolved.Details;

        // Client jar (skip if child has its own patched jar)
        var clientPath = Path.Combine(AppPaths.VersionsDir(gameDir), resolved.JarId, resolved.JarId + ".jar");
        if (!File.Exists(clientPath) && details.Downloads?.Client != null)
        {
            status(progress, "Проверка клиента", 0, 1, resolved.JarId + ".jar");
            await VersionService.DownloadFileAsync(details.Downloads.Client.Url, clientPath, details.Downloads.Client.Sha1, null, ct);
        }
        status(progress, "Клиент готов", 1, 1, resolved.JarId + ".jar");

        // Libraries
        var libs = details.Libraries ?? new List<LibraryItem>();
        var neededLibs = libs.Where(IsLibraryAllowed).Where(l => GetArtifactDownload(l) != null).ToList();
        int libTotal = neededLibs.Count;
        int libDone = 0;
        status(progress, "Загрузка библиотек", libDone, libTotal);
        var libDir = AppPaths.LibrariesDir(gameDir);

        foreach (var lib in neededLibs)
        {
            ct.ThrowIfCancellationRequested();
            libDone++;
            status(progress, "Загрузка библиотек", libDone, libTotal, lib.Name);

            var info = GetArtifactDownload(lib)!;
            await VersionService.DownloadFileAsync(info.Url, Path.Combine(libDir, info.Path), info.Sha1, null, ct);

            var nativeKey = GetNativeClassifierKey(lib);
            if (nativeKey != null && lib.Downloads?.Classifiers != null &&
                lib.Downloads.Classifiers.TryGetValue(nativeKey, out var nativeFile))
            {
                var nativePath = Path.Combine(libDir, MavenNameToPath(lib.Name + "-" + nativeKey));
                await VersionService.DownloadFileAsync(nativeFile.Url, nativePath, nativeFile.Sha1, null, ct);
                ExtractNatives(nativePath, AppPaths.NativesDir(gameDir, resolved.JarId), lib.Extract);
            }
            else if (nativeKey != null && !string.IsNullOrWhiteSpace(lib.Url) && lib.Natives != null)
            {
                // custom maven native artifact (rare)
                var nativePath = Path.Combine(libDir, MavenNameToPath(lib.Name + "-" + nativeKey));
                var nativeUrl = lib.Url.TrimEnd('/') + "/" + MavenNameToPath(lib.Name + "-" + nativeKey).Replace('\\', '/');
                if (!File.Exists(nativePath))
                {
                    try { await VersionService.DownloadFileAsync(nativeUrl, nativePath, lib.Sha1, null, ct); }
                    catch { /* optional native */ }
                }
                if (File.Exists(nativePath))
                    ExtractNatives(nativePath, AppPaths.NativesDir(gameDir, resolved.JarId), lib.Extract);
            }
        }

        // Assets (from resolved merged assetIndex)
        if (details.AssetIndex != null)
        {
            status(progress, "Загрузка индекса ассетов", 0, 1, details.AssetIndex.Id);
            var indexesDir = Path.Combine(AppPaths.AssetsDir(gameDir), "indexes");
            Directory.CreateDirectory(indexesDir);
            var indexPath = Path.Combine(indexesDir, details.AssetIndex.Id + ".json");
            await VersionService.DownloadFileAsync(details.AssetIndex.Url, indexPath, details.AssetIndex.Sha1, null, ct);

            var indexJson = await File.ReadAllTextAsync(indexPath, ct);
            var indexData = JsonSerializer.Deserialize<AssetIndexData>(indexJson, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
                            ?? new AssetIndexData();

            var objects = indexData.Objects.Values.ToList();
            int aTotal = objects.Count;
            status(progress, "Загрузка ассетов", 0, aTotal);
            var objectsDir = Path.Combine(AppPaths.AssetsDir(gameDir), "objects");

            using var sem = new SemaphoreSlim(8);
            int doneCount = 0;
            var tasks = objects.Select(async obj =>
            {
                await sem.WaitAsync(ct);
                try
                {
                    var prefix = obj.Hash.Substring(0, 2);
                    var dest = Path.Combine(objectsDir, prefix, obj.Hash);
                    var url = $"https://resources.download.minecraft.net/{prefix}/{obj.Hash}";
                    if (!File.Exists(dest))
                        await VersionService.DownloadFileAsync(url, dest, obj.Hash, null, ct);
                    var d = Interlocked.Increment(ref doneCount);
                    if (d % 50 == 0 || d == aTotal)
                        status(progress, "Загрузка ассетов", d, aTotal);
                }
                finally { sem.Release(); }
            }).ToList();
            await Task.WhenAll(tasks);
            status(progress, "Ассеты готовы", aTotal, aTotal);
        }

        status(progress, "Готово", 1, 1);
        return resolved;
    }

    private async Task EnsureParentChainAsync(
        string gameDir,
        string rootId,
        IProgress<InstallProgress>? progress,
        CancellationToken ct)
    {
        var versionsDir = AppPaths.VersionsDir(gameDir);
        VersionManifest? manifest = null;
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { rootId };
        string current = rootId;

        while (!string.IsNullOrWhiteSpace(current))
        {
            var jsonPath = Path.Combine(versionsDir, current, current + ".json");
            string? inherits = null;
            if (File.Exists(jsonPath))
            {
                using var doc = JsonDocument.Parse(await File.ReadAllTextAsync(jsonPath, ct));
                if (doc.RootElement.TryGetProperty("inheritsFrom", out var inh) && inh.ValueKind == JsonValueKind.String)
                    inherits = inh.GetString();
            }
            else
            {
                manifest ??= await _versions.GetManifestAsync(ct);
                var info = manifest.Versions.FirstOrDefault(v => string.Equals(v.Id, current, StringComparison.OrdinalIgnoreCase));
                if (info == null || string.IsNullOrWhiteSpace(info.Url)) break;
                status(progress, "Загрузка базовой версии", 0, 1, current);
                var details = await _versions.GetVersionDetailsAsync(info.Url, ct);
                Directory.CreateDirectory(Path.GetDirectoryName(jsonPath)!);
                var raw = JsonSerializer.Serialize(details, new JsonSerializerOptions { WriteIndented = true });
                await File.WriteAllTextAsync(jsonPath, raw, ct);
                inherits = details.InheritsFrom;
            }

            if (string.IsNullOrWhiteSpace(inherits) || !visited.Add(inherits)) break;
            current = inherits;
        }
    }

    public async Task<ResolvedVersion> ResolveVersionAsync(string gameDir, string versionId, CancellationToken ct = default)
    {
        var chain = new List<VersionDetails>();
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        string current = versionId;
        while (!string.IsNullOrWhiteSpace(current) && visited.Add(current))
        {
            var path = Path.Combine(AppPaths.VersionsDir(gameDir), current, current + ".json");
            if (!File.Exists(path)) break;
            var text = await File.ReadAllTextAsync(path, ct);
            var d = JsonSerializer.Deserialize<VersionDetails>(text, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            if (d == null) break;
            chain.Add(d);
            current = d.InheritsFrom ?? "";
        }
        if (chain.Count == 0)
            throw new InvalidOperationException($"Версия '{versionId}' не найдена в {AppPaths.VersionsDir(gameDir)}.");

        // chain[0] is child (most specific), last is base vanilla
        var merged = new VersionDetails
        {
            Id = versionId,
            MainClass = chain.Select(c => c.MainClass).FirstOrDefault(m => !string.IsNullOrWhiteSpace(m)) ?? "",
            MinecraftArguments = chain.Select(c => c.MinecraftArguments).FirstOrDefault(m => !string.IsNullOrWhiteSpace(m)),
            AssetIndex = chain.Select(c => c.AssetIndex).FirstOrDefault(a => a != null),
            Assets = chain.Select(c => c.Assets).FirstOrDefault(a => !string.IsNullOrWhiteSpace(a)),
            Downloads = chain.Select(c => c.Downloads).FirstOrDefault(d => d?.Client != null),
            Type = chain.Last().Type ?? "release",
            Libraries = new List<LibraryItem>()
        };

        // Library order: base first, child overrides/adds (dedup by name+url)
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = chain.Count - 1; i >= 0; i--)
        {
            foreach (var lib in chain[i].Libraries ?? new List<LibraryItem>())
            {
                var key = $"{lib.Name}|{lib.Url ?? ""}";
                if (seen.Add(key)) merged.Libraries.Add(lib);
            }
        }

        // Arguments: merge jvm (base + child), game (base + child)
        var jvm = new List<JsonNode>();
        var game = new List<JsonNode>();
        for (int i = chain.Count - 1; i >= 0; i--)
        {
            if (chain[i].Arguments?.Jvm != null) jvm.AddRange(chain[i].Arguments!.Jvm);
            if (chain[i].Arguments?.Game != null) game.AddRange(chain[i].Arguments!.Game);
        }
        if (jvm.Count > 0 || game.Count > 0)
            merged.Arguments = new ArgumentsBlock { Jvm = jvm, Game = game };

        // Jar id: child's own jar if patched exists, else base chain's jar
        string jarId = versionId;
        for (int i = 0; i < chain.Count; i++)
        {
            var candidate = string.IsNullOrWhiteSpace(chain[i].Jar) ? chain[i].Id : chain[i].Jar!;
            if (File.Exists(Path.Combine(AppPaths.VersionsDir(gameDir), candidate, candidate + ".jar")))
            {
                jarId = candidate;
                break;
            }
        }
        if (string.IsNullOrWhiteSpace(jarId)) jarId = versionId;

        return new ResolvedVersion { Details = merged, JarId = jarId };
    }

    private static void status(IProgress<InstallProgress>? progress, string stage, int current, int total, string? file = null)
        => progress?.Report(new InstallProgress { Stage = stage, Current = current, Total = total, CurrentFile = file });

    public record LibraryFileInfo(string Url, string Path, string? Sha1);

    public static LibraryFileInfo? GetArtifactDownload(LibraryItem lib)
    {
        if (lib.Downloads?.Artifact != null)
        {
            var art = lib.Downloads.Artifact;
            return new LibraryFileInfo(art.Url, MavenNameToPath(lib.Name), art.Sha1);
        }
        if (!string.IsNullOrWhiteSpace(lib.Url))
        {
            var rel = MavenNameToPath(lib.Name);
            var url = lib.Url.TrimEnd('/') + "/" + rel.Replace('\\', '/');
            return new LibraryFileInfo(url, rel, lib.Sha1);
        }
        return null;
    }

    public static bool IsLibraryAllowed(LibraryItem lib)
    {
        if (lib.Rules == null || lib.Rules.Count == 0) return true;
        bool? allowed = null;
        foreach (var rule in lib.Rules)
        {
            if (!RuleMatchesOs(rule.Os)) continue;
            allowed = rule.Action.Equals("allow", StringComparison.OrdinalIgnoreCase);
        }
        if (allowed.HasValue) return allowed.Value;
        bool hasAllow = lib.Rules.Any(r => r.Action.Equals("allow", StringComparison.OrdinalIgnoreCase));
        bool hasDisallow = lib.Rules.Any(r => r.Action.Equals("disallow", StringComparison.OrdinalIgnoreCase));
        if (hasAllow && lib.Rules.Any(r => r.Os == null && r.Action == "allow")) return true;
        if (hasAllow) return false;
        return !hasDisallow;
    }

    private static bool RuleMatchesOs(RuleOs? os)
    {
        if (os == null) return true;
        if (!string.IsNullOrEmpty(os.Name))
        {
            var current = GetOsName();
            if (!string.Equals(os.Name, current, StringComparison.OrdinalIgnoreCase)) return false;
        }
        if (!string.IsNullOrEmpty(os.Arch))
        {
            var arch = RuntimeInformation.OSArchitecture == Architecture.X64 ? "x64"
                : RuntimeInformation.OSArchitecture == Architecture.X86 ? "x86"
                : RuntimeInformation.OSArchitecture == Architecture.Arm64 ? "arm64" : "x64";
            if (os.Arch == "x86" && arch != "x86") return false;
            if (os.Arch == "x64" && arch != "x64") return false;
        }
        return true;
    }

    private static string GetOsName()
    {
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) return "windows";
        if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux)) return "linux";
        if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX)) return "osx";
        return "windows";
    }

    public static string? GetNativeClassifierKey(LibraryItem lib)
    {
        if (lib.Natives == null) return null;
        var os = GetOsName();
        if (!lib.Natives.TryGetValue(os, out var key)) return null;
        var arch = RuntimeInformation.OSArchitecture == Architecture.X64 ? "64" : "32";
        return key.Replace("${arch}", arch);
    }

    public static string MavenNameToPath(string name)
    {
        var parts = name.Split(':');
        if (parts.Length < 3) return name.Replace(':', '/');
        var group = parts[0].Replace('.', Path.DirectorySeparatorChar);
        var artifact = parts[1];
        var version = parts[2];
        string file = parts.Length >= 4 ? $"{artifact}-{version}-{parts[3]}.jar" : $"{artifact}-{version}.jar";
        return Path.Combine(group, artifact, version, file);
    }

    private static void ExtractNatives(string jarPath, string nativesDir, LibraryExtract? extract)
    {
        Directory.CreateDirectory(nativesDir);
        try
        {
            using var zip = ZipFile.OpenRead(jarPath);
            foreach (var entry in zip.Entries)
            {
                if (string.IsNullOrEmpty(entry.Name)) continue;
                if (extract?.Exclude != null && extract.Exclude.Any(ex => entry.FullName.StartsWith(ex, StringComparison.OrdinalIgnoreCase)))
                    continue;
                var ext = Path.GetExtension(entry.Name).ToLowerInvariant();
                if (ext is not ".dll" and not ".so" and not ".dylib") continue;
                entry.ExtractToFile(Path.Combine(nativesDir, entry.Name), overwrite: true);
            }
        }
        catch { }
    }

    public static string BuildClasspath(ResolvedVersion resolved, string gameDir)
    {
        var libDir = AppPaths.LibrariesDir(gameDir);
        var entries = new List<string>();
        foreach (var lib in resolved.Details.Libraries ?? new List<LibraryItem>())
        {
            if (!IsLibraryAllowed(lib)) continue;
            var info = GetArtifactDownload(lib);
            if (info == null) continue;
            var path = Path.Combine(libDir, info.Path);
            if (File.Exists(path)) entries.Add(path);
        }
        var clientJar = Path.Combine(AppPaths.VersionsDir(gameDir), resolved.JarId, resolved.JarId + ".jar");
        entries.Add(clientJar);
        return string.Join(Path.PathSeparator, entries.Distinct(StringComparer.OrdinalIgnoreCase));
    }
}
