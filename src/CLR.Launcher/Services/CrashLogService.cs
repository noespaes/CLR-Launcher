using System.IO;
using System.IO.Compression;
using System.Text.RegularExpressions;

namespace CLR.Launcher.Services;

public class CrashAnalysis
{
    public bool HasCrash { get; set; }
    public string SourceFile { get; set; } = "";
    public string Description { get; set; } = "";
    public List<string> SuspectMods { get; set; } = new();
    public List<string> Evidence { get; set; } = new();
    public string Excerpt { get; set; } = "";
}

public class CrashLogService
{
    private static readonly Regex StackFrame = new(@"^\s*at\s+(?:knot//)?([\w.$]+)", RegexOptions.Compiled);
    private static readonly Regex ModTag = new(@"\[([a-zA-Z0-9_.\-]+)\]\s*/\s*(?:ERROR|WARN|FATAL)", RegexOptions.Compiled);
    private static readonly Regex EntrypointCulprit = new(@"provided by '([a-zA-Z0-9_.\-]+)'", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex FailureLine = new(@"(?:Caused by:|Failure message:|Failed to load mod|Mod loading has failed|Exception in|Description:|Stacktrace:|Mod File:).*", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public CrashAnalysis Analyze(string gameDir)
    {
        var result = new CrashAnalysis();
        var index = BuildModIndex(Path.Combine(gameDir, "mods"));

        var files = new List<string>();
        var crashDir = Path.Combine(gameDir, "crash-reports");
        if (Directory.Exists(crashDir))
            files.AddRange(Directory.GetFiles(crashDir, "crash-*.txt").OrderByDescending(File.GetLastWriteTimeUtc).Take(3));
        var gameLog = Path.Combine(gameDir, "logs", "latest.log");
        if (File.Exists(gameLog)) files.Add(gameLog);
        var launcherLog = Path.Combine(AppPaths.LauncherDir, "logs", "latest.log");
        if (File.Exists(launcherLog)) files.Add(launcherLog);

        foreach (var file in files)
        {
            string text;
            try { text = File.ReadAllText(file); } catch { continue; }
            bool isCrashReport = Path.GetFileName(file).StartsWith("crash-", StringComparison.OrdinalIgnoreCase);
            var analysis = AnalyzeText(text, index, isCrashReport);
            if (analysis.HasCrash)
            {
                result = analysis;
                result.SourceFile = file;
                return result;
            }
        }

        result.Description = "Краш-репортов и ошибок загрузки модов не найдено.";
        result.SourceFile = files.FirstOrDefault() ?? "";
        return result;
    }

    private sealed class ModIndex
    {
        public Dictionary<string, string> Packages { get; } = new(StringComparer.OrdinalIgnoreCase);
        public Dictionary<string, string> ModIds { get; } = new(StringComparer.OrdinalIgnoreCase);
        public List<string> FileNames { get; } = new();
    }

    private static CrashAnalysis AnalyzeText(string text, ModIndex index, bool isCrashReport)
    {
        var res = new CrashAnalysis();
        var lines = text.Split('\n');
        var scores = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var reasons = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        var descIdx = Array.FindIndex(lines, l => l.StartsWith("Description:", StringComparison.OrdinalIgnoreCase));
        if (descIdx >= 0)
        {
            res.Description = lines[descIdx].Trim();
            for (int i = descIdx + 1; i < Math.Min(lines.Length, descIdx + 8); i++)
            {
                var s = lines[i].Trim();
                if (string.IsNullOrEmpty(s) || s.StartsWith("Stacktrace:", StringComparison.OrdinalIgnoreCase)) break;
                res.Description += "\n" + s;
            }
        }

        int start = 0;
        if (isCrashReport)
        {
            var stackIdx = Array.FindIndex(lines, l => l.Trim() == "Stacktrace:");
            start = stackIdx >= 0 ? Math.Max(0, stackIdx - 5) : Math.Max(0, descIdx - 2);
        }
        else
        {
            for (int i = lines.Length - 1; i >= 0; i--)
            {
                if (lines[i].Contains("Caused by:", StringComparison.OrdinalIgnoreCase) ||
                    lines[i].Contains("Mod loading has failed", StringComparison.OrdinalIgnoreCase) ||
                    lines[i].Contains("Exception", StringComparison.OrdinalIgnoreCase) ||
                    lines[i].Contains("[ERROR]", StringComparison.OrdinalIgnoreCase))
                {
                    start = Math.Max(0, i - 10);
                    break;
                }
            }
        }

        var excerpt = new List<string>();
        var scoreEnd = isCrashReport ? Math.Min(lines.Length, 130) : Math.Min(lines.Length, start + 55);
        for (int i = 0; i < scoreEnd; i++)
        {
            var line = lines[i].TrimEnd('\r');
            if (i >= start && i < start + 55 && !string.IsNullOrWhiteSpace(line) && excerpt.Count < 40)
                excerpt.Add(line);

            // Explicit Fabric entrypoint culprit (e.g. "provided by 'corner-entity'")
            foreach (Match ec in EntrypointCulprit.Matches(line))
            {
                var tag = ec.Groups[1].Value.ToLowerInvariant();
                if (index.ModIds.TryGetValue(tag, out var matched))
                {
                    scores[matched] = scores.GetValueOrDefault(matched) + 12;
                    reasons[matched] = $"ошибка при инициализации мода [{tag}]";
                }
                else
                {
                    scores[tag] = scores.GetValueOrDefault(tag) + 12;
                    reasons[tag] = "мод из стектрейса";
                }
            }

            // Stack frames -> package prefix -> mod jar
            var m = StackFrame.Match(line);
            if (m.Success)
            {
                var cls = m.Groups[1].Value;
                var pkg = cls.Replace('.', '/');
                if (!IsGenericFrame(pkg))
                {
                    var bestKey = FindLongestPrefix(pkg, index.Packages.Keys);
                    if (bestKey != null)
                    {
                        var mod = index.Packages[bestKey];
                        scores[mod] = scores.GetValueOrDefault(mod) + 1;
                        reasons.TryAdd(mod, $"стек вызова: {cls}");
                    }
                }
            }

            // Mod tags like [modid]/ERROR and Mod File: xxx.jar
            foreach (Match mt in ModTag.Matches(line))
            {
                var tag = mt.Groups[1].Value.ToLowerInvariant();
                if (index.ModIds.TryGetValue(tag, out var matched))
                {
                    scores[matched] = scores.GetValueOrDefault(matched) + 3;
                    reasons.TryAdd(matched, $"ошибка от мода [{tag}]");
                }
            }
            foreach (var fileName in index.FileNames)
            {
                if (line.Contains(fileName, StringComparison.OrdinalIgnoreCase))
                {
                    scores[fileName] = scores.GetValueOrDefault(fileName) + 5;
                    reasons.TryAdd(fileName, "упомянут в отчёте как файл мода");
                }
            }

            bool harmless = line.Contains("Realms", StringComparison.OrdinalIgnoreCase)
                         || line.Contains("InvalidCredentialsException", StringComparison.OrdinalIgnoreCase)
                         || line.Contains("Failed to parse into SignedJWT", StringComparison.OrdinalIgnoreCase);
            if (FailureLine.IsMatch(line) && (!harmless || isCrashReport))
            {
                var shortLine = line.Length > 220 ? line.Substring(0, 220) + "..." : line;
                if (!res.Evidence.Contains(shortLine)) res.Evidence.Add(shortLine);
                if (res.Evidence.Count > 8) res.Evidence.RemoveAt(0);
            }
        }

        res.HasCrash = isCrashReport || res.Evidence.Count > 0 || scores.Count > 0;
        res.Excerpt = string.Join("\n", excerpt);
        res.SuspectMods = scores.OrderByDescending(kv => kv.Value)
            .Select(kv => $"{kv.Key} — {reasons.GetValueOrDefault(kv.Key, "")} ({kv.Value} совп.)")
            .Take(6).ToList();

        if (res.Evidence.Count == 0 && res.Description == "" && scores.Count == 0)
            res.HasCrash = false;
        if (string.IsNullOrWhiteSpace(res.Description))
            res.Description = res.Evidence.FirstOrDefault() ?? "Найдены ошибки в логе.";
        return res;
    }

    private static bool IsGenericFrame(string pkg)
        => pkg.StartsWith("net/fabricmc/loader/", StringComparison.OrdinalIgnoreCase)
           || pkg.StartsWith("net/minecraft/", StringComparison.OrdinalIgnoreCase)
           || pkg.StartsWith("java/", StringComparison.OrdinalIgnoreCase)
           || pkg.StartsWith("javax/", StringComparison.OrdinalIgnoreCase)
           || pkg.StartsWith("sun/", StringComparison.OrdinalIgnoreCase)
           || pkg.StartsWith("jdk/", StringComparison.OrdinalIgnoreCase);

    private static string? FindLongestPrefix(string pkg, IEnumerable<string> prefixes)
    {
        string? best = null;
        foreach (var p in prefixes)
        {
            if ((pkg.StartsWith(p + "/", StringComparison.OrdinalIgnoreCase) || pkg.Equals(p, StringComparison.OrdinalIgnoreCase))
                && (best == null || p.Length > best.Length))
                best = p;
        }
        return best;
    }

    private static ModIndex BuildModIndex(string modsDir)
    {
        var index = new ModIndex();
        if (!Directory.Exists(modsDir)) return index;
        foreach (var jar in Directory.GetFiles(modsDir, "*.jar"))
        {
            var name = Path.GetFileName(jar);
            index.FileNames.Add(name);
            try
            {
                using var zip = ZipFile.OpenRead(jar);
                IndexEntries(zip, name, index);

                // Fabric API and similar bundle nested jars in META-INF/jars
                foreach (var nested in zip.Entries.Where(e => e.FullName.StartsWith("META-INF/jars/", StringComparison.OrdinalIgnoreCase) && e.FullName.EndsWith(".jar", StringComparison.OrdinalIgnoreCase)).Take(120))
                {
                    try
                    {
                        using var ms = new MemoryStream();
                        using (var s = nested.Open()) s.CopyTo(ms);
                        ms.Position = 0;
                        using var inner = new ZipArchive(ms, ZipArchiveMode.Read);
                        IndexEntries(inner, name, index);
                    }
                    catch { }
                }
            }
            catch { }
        }
        return index;
    }

    private static void IndexEntries(ZipArchive zip, string jarName, ModIndex index)
    {
        int count = 0;
        foreach (var entry in zip.Entries)
        {
            var full = entry.FullName;
            if (!string.IsNullOrEmpty(full) && full.EndsWith("fabric.mod.json", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    using var sr = new StreamReader(entry.Open());
                    var json = sr.ReadToEnd();
                    var m = Regex.Match(json, "\"id\"\\s*:\\s*\"([^\"]+)\"");
                    if (m.Success) index.ModIds[m.Groups[1].Value] = jarName;
                }
                catch { }
            }
            if (!full.Contains('/')) continue;
            var segs = full.Split('/');
            var first = segs[0].ToLowerInvariant();
            if (first is "assets" or "data" or "meta-inf" or "fabric.mod.json" or "mcmod.info") continue;
            if (!full.EndsWith(".class", StringComparison.OrdinalIgnoreCase)) continue;

            int maxDepth = Math.Min(4, segs.Length - 1);
            for (int depth = 3; depth <= maxDepth; depth++)
                index.Packages.TryAdd(string.Join("/", segs.Take(depth)), jarName);

            if (++count > 2500) break;
        }
    }
}
