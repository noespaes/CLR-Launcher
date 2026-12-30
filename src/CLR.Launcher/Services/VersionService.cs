using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using CLR.Launcher.Models;

namespace CLR.Launcher.Services;

public class VersionService
{
    private static readonly HttpClient Http = new()
    {
        Timeout = TimeSpan.FromSeconds(90)
    };

    private const string ManifestUrl = "https://piston-meta.mojang.com/mc/game/version_manifest_v2.json";

    private static async Task<T> GetJsonWithRetryAsync<T>(string url, CancellationToken ct)
    {
        Exception? last = null;
        for (int i = 0; i < 3; i++)
        {
            try
            {
                using var stream = await Http.GetStreamAsync(url, ct);
                var result = await JsonSerializer.DeserializeAsync<T>(stream, new JsonSerializerOptions
                {
                    PropertyNameCaseInsensitive = true
                }, ct);
                if (result != null) return result;
                throw new InvalidOperationException("Пустой ответ сервера.");
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { last = ex; if (i < 2) await Task.Delay(700 * (i + 1), ct); }
        }
        throw new InvalidOperationException($"Не удалось загрузить {Path.GetFileName(new Uri(url).LocalPath)}: {last?.Message}");
    }

    public async Task<VersionManifest> GetManifestAsync(CancellationToken ct = default)
        => await GetJsonWithRetryAsync<VersionManifest>(ManifestUrl, ct);

    public async Task<VersionDetails> GetVersionDetailsAsync(string url, CancellationToken ct = default)
        => await GetJsonWithRetryAsync<VersionDetails>(url, ct);

    public async Task<AssetIndexData> GetAssetIndexAsync(string url, CancellationToken ct = default)
    {
        using var stream = await Http.GetStreamAsync(url, ct);
        var data = await JsonSerializer.DeserializeAsync<AssetIndexData>(stream, new JsonSerializerOptions
        {
            PropertyNameCaseInsensitive = true
        }, ct);
        return data ?? new AssetIndexData();
    }

    public static async Task DownloadFileAsync(string url, string destination, string? expectedSha1 = null, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);

        if (File.Exists(destination) && !string.IsNullOrEmpty(expectedSha1))
        {
            if (VerifySha1(destination, expectedSha1))
            {
                progress?.Report(1);
                return;
            }
        }
        else if (File.Exists(destination) && string.IsNullOrEmpty(expectedSha1))
        {
            // assume ok if exists and no hash to verify (small optimization) - but better recheck size? skip for now
        }

        var tmp = destination + ".tmp";
        Exception? last = null;
        for (int attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                using var response = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
                response.EnsureSuccessStatusCode();
                var total = response.Content.Headers.ContentLength ?? -1;

                await using (var source = await response.Content.ReadAsStreamAsync(ct))
                await using (var dest = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true))
                {
                    var buffer = new byte[81920];
                    long readTotal = 0;
                    int read;
                    while ((read = await source.ReadAsync(buffer, ct)) > 0)
                    {
                        await dest.WriteAsync(buffer.AsMemory(0, read), ct);
                        readTotal += read;
                        if (total > 0) progress?.Report((double)readTotal / total);
                    }
                }

                if (!string.IsNullOrEmpty(expectedSha1) && !VerifySha1(tmp, expectedSha1))
                    throw new InvalidOperationException($"SHA1 mismatch for {Path.GetFileName(destination)}");

                File.Move(tmp, destination, overwrite: true);
                progress?.Report(1);
                return;
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                last = ex;
                if (File.Exists(tmp)) try { File.Delete(tmp); } catch { }
                if (attempt < 2) await Task.Delay(800 * (attempt + 1), ct);
            }
        }
        throw new InvalidOperationException($"Не удалось скачать {Path.GetFileName(destination)}: {last?.Message}");
    }

    public static string ComputeSha1(string path)
    {
        try
        {
            using var sha1 = SHA1.Create();
            using var fs = File.OpenRead(path);
            return Convert.ToHexString(sha1.ComputeHash(fs)).ToLowerInvariant();
        }
        catch { return ""; }
    }

    public static bool VerifySha1(string path, string expected)
    {
        try
        {
            var hex = ComputeSha1(path);
            return !string.IsNullOrEmpty(hex) && string.Equals(hex, expected, StringComparison.OrdinalIgnoreCase);
        }
        catch
        {
            return false;
        }
    }
}
