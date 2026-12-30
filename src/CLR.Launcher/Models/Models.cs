namespace CLR.Launcher.Models;

public class MinecraftVersionInfo
{
    public string Id { get; set; } = "";
    public string Type { get; set; } = ""; // release, snapshot, old_beta, old_alpha
    public string Url { get; set; } = "";
    public string ReleaseTime { get; set; } = "";
    public override string ToString() => Id;
}

public class VersionManifest
{
    public LatestVersions Latest { get; set; } = new();
    public List<MinecraftVersionInfo> Versions { get; set; } = new();
}

public class LatestVersions
{
    public string Release { get; set; } = "";
    public string Snapshot { get; set; } = "";
}

public class AccountEntry
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Type { get; set; } = "offline"; // offline | elyby | microsoft
    public string Username { get; set; } = "Player";
    public string Uuid { get; set; } = "";
    public string AccessToken { get; set; } = "0";
    public string? RefreshToken { get; set; }
    public string? ClientToken { get; set; }
    public string? Login { get; set; }

    public string DisplayType => Type switch
    {
        "clr" => "CLR",
        "elyby" => "Ely.by",
        "microsoft" => "Microsoft",
        _ => "Офлайн"
    };
    public string Badge => Type switch
    {
        "clr" => "🟣",
        "elyby" => "🟦",
        "microsoft" => "🟩",
        _ => "⬜"
    };
}

public class InstanceProfile
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Моя сборка";
    public string Prompt { get; set; } = "";
    public string GameVersion { get; set; } = "";
    public int LoaderKind { get; set; }
    public string LoaderVersionId { get; set; } = "";
    public string GameDirectory { get; set; } = "";
    public List<string> Mods { get; set; } = new();
    public DateTime CreatedAt { get; set; } = DateTime.Now;
}

public class LauncherSettings
{
    public string PlayerName { get; set; } = "Player";
    public string JavaPath { get; set; } = "";
    public string GameDirectory { get; set; } = "";
    public int MaxMemoryMb { get; set; } = 4096;
    public int MinMemoryMb { get; set; } = 1024;
    public string LastVersionId { get; set; } = "";
    public bool ShowSnapshots { get; set; } = false;
    public bool ShowOldVersions { get; set; } = false;
    public string AuthMode { get; set; } = "offline"; // offline | clr | elyby | microsoft
    public string? MsAccessToken { get; set; }
    public string? MsRefreshToken { get; set; }
    public string? MsUuid { get; set; }
    public string? MsUsername { get; set; }
    public string? MsClientId { get; set; }
    public string? ElyAccessToken { get; set; }
    public string? ElyClientToken { get; set; }
    public string? ElyUuid { get; set; }
    public string? ElyUsername { get; set; }
    public string? ElyLogin { get; set; }

    public List<AccountEntry> Accounts { get; set; } = new();
    public string ActiveAccountId { get; set; } = "";
    public List<InstanceProfile> Instances { get; set; } = new();
    public string ActiveInstanceId { get; set; } = "";
    public bool FpsBoostEnabled { get; set; } = false;
    public bool ClrVisualsEnabled { get; set; } = true;
    public bool ClrVisualsAurora { get; set; } = true;
    public bool ClrVisualsParticles { get; set; } = true;
    public bool ClrVisualsFrame { get; set; } = true;
    public bool ClrVisualsVignette { get; set; } = true;
    public bool ClrVisualsHud { get; set; } = true;
    public double ClrVisualsIntensity { get; set; } = 0.75;
    public bool SetupCompleted { get; set; } = false;
    public int LoaderKindIndex { get; set; } = 0;
    public int LaunchCount { get; set; } = 0;
    public List<string> VisitedPages { get; set; } = new();
    public Dictionary<string, string> Achievements { get; set; } = new();

    // CLR account (avok4dostudio.ru) — skins, friends and invites
    public string? ClrToken { get; set; }
    public string? ClrUsername { get; set; }
    public string? ClrUuid { get; set; }
    public string? ClrSkinModel { get; set; }
    public string? ClrSkinUrl { get; set; }
    public bool ClrHasSkin { get; set; }
    public string ClrServer { get; set; } = "";
}

public class AuthSession
{
    public string Username { get; set; } = "Player";
    public string Uuid { get; set; } = "";
    public string AccessToken { get; set; } = "0";
    public string UserType { get; set; } = "legacy"; // legacy | msa | mojang
    public bool IsMicrosoft { get; set; }
    public string AuthProvider { get; set; } = "offline"; // offline | elyby | microsoft
    public string? RefreshToken { get; set; }
    public string? ClientToken { get; set; }
}
