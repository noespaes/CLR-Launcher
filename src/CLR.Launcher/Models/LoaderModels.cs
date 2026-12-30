using System.Text.Json.Serialization;

namespace CLR.Launcher.Models;

public enum LoaderKind { None, Fabric, Forge, NeoForge }

public class LoaderVersion
{
    public LoaderKind Kind { get; set; }
    public string GameVersion { get; set; } = "";
    public string LoaderVersionName { get; set; } = "";
    public string ProfileId { get; set; } = "";
    public string? InstallerUrl { get; set; }

    public string DisplayName => Kind switch
    {
        LoaderKind.Fabric => $"Fabric {LoaderVersionName}",
        LoaderKind.Forge => $"Forge {LoaderVersionName}",
        LoaderKind.NeoForge => $"NeoForge {LoaderVersionName}",
        _ => "Vanilla"
    };
    public override string ToString() => DisplayName;
}

public class FabricLoaderMeta
{
    public string Version { get; set; } = "";
    public bool Stable { get; set; }
    public string Maven { get; set; } = "";
}

public class FabricInstallerMeta
{
    public string Url { get; set; } = "";
    public string Version { get; set; } = "";
    public bool Stable { get; set; }
}

public class MavenMetadata
{
    [JsonPropertyName("versioning")]
    public MavenVersioning Versioning { get; set; } = new();
}

public class MavenVersioning
{
    [JsonPropertyName("versions")]
    public MavenVersions Versions { get; set; } = new();
}

public class MavenVersions
{
    [JsonPropertyName("version")]
    public List<string> Version { get; set; } = new();
}
