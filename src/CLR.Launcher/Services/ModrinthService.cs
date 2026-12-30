using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using CLR.Launcher.Models;

namespace CLR.Launcher.Services;

public class ModrinthService
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(5) };
    private const string Base = "https://api.modrinth.com/v2";
    private static readonly JsonSerializerOptions JsonOpts = new() { PropertyNameCaseInsensitive = true };

    /// <summary>Rejects jars explicitly built for a different Minecraft version (e.g. 1.21.1 on 1.21.11).</summary>
    public static bool FileMatchesGameVersion(string fileName, string gameVersion)
    {
        if (string.IsNullOrWhiteSpace(gameVersion)) return true;
        foreach (Match m in Regex.Matches(fileName, @"(?<![\d.])(?:1\.\d+(?:\.\d+)?|2\d\.\d{1,2})(?![\d.])"))
        {
            var token = m.Value;
            var parts = token.Split('.');
            if (parts.Length == 3 && !token.Equals(gameVersion, StringComparison.OrdinalIgnoreCase)) return false;
            if (parts.Length == 2 &&
                !gameVersion.Equals(token, StringComparison.OrdinalIgnoreCase) &&
                !gameVersion.StartsWith(token + ".", StringComparison.OrdinalIgnoreCase)) return false;
        }
        return true;
    }

    private static string LoaderName(LoaderKind kind) => kind switch
    {
        LoaderKind.Fabric => "fabric",
        LoaderKind.Forge => "forge",
        LoaderKind.NeoForge => "neoforge",
        _ => ""
    };

    private static async Task<string> GetStringWithRetryAsync(string url, CancellationToken ct)
    {
        Exception? last = null;
        for (int attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                using var resp = await Http.GetAsync(url, ct);
                var body = await resp.Content.ReadAsStringAsync(ct);
                if (!resp.IsSuccessStatusCode)
                    throw new InvalidOperationException($"Modrinth API {(int)resp.StatusCode}: {Trim(body)}");
                return body;
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { last = ex; await Task.Delay(600 * (attempt + 1), ct); }
        }
        throw new InvalidOperationException("Modrinth API недоступен: " + last?.Message);
    }

    public async Task<List<ModrinthProject>> SearchAsync(string query, string? gameVersion, LoaderKind loader, string? projectType = "mod", int limit = 25, CancellationToken ct = default)
    {
        bool popular = string.IsNullOrWhiteSpace(query);
        var facets = new List<List<string>>();
        if (!string.IsNullOrWhiteSpace(projectType)) facets.Add(new List<string> { $"project_type:{projectType}" });
        // Empty query => show the most downloaded mods overall; search => restrict to exact MC version.
        if (!popular && !string.IsNullOrWhiteSpace(gameVersion)) facets.Add(new List<string> { $"versions:{gameVersion}" });
        var l = LoaderName(loader);
        if (!string.IsNullOrWhiteSpace(l)) facets.Add(new List<string> { $"categories:{l}" });

        var facetJson = JsonSerializer.Serialize(facets);
        var index = popular ? "downloads" : "relevance";
        var url = $"{Base}/search?query={Uri.EscapeDataString(query ?? "")}&index={index}&limit={limit}&facets={Uri.EscapeDataString(facetJson)}";
        var body = await GetStringWithRetryAsync(url, ct);
        var res = JsonSerializer.Deserialize<ModrinthSearchResponse>(body, JsonOpts);
        return res?.Hits ?? new List<ModrinthProject>();
    }

    public async Task<List<ModrinthVersion>> GetVersionsAsync(string projectId, string? gameVersion, LoaderKind loader, CancellationToken ct = default)
    {
        var filters = new List<string>();
        var l = LoaderName(loader);
        if (!string.IsNullOrWhiteSpace(gameVersion)) filters.Add($"game_versions={Uri.EscapeDataString("[\"" + gameVersion + "\"]")}");
        if (!string.IsNullOrWhiteSpace(l)) filters.Add($"loaders={Uri.EscapeDataString("[\"" + l + "\"]")}");
        var url = $"{Base}/project/{Uri.EscapeDataString(projectId)}/version{(filters.Count > 0 ? "?" + string.Join("&", filters) : "")}";
        var body = await GetStringWithRetryAsync(url, ct);
        var trimmed = body.TrimStart();
        if (trimmed.StartsWith('['))
        {
            return JsonSerializer.Deserialize<List<ModrinthVersion>>(body, JsonOpts) ?? new List<ModrinthVersion>();
        }
        if (trimmed.StartsWith('{'))
        {
            try
            {
                var single = JsonSerializer.Deserialize<ModrinthVersion>(body, JsonOpts);
                if (single != null && !string.IsNullOrWhiteSpace(single.Id))
                    return new List<ModrinthVersion> { single };
            }
            catch { }
        }
        throw new InvalidOperationException($"Неожиданный ответ Modrinth ({url}): {Trim(body)}");
    }

    public async Task<ModrinthVersion?> GetVersionByIdAsync(string versionId, CancellationToken ct = default)
    {
        var url = $"{Base}/version/{Uri.EscapeDataString(versionId)}";
        var body = await GetStringWithRetryAsync(url, ct);
        return JsonSerializer.Deserialize<ModrinthVersion>(body, JsonOpts);
    }

    public async Task<ModrinthProject?> GetProjectAsync(string idOrSlug, CancellationToken ct = default)
    {
        try
        {
            var url = $"{Base}/project/{Uri.EscapeDataString(idOrSlug)}";
            var body = await GetStringWithRetryAsync(url, ct);
            var p = JsonSerializer.Deserialize<ModrinthProject>(body, JsonOpts);
            if (p != null && string.IsNullOrEmpty(p.ProjectId)) p.ProjectId = p.Id;
            return p;
        }
        catch (InvalidOperationException) { return null; } // 404 — AI hallucinated a slug
    }

    public async Task<ModrinthVersion?> GetVersionBySha1Async(string sha1, CancellationToken ct = default)
    {
        try
        {
            var url = $"{Base}/version_file/{Uri.EscapeDataString(sha1)}?algorithm=sha1";
            var body = await GetStringWithRetryAsync(url, ct);
            return JsonSerializer.Deserialize<ModrinthVersion>(body, JsonOpts);
        }
        catch (InvalidOperationException) { return null; } // not a Modrinth mod
    }

    public async Task<string> DownloadAsync(ModrinthFile file, string destinationDir, IProgress<string>? status = null, CancellationToken ct = default)
    {
        Directory.CreateDirectory(destinationDir);
        var dest = Path.Combine(destinationDir, file.Filename);
        var sha1 = file.Hashes?.Sha1;
        if (!string.IsNullOrWhiteSpace(sha1) && File.Exists(dest) && VersionService.VerifySha1(dest, sha1))
        {
            status?.Report($"Уже установлен: {file.Filename}");
            return dest;
        }
        status?.Report($"Скачивание {file.Filename}...");
        await VersionService.DownloadFileAsync(file.Url, dest, sha1, null, ct);
        status?.Report($"Установлено: {file.Filename}");
        return dest;
    }

    private static string Trim(string body)
        => body.Replace("\r", " ").Replace("\n", " ").Length > 250
            ? body.Replace("\r", " ").Replace("\n", " ").Substring(0, 250) + "..."
            : body.Replace("\r", " ").Replace("\n", " ");
}
