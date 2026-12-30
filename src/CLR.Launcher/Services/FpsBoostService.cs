using System.IO;
using CLR.Launcher.Models;

namespace CLR.Launcher.Services;

public class FpsModSpec
{
    public string Query { get; set; } = "";
    public string TitleContains { get; set; } = "";
    public bool Optional { get; set; }
    public string Label { get; set; } = "";
}

public class FpsBoostResult
{
    public List<string> Installed { get; } = new();
    public List<string> Skipped { get; } = new();
    public List<string> Failed { get; } = new();
    public bool JvmFlagsApplied { get; set; }
}

/// <summary>
/// Installs curated performance mods from Modrinth (no API keys),
/// with strict version/loader compatibility and dependency closure.
/// </summary>
public class FpsBoostService
{
    public static readonly string[] FpsJvmFlags =
    {
        "-XX:+UseG1GC",
        "-XX:+ParallelRefProcEnabled",
        "-XX:MaxGCPauseMillis=200",
        "-XX:+UnlockExperimentalVMOptions",
        "-XX:+DisableExplicitGC",
        "-XX:+AlwaysPreTouch"
    };

    private static readonly List<FpsModSpec> FabricSpecs = new()
    {
        new() { Query = "Sodium", TitleContains = "Sodium", Label = "Sodium — рендеринг" },
        new() { Query = "Lithium", TitleContains = "Lithium", Label = "Lithium — физика и AI" },
        new() { Query = "Entity Culling", TitleContains = "Entity Culling", Label = "Entity Culling — скрытие сущностей" },
        new() { Query = "FerriteCore", TitleContains = "FerriteCore", Label = "FerriteCore — память" },
        new() { Query = "ModernFix", TitleContains = "ModernFix", Label = "ModernFix — загрузка и оптимизации" },
        new() { Query = "Iris Shaders", TitleContains = "Iris", Label = "Iris — шейдеры", Optional = true },
    };

    private static readonly List<FpsModSpec> ForgeSpecs = new()
    {
        new() { Query = "Embeddium", TitleContains = "Embeddium", Label = "Embeddium — рендеринг" },
        new() { Query = "Entity Culling", TitleContains = "Entity Culling", Label = "Entity Culling — скрытие сущностей" },
        new() { Query = "FerriteCore", TitleContains = "FerriteCore", Label = "FerriteCore — память" },
        new() { Query = "ModernFix", TitleContains = "ModernFix", Label = "ModernFix — загрузка и оптимизации" },
        new() { Query = "Oculus", TitleContains = "Oculus", Label = "Oculus — шейдеры", Optional = true },
    };

    private readonly ModrinthService _modrinth = new();

    public async Task<FpsBoostResult> ApplyAsync(
        string gameVersion,
        LoaderKind loader,
        string modsDir,
        IProgress<string>? status = null,
        CancellationToken ct = default,
        HashSet<string>? seenProjects = null,
        HashSet<string>? seenFiles = null)
    {
        var result = new FpsBoostResult();
        Directory.CreateDirectory(modsDir);
        if (loader == LoaderKind.None)
            throw new InvalidOperationException("Для буста ФПС выберите Fabric, Forge или NeoForge.");

        seenProjects ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        seenFiles ??= new HashSet<string>(Directory.GetFiles(modsDir, "*.jar").Select(Path.GetFileName).OfType<string>(), StringComparer.OrdinalIgnoreCase);

        if (loader == LoaderKind.Fabric)
        {
            try { await TryInstallProjectAsync("P7dR8mSH", gameVersion, loader, modsDir, seenProjects, seenFiles, result, status, ct); }
            catch (Exception ex) { result.Failed.Add("Fabric API: " + ex.Message); }
        }

        foreach (var spec in loader == LoaderKind.Fabric ? FabricSpecs : ForgeSpecs)
        {
            ct.ThrowIfCancellationRequested();
            status?.Report($"Буст ФПС: поиск {spec.Label} для MC {gameVersion}...");
            try
            {
                var hits = await _modrinth.SearchAsync(spec.Query, gameVersion, loader, "mod", 12, ct);
                var hit = hits.FirstOrDefault(h => h.Title.Contains(spec.TitleContains, StringComparison.OrdinalIgnoreCase))
                          ?? hits.FirstOrDefault(h => h.Downloads >= 10000);
                if (hit == null)
                {
                    if (!spec.Optional) result.Failed.Add($"{spec.Label}: нет релиза для MC {gameVersion} / {loader}");
                    continue;
                }
                status?.Report($"Буст ФПС: установка {hit.Title}...");
                var ok = await TryInstallProjectAsync(hit.ProjectId, gameVersion, loader, modsDir, seenProjects, seenFiles, result, status, ct);
                if (!ok && !spec.Optional) result.Failed.Add($"{spec.Label}: нет совместимого релиза");
            }
            catch (Exception ex) { result.Failed.Add($"{spec.Label}: {ex.Message}"); }
        }

        result.JvmFlagsApplied = true;
        status?.Report($"Буст ФПС для MC {gameVersion}: установлено {result.Installed.Count}, уже было {result.Skipped.Count}" +
                       (result.Failed.Count > 0 ? $", несовместимо/не удалось: {result.Failed.Count}" : "") + ". JVM-флаги включены.");
        return result;
    }

