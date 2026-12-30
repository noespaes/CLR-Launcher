using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;
using CLR.Launcher.Models;

namespace CLR.Launcher.Services;

public class JavaRuntimeService
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(10) };
    private static readonly string RuntimesDir = Path.Combine(AppPaths.LauncherDir, "runtimes");

    public static int RequiredJavaMajor(string versionId)
    {
        // 26+ (new versioning) -> Java 25; 1.20.5+ -> Java 21; 1.18+ -> Java 17; else Java 8
        var v = ParseVersion(versionId);
        if (v[0] >= 26) return 25;
        if (v[0] > 1 || (v[0] == 1 && v[1] >= 20 && v[2] >= 5)) return 21;
        if (v[0] == 1 && v[1] >= 18) return 17;
        return 8;
    }

    private static int[] ParseVersion(string id)
    {
        var m = System.Text.RegularExpressions.Regex.Match(id, @"^(\d+)\.(\d+)(?:\.(\d+))?");
        if (!m.Success)
        {
            // fallback: last x.y.z sequence in loader profile ids like fabric-loader-0.20.1-1.21.11
            var all = System.Text.RegularExpressions.Regex.Matches(id, @"(\d+)\.(\d+)(?:\.(\d+))?");
            m = all.Count > 0 ? all[all.Count - 1] : System.Text.RegularExpressions.Match.Empty;
        }
        if (!m.Success) return new[] { 1, 0, 0 };
        int a = int.TryParse(m.Groups[1].Value, out var x) ? x : 1;
        int b = int.TryParse(m.Groups[2].Value, out var y) ? y : 0;
        int c = m.Groups[3].Success && int.TryParse(m.Groups[3].Value, out var z) ? z : 0;
        return new[] { a, b, c };
    }

    public int DetectJavaMajor(string javaPath)
    {
        try
        {
            var psi = new ProcessStartInfo(javaPath, "-version")
            {
                RedirectStandardError = true,
                RedirectStandardOutput = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using var p = Process.Start(psi);
            if (p == null) return 0;
            var err = p.StandardError.ReadToEnd();
            p.WaitForExit(5000);
            var text = string.IsNullOrWhiteSpace(err) ? p.StandardOutput.ReadToEnd() : err;
            // e.g. java version "17.0.21" or openjdk version "21.0.5"
            var idx = text.IndexOf("version \"", StringComparison.OrdinalIgnoreCase);
            if (idx < 0) return 0;
            var rest = text.Substring(idx + "version \"".Length);
            var end = rest.IndexOf('"');
            if (end < 0) return 0;
            var ver = rest.Substring(0, end);
            var majorStr = ver.Split('.')[0];
            return int.TryParse(majorStr, out var major) ? major : 0;
        }
        catch { return 0; }
    }

    public string? FindInstalledJava(int major)
    {
        var javaService = new JavaService();
        var found = javaService.DetectJava();
        if (!string.IsNullOrEmpty(found) && DetectJavaMajor(found) == major) return found;

        // scan more broadly for specific major version
        var roots = new[]
        {
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs"),
            RuntimesDir
        }.Distinct();

        foreach (var root in roots)
        {
            if (!Directory.Exists(root)) continue;
            try
            {
                foreach (var dir in Directory.GetDirectories(root))
                {
                    foreach (var exe in SafeFindJava(dir, 3))
                    {
                        if (DetectJavaMajor(exe) == major) return exe;
                    }
                }
            }
            catch { }
        }
        return null;
    }

    private static IEnumerable<string> SafeFindJava(string dir, int depth)
    {
        var exe = Path.Combine(dir, "bin", "java.exe");
        if (File.Exists(exe)) yield return exe;
        if (depth <= 0) yield break;
        IEnumerable<string> subs;
        try { subs = Directory.GetDirectories(dir); }
        catch { yield break; }
        foreach (var sub in subs)
            foreach (var f in SafeFindJava(sub, depth - 1))
                yield return f;
    }

    public async Task<string> EnsureRuntimeAsync(int major, Action<string>? status = null, CancellationToken ct = default)
    {
        var found = FindInstalledJava(major);
        if (found != null) return found;

        status?.Invoke($"Скачивание Java {major} (Adoptium Temurin)...");
        Directory.CreateDirectory(RuntimesDir);

        var api = $"https://api.adoptium.net/v3/assets/latest/{major}/hotspot?architecture=x64&image_type=jre&os=windows&vendor=eclipse";
        using var resp = await Http.GetAsync(api, ct);
        resp.EnsureSuccessStatusCode();
        var json = JsonNode.Parse(await resp.Content.ReadAsStringAsync(ct)) as JsonArray;
        var link = json?[0]?["binary"]?["package"]?["link"]?.ToString()
                   ?? throw new InvalidOperationException("Не удалось получить ссылку на Java.");

        var zipPath = Path.Combine(RuntimesDir, $"temurin-{major}.zip");
        var extractDir = Path.Combine(RuntimesDir, $"java-{major}");
        if (!File.Exists(zipPath))
        {
            using var dl = await Http.GetAsync(link, HttpCompletionOption.ResponseHeadersRead, ct);
            dl.EnsureSuccessStatusCode();
            await using var src = await dl.Content.ReadAsStreamAsync(ct);
            await using var dst = new FileStream(zipPath, FileMode.Create, FileAccess.Write, FileShare.None, 81920, true);
            var buf = new byte[81920];
            long total = dl.Content.Headers.ContentLength ?? 0, readTotal = 0;
            int n;
            while ((n = await src.ReadAsync(buf, ct)) > 0)
            {
                await dst.WriteAsync(buf.AsMemory(0, n), ct);
                readTotal += n;
                if (total > 0 && readTotal % (1024 * 1024 * 20) < 81920)
                    status?.Invoke($"Скачивание Java {major}: {readTotal / 1024 / 1024} / {total / 1024 / 1024} МБ");
            }
        }

        status?.Invoke($"Распаковка Java {major}...");
        if (Directory.Exists(extractDir)) Directory.Delete(extractDir, true);
        Directory.CreateDirectory(extractDir);
        ZipFile.ExtractToDirectory(zipPath, extractDir, overwriteFiles: true);

        var javaExe = SafeFindJava(extractDir, 2).FirstOrDefault()
                      ?? throw new InvalidOperationException("Распакованная Java не найдена.");
        status?.Invoke($"Java {major} готова: {javaExe}");
        return javaExe;
    }
}
