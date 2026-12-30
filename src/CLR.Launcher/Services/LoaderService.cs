using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using CLR.Launcher.Models;

namespace CLR.Launcher.Services;

public class LoaderService
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(10) };
    private const string FabricMeta = "https://meta.fabricmc.net/v2/versions";
    private const string ForgeMaven = "https://maven.minecraftforge.net/net/minecraftforge/forge/maven-metadata.xml";
    private const string NeoForgeMaven = "https://maven.neoforged.net/releases/net/neoforged/neoforge/maven-metadata.xml";

    public async Task<List<LoaderVersion>> GetLoaderVersionsAsync(LoaderKind kind, string gameVersion, int count = 12, CancellationToken ct = default)
    {
        var list = new List<LoaderVersion>();
        if (string.IsNullOrWhiteSpace(gameVersion)) return list;

        try
        {
            switch (kind)
            {
                case LoaderKind.Fabric:
                    var fabric = await GetJsonAsync<List<FabricLoaderMeta>>($"{FabricMeta}/loader", ct);
                    list.AddRange(fabric
                        .Where(f => !f.Version.Contains("pre", StringComparison.OrdinalIgnoreCase)
                                 && !f.Version.Contains("rc", StringComparison.OrdinalIgnoreCase))
                        .OrderByDescending(f => f.Stable)
                        .Take(count)
                        .Select(f => new LoaderVersion
                        {
                            Kind = LoaderKind.Fabric,
                            GameVersion = gameVersion,
                            LoaderVersionName = f.Version,
                            ProfileId = $"fabric-loader-{f.Version}-{gameVersion}"
                        }));
                    break;

                case LoaderKind.Forge:
                    var forgeXml = await Http.GetStringAsync(ForgeMaven, ct);
                    var forgeDoc = XDocument.Parse(forgeXml);
                    var forgeVersions = forgeDoc.Descendants("version")
                        .Select(e => e.Value.Trim())
                        .Where(v => v.StartsWith(gameVersion + "-", StringComparison.OrdinalIgnoreCase))
                        .Where(v => !v.Contains("shim", StringComparison.OrdinalIgnoreCase))
                        .Reverse()
                        .Take(count)
                        .ToList();
                    foreach (var v in forgeVersions)
                    {
                        var loaderPart = v.Substring(gameVersion.Length + 1);
                        list.Add(new LoaderVersion
                        {
                            Kind = LoaderKind.Forge,
                            GameVersion = gameVersion,
                            LoaderVersionName = loaderPart,
                            ProfileId = $"forge-{v}",
                            InstallerUrl = $"https://maven.minecraftforge.net/net/minecraftforge/forge/{v}/forge-{v}-installer.jar"
                        });
                    }
                    break;

                case LoaderKind.NeoForge:
                    // MC 1.20.2+ -> NeoForge 20.2+, e.g. 1.21.11 -> 21.11.x
                    var parts = gameVersion.Split('.');
                    var prefix = parts.Length >= 3 ? $"{parts[1]}.{parts[2]}." : null;
                    if (prefix == null) return list;
                    var neoXml = await Http.GetStringAsync(NeoForgeMaven, ct);
                    var neoDoc = XDocument.Parse(neoXml);
                    var neoVersions = neoDoc.Descendants("version")
                        .Select(e => e.Value.Trim())
                        .Where(v => v.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                        .Where(v => !v.Contains("beta", StringComparison.OrdinalIgnoreCase) && !v.Contains("alpha", StringComparison.OrdinalIgnoreCase))
                        .Reverse()
                        .Take(count)
                        .ToList();
                    foreach (var v in neoVersions)
                    {
                        list.Add(new LoaderVersion
                        {
                            Kind = LoaderKind.NeoForge,
                            GameVersion = gameVersion,
                            LoaderVersionName = v,
                            ProfileId = $"neoforge-{v}",
                            InstallerUrl = $"https://maven.neoforged.net/releases/net/neoforged/neoforge/{v}/neoforge-{v}-installer.jar"
                        });
                    }
                    break;
            }
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException($"Не удалось получить список {kind}: {ex.Message}", ex);
        }
        return list;
    }

    public async Task<string> InstallLoaderAsync(
        LoaderVersion loader,
        string gameDir,
        Action<string>? status = null,
        CancellationToken ct = default)
    {
        var versionsDir = AppPaths.VersionsDir(gameDir);
        Directory.CreateDirectory(versionsDir);
        var versionJson = Path.Combine(versionsDir, loader.ProfileId, loader.ProfileId + ".json");

        if (File.Exists(versionJson))
        {
            status?.Invoke($"{loader.DisplayName} уже установлен.");
            return loader.ProfileId;
        }

        switch (loader.Kind)
        {
            case LoaderKind.Fabric:
            {
                status?.Invoke($"Загрузка профиля {loader.DisplayName}...");
                var url = $"{FabricMeta}/loader/{loader.GameVersion}/{loader.LoaderVersionName}/profile/json";
                string json = "";
                Exception? lastErr = null;
                for (int i = 0; i < 3; i++)
                {
                    try { json = await Http.GetStringAsync(url, ct); break; }
                    catch (OperationCanceledException) { throw; }
                    catch (Exception ex) { lastErr = ex; if (i < 2) await Task.Delay(700 * (i + 1), ct); }
                }
                if (string.IsNullOrWhiteSpace(json))
                    throw new InvalidOperationException($"Не удалось загрузить профиль {loader.DisplayName}: {lastErr?.Message}");
                // confirm id
                using var doc = JsonDocument.Parse(json);
                var id = doc.RootElement.GetProperty("id").GetString() ?? loader.ProfileId;
                var dir = Path.Combine(versionsDir, id);
                Directory.CreateDirectory(dir);
                await File.WriteAllTextAsync(Path.Combine(dir, id + ".json"), json, ct);
                status?.Invoke($"{loader.DisplayName} установлен.");
                return id;
            }

            case LoaderKind.Forge:
            case LoaderKind.NeoForge:
            {
                if (string.IsNullOrWhiteSpace(loader.InstallerUrl))
                    throw new InvalidOperationException("Нет ссылки на установщик лоадера.");

                var runtimes = new JavaRuntimeService();
                var javaMajor = JavaRuntimeService.RequiredJavaMajor(loader.GameVersion);
                status?.Invoke($"Подготовка Java {javaMajor} для установщика...");
                var java = await runtimes.EnsureRuntimeAsync(javaMajor, status, ct);

                var installersDir = Path.Combine(AppPaths.LauncherDir, "installers");
                Directory.CreateDirectory(installersDir);
                var installerPath = Path.Combine(installersDir, Path.GetFileName(new Uri(loader.InstallerUrl).LocalPath));
                if (!File.Exists(installerPath))
                {
                    status?.Invoke($"Скачивание установщика {loader.DisplayName}...");
                    await VersionService.DownloadFileAsync(loader.InstallerUrl, installerPath, null, null, ct);
                }

                status?.Invoke($"Установка {loader.DisplayName}...");
                var psi = new ProcessStartInfo
                {
                    FileName = java,
                    WorkingDirectory = gameDir,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true,
                    StandardOutputEncoding = Encoding.UTF8,
                    StandardErrorEncoding = Encoding.UTF8,
                };
                psi.ArgumentList.Add("-jar");
                psi.ArgumentList.Add(installerPath);
                psi.ArgumentList.Add("--installClient");
                psi.ArgumentList.Add(gameDir);

                using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Не удалось запустить установщик.");
                var output = await proc.StandardOutput.ReadToEndAsync(ct);
                var error = await proc.StandardError.ReadToEndAsync(ct);
                await proc.WaitForExitAsync(ct);
                if (proc.ExitCode != 0)
                    throw new InvalidOperationException($"Установщик завершился с кодом {proc.ExitCode}: {(output + error).Trim()}");

                // find created version json
                var created = Directory.GetDirectories(versionsDir)
                    .Select(d => Path.GetFileName(d))
                    .Where(n => n.Contains(loader.Kind == LoaderKind.Forge ? "forge-" : "neoforge-", StringComparison.OrdinalIgnoreCase))
                    .Where(n => File.Exists(Path.Combine(versionsDir, n, n + ".json")))
                    .OrderByDescending(n => n)
                    .FirstOrDefault();
                if (created == null)
                    throw new InvalidOperationException("Установщик не создал профиль версии.");

                status?.Invoke($"{loader.DisplayName} установлен: {created}");
                return created;
            }

            default:
                throw new InvalidOperationException("Неизвестный лоадер.");
        }
    }

    private static async Task<T> GetJsonAsync<T>(string url, CancellationToken ct)
    {
        Exception? last = null;
        for (int i = 0; i < 3; i++)
        {
            try
            {
                using var stream = await Http.GetStreamAsync(url, ct);
                return await JsonSerializer.DeserializeAsync<T>(stream, new JsonSerializerOptions { PropertyNameCaseInsensitive = true }, ct)
                       ?? throw new InvalidOperationException("Пустой ответ.");
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { last = ex; await Task.Delay(500 * (i + 1), ct); }
        }
        throw new InvalidOperationException("Нет ответа от сервера: " + last?.Message);
    }
}
