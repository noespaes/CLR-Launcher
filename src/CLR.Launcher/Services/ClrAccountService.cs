using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using CLR.Launcher.Models;

namespace CLR.Launcher.Services;

/// <summary>CLR account API on avok4dostudio.ru (registration, skins, friends, invites).</summary>
public class ClrAccountService
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };
    public const string Base = "https://avok4dostudio.ru/clr";
    public const string InjectorApi = Base + "/api/yggdrasil";
    private static readonly JsonSerializerOptions Opts = new() { PropertyNameCaseInsensitive = true };

    public Task<ClrState> RegisterAsync(string username, string password, string? email = null, CancellationToken ct = default)
        => CallAsync("register", new { username, password, email = email ?? "" }, null, ct);

    public Task<ClrState> LoginAsync(string username, string password, CancellationToken ct = default)
        => CallAsync("login", new { username, password }, null, ct);

    public Task<ClrState> MeAsync(string token, CancellationToken ct = default)
        => CallAsync("me", new { }, token, ct);

    public Task<ClrState> HeartbeatAsync(string token, bool playing, string? server, string? version, CancellationToken ct = default)
        => CallAsync("heartbeat", new { playing, server = server ?? "", version = version ?? "" }, token, ct);

    public Task<ClrState> SetSkinAsync(string token, byte[]? png, bool slim, CancellationToken ct = default)
        => CallAsync("set_skin", new
        {
            pngBase64 = png == null ? "" : Convert.ToBase64String(png),
            skinModel = slim ? "slim" : "classic"
        }, token, ct);

    public Task<ClrState> FindUsersAsync(string token, string query, CancellationToken ct = default)
        => CallAsync("find", new { query }, token, ct);

    public Task<ClrState> FriendRequestAsync(string token, string username, CancellationToken ct = default)
        => CallAsync("friend_request", new { username }, token, ct);

    public Task<ClrState> RespondFriendAsync(string token, string id, bool accept, CancellationToken ct = default)
        => CallAsync("respond_friend", new { id, accept }, token, ct);

    public Task<ClrState> RemoveFriendAsync(string token, string friendUuid, CancellationToken ct = default)
        => CallAsync("remove_friend", new { friendUuid }, token, ct);

    public Task<ClrState> InviteFriendAsync(string token, string friendUuid, string server, string version, CancellationToken ct = default)
        => CallAsync("invite_friend", new { friendUuid, server, version }, token, ct);

    public Task<ClrState> RespondInviteAsync(string token, string id, bool accept, CancellationToken ct = default)
        => CallAsync("respond_invite", new { id, accept }, token, ct);

    public Task<ClrState> CancelRequestAsync(string token, string id, CancellationToken ct = default)
        => CallAsync("cancel_request", new { id }, token, ct);

    public Task<ClrState> LogoutAsync(string token, CancellationToken ct = default)
        => CallAsync("logout", new { }, token, ct);

    private static async Task<ClrState> CallAsync(string action, object payload, string? token, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Post, $"{Base}/?action={action}");
        req.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
        if (!string.IsNullOrWhiteSpace(token))
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var resp = await Http.SendAsync(req, ct);
        var body = await resp.Content.ReadAsStringAsync(ct);
        ClrState? state;
        try { state = JsonSerializer.Deserialize<ClrState>(body, Opts); }
        catch { throw new InvalidOperationException($"CLR API: {(int)resp.StatusCode} — ответ не JSON."); }
        if (state == null) throw new InvalidOperationException("Пустой ответ CLR API.");
        if (!resp.IsSuccessStatusCode || (!state.Ok && string.IsNullOrEmpty(state.Profile?.Uuid) && action != "logout"))
            throw new InvalidOperationException(string.IsNullOrWhiteSpace(state.Error)
                ? $"CLR API: {(int)resp.StatusCode}" : state.Error);
        return state;
    }

    public static async Task<string?> GetPrefetchedMetadataAsync(CancellationToken ct = default)
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
            var json = await http.GetStringAsync(InjectorApi, ct);
            return Convert.ToBase64String(Encoding.UTF8.GetBytes(json));
        }
        catch { return null; }
    }
}