    private async Task<bool> TryInstallProjectAsync(
        string projectId, string gameVersion, LoaderKind loader, string modsDir,
        HashSet<string> seenProjects, HashSet<string> seenFiles, FpsBoostResult result,
        IProgress<string>? status, CancellationToken ct)
    {
        if (seenProjects.Contains(projectId)) return true;
        var versions = await _modrinth.GetVersionsAsync(projectId, gameVersion, loader, ct);
        var ver = ModInstallHelper.PickVersion(versions, gameVersion, loader);
        if (ver == null) return false;
        var downloaded = new List<string>();
        var existedBefore = new HashSet<string>(seenFiles, StringComparer.OrdinalIgnoreCase);
        try
        {
            if (!await InstallRecursiveAsync(ver, projectId, gameVersion, loader, modsDir, seenProjects, seenFiles, downloaded, result, status, ct, 0))
            {
                Rollback(downloaded);
                return false;
            }
            foreach (var path in downloaded)
            {
                var name = Path.GetFileName(path);
                seenFiles.Add(name);
                if (existedBefore.Contains(name)) { if (!result.Skipped.Contains(name)) result.Skipped.Add(name); }
                else if (!result.Installed.Contains(name) && !result.Skipped.Contains(name)) result.Installed.Add(name);
            }
            return true;
        }
        catch
        {
            Rollback(downloaded);
            throw;
        }
    }

    private async Task<bool> InstallRecursiveAsync(
        ModrinthVersion version, string projectId, string gameVersion, LoaderKind loader, string modsDir,
        HashSet<string> seenProjects, HashSet<string> seenFiles, List<string> downloaded, FpsBoostResult result,
        IProgress<string>? status, CancellationToken ct, int depth)
    {
        if (depth > 2) return true;
        if (seenProjects.Contains(projectId)) return true;
        if (!ModInstallHelper.VersionMatches(version, gameVersion, loader)) return false;
        var file = ModInstallHelper.PrimaryFile(version)!;

        if (seenFiles.Contains(file.Filename))
        {
            seenProjects.Add(projectId);
            if (!result.Skipped.Contains(file.Filename)) result.Skipped.Add(file.Filename);
            return true;
        }

        var path = await _modrinth.DownloadAsync(file, modsDir, status, ct);
        downloaded.Add(path);
        if (!ModInstallHelper.ValidateModJar(path, loader)) return false;
        seenProjects.Add(projectId);

        foreach (var dep in version.Dependencies.Where(d => d.DependencyType == "required" && !string.IsNullOrWhiteSpace(d.ProjectId)))
        {
            ModrinthVersion? depVer = null;
            if (!string.IsNullOrWhiteSpace(dep.VersionId))
            {
                // Pinned dependency must be compatible — never silently swap another build.
                try { depVer = await _modrinth.GetVersionByIdAsync(dep.VersionId!, ct); } catch { }
                if (depVer == null || !ModInstallHelper.VersionMatches(depVer, gameVersion, loader)) return false;
            }
            else
            {
                var list = await _modrinth.GetVersionsAsync(dep.ProjectId!, gameVersion, loader, ct);
                depVer = ModInstallHelper.PickVersion(list, gameVersion, loader);
                if (depVer == null) return false;
            }
            if (!await InstallRecursiveAsync(depVer, dep.ProjectId!, gameVersion, loader, modsDir, seenProjects, seenFiles, downloaded, result, status, ct, depth + 1))
                return false;
        }
        return true;
    }

    private static void Rollback(List<string> paths)
    {
        foreach (var p in paths)
            try { if (File.Exists(p)) File.Delete(p); } catch { }
        paths.Clear();
    }
}
