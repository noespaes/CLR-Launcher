using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using CLR.Launcher.Models;

namespace CLR.Launcher.Auth;

public class MicrosoftAuthService
{
    private static readonly HttpClient Http = new();

    // Public client ID for device code flow. Replace with your own Azure App (Mobile/Desktop, public client) if needed.
    // This is intentionally left as a clearly configurable value.
    public string ClientId { get; set; } = "00000000-0000-0000-0000-000000000000";
    public string Scope { get; set; } = "XboxLive.signin offline_access";

    public record DeviceCodeInfo(string DeviceCode, string UserCode, string VerificationUri, int Interval, int ExpiresIn);

    public async Task<DeviceCodeInfo> StartDeviceCodeAsync(CancellationToken ct = default)
    {
        EnsureClientId();
        var content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["client_id"] = ClientId,
            ["scope"] = Scope
        });
        var resp = await Http.PostAsync("https://login.microsoftonline.com/consumers/oauth2/v2.0/devicecode", content, ct);
        var json = await ReadJson(resp, ct);
        EnsureSuccess(resp, json);
        return new DeviceCodeInfo(
            json["device_code"]!.ToString(),
            json["user_code"]!.ToString(),
            (json["verification_uri"]?.ToString() ?? json["verification_url"]?.ToString() ?? "https://microsoft.com/link"),
            json["interval"]?.GetValue<int>() ?? 5,
            json["expires_in"]?.GetValue<int>() ?? 900
        );
    }

    public async Task<AuthSession> CompleteDeviceCodeAsync(DeviceCodeInfo device, Action<string>? status = null, CancellationToken ct = default)
    {
        EnsureClientId();
        var token = await PollForTokenAsync(device, status, ct);
        status?.Invoke("Вход в Xbox Live...");
        return await AuthenticateWithMinecraftAsync(token.AccessToken, token.RefreshToken, status, ct);
    }

    public async Task<AuthSession> RefreshAsync(string refreshToken, Action<string>? status = null, CancellationToken ct = default)
    {
        EnsureClientId();
        status?.Invoke("Обновление токена Microsoft...");
        var content = new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["client_id"] = ClientId,
            ["grant_type"] = "refresh_token",
            ["refresh_token"] = refreshToken,
            ["scope"] = Scope
        });
        var resp = await Http.PostAsync("https://login.microsoftonline.com/consumers/oauth2/v2.0/token", content, ct);
        var json = await ReadJson(resp, ct);
        EnsureSuccess(resp, json);
        var access = json["access_token"]!.ToString();
        var refresh = json["refresh_token"]?.ToString() ?? refreshToken;
        status?.Invoke("Вход в Xbox Live...");
        return await AuthenticateWithMinecraftAsync(access, refresh, status, ct);
    }

    private async Task<(string AccessToken, string RefreshToken)> PollForTokenAsync(DeviceCodeInfo device, Action<string>? status, CancellationToken ct)
    {
        var interval = TimeSpan.FromSeconds(Math.Max(2, device.Interval));
        var deadline = DateTimeOffset.UtcNow.AddSeconds(device.ExpiresIn);
        while (DateTimeOffset.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();
            await Task.Delay(interval, ct);
            var content = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "urn:ietf:params:oauth:grant-type:device_code",
                ["client_id"] = ClientId,
                ["device_code"] = device.DeviceCode
            });
            var resp = await Http.PostAsync("https://login.microsoftonline.com/consumers/oauth2/v2.0/token", content, ct);
            var json = await ReadJson(resp, ct);

            if (resp.IsSuccessStatusCode)
            {
                return (json["access_token"]!.ToString(), json["refresh_token"]?.ToString() ?? "");
            }

            var err = json["error"]?.ToString();
            if (err == "authorization_pending") { status?.Invoke("Ожидание подтверждения входа..."); continue; }
            if (err == "slow_down") { interval += TimeSpan.FromSeconds(2); continue; }
            if (err == "authorization_declined") throw new InvalidOperationException("Вход отклонён пользователем.");
            if (err == "expired_token") throw new InvalidOperationException("Код истёк. Попробуйте снова.");
            throw new InvalidOperationException($"Ошибка авторизации: {err} {json["error_description"]}");
        }
        throw new InvalidOperationException("Время ожидания входа истекло.");
    }

    private async Task<AuthSession> AuthenticateWithMinecraftAsync(string msAccessToken, string msRefreshToken, Action<string>? status, CancellationToken ct)
    {
        // 1. Xbox Live
        status?.Invoke("Авторизация Xbox Live...");
        var xblPayload = new JsonObject
        {
            ["Properties"] = new JsonObject
            {
                ["AuthMethod"] = "RPS",
                ["SiteName"] = "user.auth.xboxlive.com",
                ["RpsTicket"] = $"d={msAccessToken}"
            },
            ["RelyingParty"] = "http://auth.xboxlive.com",
            ["TokenType"] = "JWT"
        };
        var xblJson = await PostJson("https://user.auth.xboxlive.com/user/authenticate", xblPayload, ct);
        var xblToken = xblJson["Token"]!.ToString();
        var uhs = xblJson["DisplayClaims"]?["xui"]?[0]?["uhs"]?.ToString() ?? throw new InvalidOperationException("Xbox Live: нет uhs.");

        // 2. XSTS
        status?.Invoke("Получение XSTS токена...");
        var xstsPayload = new JsonObject
        {
            ["Properties"] = new JsonObject
            {
                ["SandboxId"] = "RETAIL",
                ["UserTokens"] = new JsonArray(xblToken)
            },
            ["RelyingParty"] = "rp://api.minecraftservices.com/",
            ["TokenType"] = "JWT"
        };
        var xstsResp = await Http.PostAsync("https://xsts.auth.xboxlive.com/xsts/authorize",
            new StringContent(xstsPayload.ToJsonString(), Encoding.UTF8, "application/json"), ct);
        var xstsJson = await ReadJson(xstsResp, ct);
        if (!xstsResp.IsSuccessStatusCode)
        {
            var xerr = xstsJson["XErr"]?.ToString();
            var hint = xerr switch
            {
                "2148916233" => "У аккаунта нет Xbox профиля. Создайте его на xbox.com.",
                "2148916238" => "Аккаунт несовершеннолетнего. Нужна семья Microsoft.",
                _ => $"XSTS ошибка {xerr}."
            };
            throw new InvalidOperationException(hint);
        }
        var xstsToken = xstsJson["Token"]!.ToString();

        // 3. Minecraft login
        status?.Invoke("Вход в Minecraft Services...");
        var mcPayload = new JsonObject { ["identityToken"] = $"XBL3.0 x={uhs};{xstsToken}" };
        var mcJson = await PostJson("https://api.minecraftservices.com/authentication/login_with_xbox", mcPayload, ct);
        var mcAccess = mcJson["access_token"]!.ToString();

        // 4. Check ownership
        status?.Invoke("Проверка лицензии...");
        using (var req = new HttpRequestMessage(HttpMethod.Get, "https://api.minecraftservices.com/entitlements/mcstore"))
        {
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", mcAccess);
            var entResp = await Http.SendAsync(req, ct);
            var entJson = await ReadJson(entResp, ct);
            // not strictly blocking - some accounts return empty but still work; just logically continue
        }

        // 5. Profile
        status?.Invoke("Получение профиля Minecraft...");
        using var profReq = new HttpRequestMessage(HttpMethod.Get, "https://api.minecraftservices.com/minecraft/profile");
        profReq.Headers.Authorization = new AuthenticationHeaderValue("Bearer", mcAccess);
        var profResp = await Http.SendAsync(profReq, ct);
        var profJson = await ReadJson(profResp, ct);
        if (!profResp.IsSuccessStatusCode)
        {
            var err = profJson["error"]?.ToString();
            if (profResp.StatusCode == System.Net.HttpStatusCode.NotFound)
                throw new InvalidOperationException("Профиль Minecraft не найден. Убедитесь, что игра куплена и профиль создан.");
            throw new InvalidOperationException($"Ошибка профиля: {err}");
        }

        var name = profJson["name"]?.ToString() ?? "Player";
        var id = profJson["id"]?.ToString() ?? "";

        return new AuthSession
        {
            Username = name,
            Uuid = id,
            AccessToken = mcAccess,
            UserType = "msa",
            IsMicrosoft = true,
            RefreshToken = msRefreshToken
        };
    }

    private void EnsureClientId()
    {
        if (string.IsNullOrWhiteSpace(ClientId) || ClientId.Contains("00000000-0000-0000-0000-000000000000"))
            throw new InvalidOperationException("Не настроен Microsoft Client ID. Укажите свой Azure App Client ID в настройках (public client).");
    }

    private static async Task<JsonNode> PostJson(string url, JsonNode payload, CancellationToken ct)
    {
        var resp = await Http.PostAsync(url, new StringContent(payload.ToJsonString(), Encoding.UTF8, "application/json"), ct);
        var json = await ReadJson(resp, ct);
        EnsureSuccess(resp, json);
        return json;
    }

    private static async Task<JsonNode> ReadJson(HttpResponseMessage resp, CancellationToken ct)
    {
        var text = await resp.Content.ReadAsStringAsync(ct);
        try { return JsonNode.Parse(text) ?? new JsonObject(); }
        catch { return new JsonObject { ["raw"] = text }; }
    }

    private static void EnsureSuccess(HttpResponseMessage resp, JsonNode json)
    {
        if (resp.IsSuccessStatusCode) return;
        var err = json["error_description"]?.ToString() ?? json["error"]?.ToString() ?? json["errorMessage"]?.ToString() ?? resp.ReasonPhrase;
        throw new InvalidOperationException($"HTTP {(int)resp.StatusCode}: {err}");
    }
}

public static class OfflineAuth
{
    public static AuthSession Create(string username)
    {
        var name = string.IsNullOrWhiteSpace(username) ? "Player" : username.Trim();
        // deterministic offline UUID (like some launchers)
        var bytes = System.Security.Cryptography.MD5.HashData(Encoding.UTF8.GetBytes("OfflinePlayer:" + name));
        var uuid = new Guid(bytes).ToString("N");
        return new AuthSession
        {
            Username = name,
            Uuid = uuid,
            AccessToken = "0",
            UserType = "legacy",
            IsMicrosoft = false
        };
    }
}

