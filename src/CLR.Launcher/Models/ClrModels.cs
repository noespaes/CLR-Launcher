using System.Text.Json.Serialization;

namespace CLR.Launcher.Models;

public class ClrProfile
{
    [JsonPropertyName("uuid")] public string Uuid { get; set; } = "";
    [JsonPropertyName("username")] public string Username { get; set; } = "";
    [JsonPropertyName("email")] public string? Email { get; set; }
    [JsonPropertyName("skinModel")] public string SkinModel { get; set; } = "classic";
    [JsonPropertyName("hasSkin")] public bool HasSkin { get; set; }
    [JsonPropertyName("skinUrl")] public string? SkinUrl { get; set; }
    [JsonPropertyName("createdAt")] public long CreatedAt { get; set; }
    [JsonPropertyName("lastSeen")] public long LastSeen { get; set; }
    [JsonPropertyName("playing")] public bool Playing { get; set; }
    [JsonPropertyName("server")] public string? Server { get; set; }
    [JsonPropertyName("version")] public string? Version { get; set; }
    [JsonPropertyName("friendsCount")] public int FriendsCount { get; set; }
    [JsonPropertyName("pendingCount")] public int PendingCount { get; set; }

    public string StatusText => Playing
        ? (string.IsNullOrWhiteSpace(Server) ? "🎮 В игре" : $"🎮 В игре · {Server}")
        : "В сети (лаунчер)";
    public string SkinDisplay => SkinModel == "slim" ? "Тонкий (Alex)" : "Классический (Steve)";
}

public class ClrRequest
{
    [JsonPropertyName("id")] public string Id { get; set; } = "";
    [JsonPropertyName("type")] public string Type { get; set; } = "friend"; // friend | invite
    [JsonPropertyName("from")] public string From { get; set; } = "";
    [JsonPropertyName("to")] public string To { get; set; } = "";
    [JsonPropertyName("status")] public string Status { get; set; } = "pending";
    [JsonPropertyName("created")] public long Created { get; set; }
    [JsonPropertyName("server")] public string? Server { get; set; }
    [JsonPropertyName("version")] public string? Version { get; set; }

    public string KindText => Type == "invite" ? "🎮 Приглашение играть" : "🤝 Запрос в друзья";
    public string InviteText => Type == "invite"
        ? $"Сервер: {(string.IsNullOrWhiteSpace(Server) ? "не указан" : Server)}" +
          (string.IsNullOrWhiteSpace(Version) ? "" : $" · MC {Version}")
        : "";
}

public class ClrState
{
    [JsonPropertyName("ok")] public bool Ok { get; set; }
    [JsonPropertyName("error")] public string? Error { get; set; }
    [JsonPropertyName("token")] public string? Token { get; set; }
    [JsonPropertyName("injectorUrl")] public string? InjectorUrl { get; set; }
    [JsonPropertyName("profile")] public ClrProfile? Profile { get; set; }
    [JsonPropertyName("friends")] public List<ClrProfile> Friends { get; set; } = new();
    [JsonPropertyName("requests")] public List<ClrRequest> Requests { get; set; } = new();
    [JsonPropertyName("sent")] public List<ClrRequest> Sent { get; set; } = new();
    [JsonPropertyName("users")] public List<ClrProfile> Users { get; set; } = new();
    [JsonPropertyName("message")] public string? Message { get; set; }
    [JsonPropertyName("accepted")] public bool? Accepted { get; set; }
    [JsonPropertyName("server")] public string? Server { get; set; }
    [JsonPropertyName("version")] public string? Version { get; set; }
}
