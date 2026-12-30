using System.Text.Json.Serialization;

namespace CLR.Launcher.Models;

public class ModrinthSearchResponse
{
    [JsonPropertyName("hits")]
    public List<ModrinthProject> Hits { get; set; } = new();
    [JsonPropertyName("total_hits")]
    public int TotalHits { get; set; }
}

public class ModrinthProject
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = "";
    [JsonPropertyName("project_id")]
    public string ProjectId { get; set; } = "";
    [JsonPropertyName("slug")]
    public string Slug { get; set; } = "";
    [JsonPropertyName("title")]
    public string Title { get; set; } = "";
    [JsonPropertyName("description")]
    public string Description { get; set; } = "";
    [JsonPropertyName("icon_url")]
    public string? IconUrl { get; set; }
    [JsonPropertyName("downloads")]
    public long Downloads { get; set; }
    [JsonPropertyName("loaders")]
    public List<string> Loaders { get; set; } = new();
    [JsonPropertyName("game_versions")]
    public List<string> Versions { get; set; } = new();
    [JsonPropertyName("project_type")]
    public string? ProjectType { get; set; }
}

public class ModrinthVersion
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = "";
    [JsonPropertyName("project_id")]
    public string ProjectId { get; set; } = "";
    [JsonPropertyName("name")]
    public string Name { get; set; } = "";
    [JsonPropertyName("version_number")]
    public string VersionNumber { get; set; } = "";
    [JsonPropertyName("version_type")]
    public string VersionType { get; set; } = "release";
    [JsonPropertyName("game_versions")]
    public List<string> GameVersions { get; set; } = new();
    [JsonPropertyName("loaders")]
    public List<string> Loaders { get; set; } = new();
    [JsonPropertyName("files")]
    public List<ModrinthFile> Files { get; set; } = new();
    [JsonPropertyName("dependencies")]
    public List<ModrinthDependency> Dependencies { get; set; } = new();
}

public class ModrinthFile
{
    [JsonPropertyName("url")]
    public string Url { get; set; } = "";
    [JsonPropertyName("filename")]
    public string Filename { get; set; } = "";
    [JsonPropertyName("size")]
    public long Size { get; set; }
    [JsonPropertyName("hashes")]
    public ModrinthHashes? Hashes { get; set; }
    [JsonPropertyName("primary")]
    public bool Primary { get; set; }
}

public class ModrinthHashes
{
    [JsonPropertyName("sha1")]
    public string? Sha1 { get; set; }
    [JsonPropertyName("sha512")]
    public string? Sha512 { get; set; }
}

public class ModrinthDependency
{
    [JsonPropertyName("project_id")]
    public string? ProjectId { get; set; }
    [JsonPropertyName("version_id")]
    public string? VersionId { get; set; }
    [JsonPropertyName("dependency_type")]
    public string? DependencyType { get; set; }
    [JsonPropertyName("file_name")]
    public string? FileName { get; set; }
}
