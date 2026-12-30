using System.IO;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json;
using CLR.Launcher.Models;
using CLR.Launcher.Services;

namespace CLR.Launcher.Auth;

public class ElyTwoFactorRequiredException : Exception
{
    public ElyTwoFactorRequiredException() : base("На аккаунте включена двухфакторная аутентификация. Введите 6-значный код из приложения.") { }
}

public class ElyByAuthService
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };
    private const string Base = "https://authserver.ely.by/auth";
    public const string InjectorApi = "https://account.ely.by/api/authlib-injector";
    private const string InjectorJarUrl = "https://github.com/yushijinhun/authlib-injector/releases/download/v1.2.8/authlib-injector-1.2.8.jar";

    public async Task<AccountEntry> LoginAsync(string login, string password, string? totp = null, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(login) || string.IsNullOrWhiteSpace(password))
            throw new InvalidOperationException("Введите логин (ник или E-mail) и пароль Ely.by.");

        var clientToken = Guid.NewGuid().ToString("N");
        var pwd = string.IsNullOrWhiteSpace(totp) ? password : password + ":" + totp.Trim();
        using var resp = await PostAsync("authenticate", new
        {
            agent = new { name = "Minecraft", version = 1 },
            username = login.Trim(),
            password = pwd,
            clientToken,
            requestUser = true
        }, ct);
        return ParseAccount(resp, clientToken, login.Trim());
    }

    public async Task<AccountEntry> RefreshAsync(AccountEntry account, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(account.AccessToken) || string.IsNullOrWhiteSpace(account.ClientToken))
            throw new InvalidOperationException("Нет данных для обновления сессии Ely.by. Войдите заново.");
        using var resp = await PostAsync("refresh", new
        {
            accessToken = account.AccessToken,
            clientToken = account.ClientToken,
            requestUser = true
        }, ct);
        var refreshed = ParseAccount(resp, account.ClientToken, account.Login ?? account.Username);
        refreshed.Id = account.Id;
        return refreshed;
    }

    public static async Task<string> EnsureAuthlibInjectorAsync(Action<string>? status = null, CancellationToken ct = default)
    {
        var dir = Path.Combine(AppPaths.LauncherDir, "libs");
        Directory.CreateDirectory(dir);
        var jar = Path.Combine(dir, "authlib-injector-1.2.8.jar");
        if (File.Exists(jar) && new FileInfo(jar).Length > 10000) return jar;

        status?.Invoke("Загрузка authlib-injector для Ely.by...");
        await VersionService.DownloadFileAsync(InjectorJarUrl, jar, null, null, ct);
        return jar;
    }

    public static async Task<string?> GetPrefetchedMetadataAsync(CancellationToken ct = default)
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
            var json = await http.GetStringAsync(InjectorApi, ct);
            return Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(json));
        }
        catch { return null; }
    }

    private static async Task<JsonDocument> PostAsync(string operation, object payload, CancellationToken ct)
    {
        using var resp = await Http.PostAsJsonAsync($"{Base}/{operation}", payload, ct);
        var body = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode)
        {
            string msg = $"Ely.by: {(int)resp.StatusCode}";
            try
            {
                using var err = JsonDocument.Parse(body);
                var em = err.RootElement.TryGetProperty("errorMessage", out var m) ? m.GetString() : null;
                if (!string.IsNullOrWhiteSpace(em)) msg = em!;
            }
            catch { }
            if (msg.Contains("two factor", StringComparison.OrdinalIgnoreCase))
                throw new ElyTwoFactorRequiredException();
            if (resp.StatusCode == System.Net.HttpStatusCode.TooManyRequests)
                throw new InvalidOperationException("Слишком много попыток входа. Подождите немного.");
            throw new InvalidOperationException(msg);
        }
        return JsonDocument.Parse(string.IsNullOrWhiteSpace(body) ? "{}" : body);
    }

    private static AccountEntry ParseAccount(JsonDocument doc, string clientToken, string login)
    {
        using (doc)
        {
            var root = doc.RootElement;
            var profile = root.TryGetProperty("selectedProfile", out var sp) && sp.ValueKind == JsonValueKind.Object
                ? sp
                : root.TryGetProperty("availableProfiles", out var ap) && ap.ValueKind == JsonValueKind.Array && ap.GetArrayLength() > 0
                    ? ap[0] : default;
            if (profile.ValueKind != JsonValueKind.Object)
                throw new InvalidOperationException("Ely.by не вернул игровой профиль.");

            var token = root.GetProperty("accessToken").GetString();
            var name = profile.TryGetProperty("name", out var n) ? n.GetString() : null;
            var uuid = profile.TryGetProperty("id", out var id) ? id.GetString() : null;
            if (string.IsNullOrWhiteSpace(token) || string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(uuid))
                throw new InvalidOperationException("Некорректный ответ Ely.by.");

            return new AccountEntry
            {
                Type = "elyby",
                Username = name!,
                Uuid = uuid!.Replace("-", ""),
                AccessToken = token!,
                ClientToken = root.TryGetProperty("clientToken", out var ct) ? ct.GetString() ?? clientToken : clientToken,
                Login = login
            };
        }
    }
}
