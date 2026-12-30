using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace CLR.Launcher.Models;

public class VersionDetails
{
    public string Id { get; set; } = "";
    public string? InheritsFrom { get; set; }
    public string? Jar { get; set; }
    public string MainClass { get; set; } = "";
    public string? MinecraftArguments { get; set; } // old format
    public ArgumentsBlock? Arguments { get; set; }   // new format
    public AssetIndexRef? AssetIndex { get; set; }
    public string? Assets { get; set; }
    public DownloadsBlock? Downloads { get; set; }
    public List<LibraryItem> Libraries { get; set; } = new();
    public JsonNode? Logging { get; set; }
    public string? Type { get; set; }
}

public class ArgumentsBlock
{
    public List<JsonNode> Game { get; set; } = new();
    public List<JsonNode> Jvm { get; set; } = new();
}

public class AssetIndexRef
{
    public string Id { get; set; } = "";
    public string Sha1 { get; set; } = "";
    public long Size { get; set; }
    public long TotalSize { get; set; }
    public string Url { get; set; } = "";
}

public class DownloadsBlock
{
    public DownloadFile? Client { get; set; }
    public DownloadFile? Server { get; set; }
}

public class DownloadFile
{
    public string Sha1 { get; set; } = "";
    public long Size { get; set; }
    public string Url { get; set; } = "";
}

public class LibraryItem
{
    public string Name { get; set; } = "";
    public string? Url { get; set; } // custom maven base (Fabric/Forge)
    public string? Sha1 { get; set; }
    public string? Sha256 { get; set; }
    public string? Md5 { get; set; }
    public LibraryDownloads? Downloads { get; set; }
    public List<LibraryRule>? Rules { get; set; }
    public Dictionary<string, string>? Natives { get; set; }
    public LibraryExtract? Extract { get; set; }
}

public class LibraryDownloads
{
    public DownloadFile? Artifact { get; set; }
    public Dictionary<string, DownloadFile>? Classifiers { get; set; }
}

public class LibraryRule
{
    public string Action { get; set; } = ""; // allow / disallow
    public RuleOs? Os { get; set; }
}

public class RuleOs
{
    public string? Name { get; set; }
    public string? Arch { get; set; }
    public string? Version { get; set; }
}

public class LibraryExtract
{
    public List<string>? Exclude { get; set; }
}

public class AssetIndexData
{
    public Dictionary<string, AssetObject> Objects { get; set; } = new();
}

public class AssetObject
{
    public string Hash { get; set; } = "";
    public long Size { get; set; }
}
