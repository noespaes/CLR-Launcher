using System.Diagnostics;
using System.IO;

namespace CLR.Launcher.Services;

public class JavaService
{
    public string? DetectJava()
    {
        // 1. JAVA_HOME
        var javaHome = Environment.GetEnvironmentVariable("JAVA_HOME");
        if (!string.IsNullOrWhiteSpace(javaHome))
        {
            var p = Path.Combine(javaHome, "bin", "java.exe");
            if (File.Exists(p)) return p;
        }

        // 2. Common locations
        var candidates = new List<string>();
        var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        var local = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs");

        foreach (var root in new[] { pf, pf86, local, @"C:\Program Files", @"C:\Program Files (x86)" }.Distinct())
        {
            if (!Directory.Exists(root)) continue;
            try
            {
                foreach (var dir in Directory.GetDirectories(root))
                {
                    var name = Path.GetFileName(dir).ToLowerInvariant();
                    if (name.Contains("java") || name.Contains("jdk") || name.Contains("jre") || name.Contains("eclipse") || name.Contains("microsoft"))
                    {
                        // search up to 2 levels deep
                        candidates.AddRange(FindJavaExe(dir, 2));
                    }
                }
            }
            catch { }
        }

        // 3. PATH
        var pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
        foreach (var part in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            var p = Path.Combine(part.Trim(), "java.exe");
            if (File.Exists(p)) candidates.Add(p);
        }

        // Prefer newer (21, 17) by heuristic on path name, then any
        return candidates
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(p => ScoreJavaPath(p))
            .FirstOrDefault();
    }

    private static IEnumerable<string> FindJavaExe(string dir, int depth)
    {
        var exe = Path.Combine(dir, "bin", "java.exe");
        if (File.Exists(exe)) yield return exe;
        if (depth <= 0) yield break;
        IEnumerable<string> subs;
        try { subs = Directory.GetDirectories(dir); }
        catch { yield break; }
        foreach (var sub in subs)
        {
            foreach (var found in FindJavaExe(sub, depth - 1))
                yield return found;
        }
    }

    private static int ScoreJavaPath(string path)
    {
        var lower = path.ToLowerInvariant();
        int score = 0;
        if (lower.Contains("jdk-21") || lower.Contains("jdk21") || lower.Contains("21")) score += 30;
        if (lower.Contains("jdk-17") || lower.Contains("jdk17") || lower.Contains("17")) score += 25;
        if (lower.Contains("jdk")) score += 10;
        if (lower.Contains("microsoft")) score += 5;
        return score;
    }

    public async Task<string?> GetJavaVersionAsync(string javaPath)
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
            if (p == null) return null;
            var err = await p.StandardError.ReadToEndAsync();
            var outp = await p.StandardOutput.ReadToEndAsync();
            await p.WaitForExitAsync();
            var text = string.IsNullOrWhiteSpace(err) ? outp : err;
            return text.Split('\n').FirstOrDefault()?.Trim();
        }
        catch
        {
            return null;
        }
    }
}
