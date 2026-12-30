using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json.Nodes;
using CLR.Launcher.Models;

namespace CLR.Launcher.Services;

public class LaunchService
{
    public Process Launch(ResolvedVersion resolved, LauncherSettings settings, AuthSession session, string versionId,
        Action<string>? onOutput = null, string? elybyJar = null, string? elybyPrefetched = null, string? instanceDir = null)
    {
        // Versions, libraries and assets are shared; --gameDir can point to an isolated modpack instance.
        var sharedRoot = string.IsNullOrWhiteSpace(settings.GameDirectory) ? AppPaths.DefaultGameDir : settings.GameDirectory;
        var gameDir = string.IsNullOrWhiteSpace(instanceDir) ? sharedRoot : instanceDir;
        Directory.CreateDirectory(gameDir);

        var java = ResolveJava(settings.JavaPath);
        var nativesDir = AppPaths.NativesDir(sharedRoot, resolved.JarId);
        Directory.CreateDirectory(nativesDir);
        var classpath = InstallService.BuildClasspath(resolved, sharedRoot);
        var assetsDir = AppPaths.AssetsDir(sharedRoot);
        var details = resolved.Details;
        var assetIndex = details.AssetIndex?.Id ?? details.Assets ?? "legacy";

        var values = new Dictionary<string, string>
        {
            ["${auth_player_name}"] = session.Username,
            ["${version_name}"] = versionId,
            ["${game_directory}"] = gameDir,
            ["${assets_root}"] = assetsDir,
            ["${assets_index_name}"] = assetIndex,
            ["${auth_uuid}"] = session.Uuid,
            ["${auth_access_token}"] = session.AccessToken,
            ["${user_type}"] = session.UserType,
            ["${version_type}"] = details.Type ?? "release",
            ["${natives_directory}"] = nativesDir,
            ["${launcher_name}"] = "CLRLauncher",
            ["${launcher_version}"] = "1.0",
            ["${classpath}"] = classpath,
            ["${clientid}"] = "",
            ["${auth_xuid}"] = "0",
            ["${user_properties}"] = "{}",
            ["${library_directory}"] = AppPaths.LibrariesDir(sharedRoot),
            ["${classpath_separator}"] = Path.PathSeparator.ToString(),
            ["${resolution_width}"] = "1280",
            ["${resolution_height}"] = "720",
        };

        var args = new List<string>();
        args.Add($"-Xms{Math.Max(256, settings.MinMemoryMb)}M");
        args.Add($"-Xmx{Math.Max(512, settings.MaxMemoryMb)}M");
        if ((session.AuthProvider == "elyby" || session.AuthProvider == "clr") && !string.IsNullOrWhiteSpace(elybyJar))
        {
            var api = session.AuthProvider == "clr" ? Services.ClrAccountService.InjectorApi : Auth.ElyByAuthService.InjectorApi;
            args.Add($"-javaagent:{elybyJar}={api}");
            if (!string.IsNullOrWhiteSpace(elybyPrefetched))
                args.Add($"-Dauthlibinjector.yggdrasil.prefetched={elybyPrefetched}");
        }
        if (settings.FpsBoostEnabled)
        {
            foreach (var flag in FpsBoostService.FpsJvmFlags) args.Add(flag);
        }
        args.Add("-Dfile.encoding=UTF-8");

        if (details.Arguments?.Jvm != null && details.Arguments.Jvm.Count > 0)
        {
            foreach (var arg in ExpandArgs(details.Arguments.Jvm, values))
                args.Add(arg);
            if (!args.Any(a => a == "-cp" || a == "-classpath"))
            {
                args.Add("-cp");
                args.Add(classpath);
            }
        }
        else
        {
            args.Add($"-Djava.library.path={nativesDir}");
            args.Add("-cp");
            args.Add(classpath);
        }

        if (string.IsNullOrWhiteSpace(details.MainClass))
            throw new InvalidOperationException("В манифесте версии нет mainClass.");
        args.Add(details.MainClass);

        if (details.Arguments?.Game != null && details.Arguments.Game.Count > 0)
        {
            foreach (var arg in ExpandArgs(details.Arguments.Game, values))
                args.Add(arg);
        }
        else if (!string.IsNullOrWhiteSpace(details.MinecraftArguments))
        {
            foreach (var token in SplitArgs(details.MinecraftArguments))
                args.Add(ReplacePlaceholders(token, values));
        }
        else
        {
            args.AddRange(new[] { "--username", session.Username, "--version", versionId, "--gameDir", gameDir, "--assetsDir", assetsDir, "--assetIndex", assetIndex, "--uuid", session.Uuid, "--accessToken", session.AccessToken, "--userType", session.UserType, "--versionType", details.Type ?? "release" });
        }

        var logsDir = Path.Combine(AppPaths.LauncherDir, "logs");
        Directory.CreateDirectory(logsDir);
        var logPath = Path.Combine(logsDir, "latest.log");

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
        foreach (var a in args) psi.ArgumentList.Add(a);

        var proc = new Process { StartInfo = psi, EnableRaisingEvents = true };
        var logLock = new object();
        void WriteLog(string? line)
        {
            if (line == null) return;
            try { lock (logLock) File.AppendAllText(logPath, line + Environment.NewLine, Encoding.UTF8); }
            catch { }
            onOutput?.Invoke(line);
        }

        var modsDir = Path.Combine(gameDir, "mods");
        var mods = Directory.Exists(modsDir)
            ? Directory.GetFiles(modsDir, "*.jar", SearchOption.TopDirectoryOnly).Select(Path.GetFileName).OrderBy(n => n).ToList()
            : new List<string?>();

        try
        {
            var header = new StringBuilder();
            header.AppendLine($"[CLR Launcher] Launch {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
            header.AppendLine($"Java: {java}");
            header.AppendLine($"Version: {versionId} (jar: {resolved.JarId})");
            header.AppendLine($"GameDir: {gameDir}");
            header.AppendLine($"Mods ({mods.Count}): {string.Join(", ", mods)}");
            header.AppendLine();
            header.AppendLine("[CMD] " + java + " " + string.Join(" ", args.Select(QuoteArg)));
            header.AppendLine();
            File.WriteAllText(logPath, header.ToString(), Encoding.UTF8);
        }
        catch { }

        if (!proc.Start())
            throw new InvalidOperationException("Не удалось запустить Java процесс.");
        proc.OutputDataReceived += (_, e) => WriteLog(e.Data);
        proc.ErrorDataReceived += (_, e) => WriteLog(e.Data);
        proc.BeginOutputReadLine();
        proc.BeginErrorReadLine();
        return proc;
    }

    private static string ResolveJava(string? configured)
        => !string.IsNullOrWhiteSpace(configured) ? configured : "java";

    private static string QuoteArg(string arg)
        => string.IsNullOrEmpty(arg) ? "\"\"" : arg.Contains(' ') || arg.Contains('"') ? "\"" + arg.Replace("\"", "\\\"") + "\"" : arg;

    private static IEnumerable<string> ExpandArgs(List<JsonNode> nodes, Dictionary<string, string> values)
    {
        foreach (var node in nodes)
        {
            if (node is JsonValue v)
                yield return ReplacePlaceholders(v.ToString(), values);
            else if (node is JsonObject obj)
            {
                if (obj["rules"] is JsonArray rules && !RulesAllow(rules)) continue;
                var valueNode = obj["value"];
                if (valueNode is JsonValue vv)
                    yield return ReplacePlaceholders(vv.ToString(), values);
                else if (valueNode is JsonArray arr)
                    foreach (var item in arr)
                        if (item is JsonValue iv)
                            yield return ReplacePlaceholders(iv.ToString(), values);
            }
        }
    }

    private static bool RulesAllow(JsonArray rules)
    {
        bool? allowed = null;
        foreach (var r in rules.OfType<JsonObject>())
        {
            if (r["features"] is JsonObject) return false;
            var action = r["action"]?.ToString() ?? "allow";
            bool osMatch = true;
            if (r["os"] is JsonObject os)
            {
                var name = os["name"]?.ToString();
                if (!string.IsNullOrEmpty(name))
                {
                    var current = System.Runtime.InteropServices.RuntimeInformation.IsOSPlatform(System.Runtime.InteropServices.OSPlatform.Windows) ? "windows"
                        : System.Runtime.InteropServices.RuntimeInformation.IsOSPlatform(System.Runtime.InteropServices.OSPlatform.Linux) ? "linux" : "osx";
                    osMatch = name.Equals(current, StringComparison.OrdinalIgnoreCase);
                }
                var arch = os["arch"]?.ToString();
                if (!string.IsNullOrEmpty(arch))
                {
                    var curArch = System.Runtime.InteropServices.RuntimeInformation.OSArchitecture == System.Runtime.InteropServices.Architecture.X64 ? "x64" : "x86";
                    if (arch != curArch) osMatch = false;
                }
            }
            if (osMatch) allowed = action.Equals("allow", StringComparison.OrdinalIgnoreCase);
        }
        return allowed ?? false;
    }

    private static string ReplacePlaceholders(string input, Dictionary<string, string> values)
    {
        var s = input;
        foreach (var kv in values) s = s.Replace(kv.Key, kv.Value);
        return s;
    }

    private static IEnumerable<string> SplitArgs(string args) => args.Split(' ', StringSplitOptions.RemoveEmptyEntries);
}
