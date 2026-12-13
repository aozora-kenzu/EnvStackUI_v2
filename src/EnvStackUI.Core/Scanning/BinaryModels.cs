using System.Text.Json.Serialization;

namespace EnvStackUI.Core.Scanning;

public sealed class BinaryItem
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("kind")]
    public string Kind { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("version")]
    public string Version { get; set; } = string.Empty;

    /// <summary>"portable" atau "external"</summary>
    [JsonPropertyName("source")]
    public string Source { get; set; } = "portable";

    [JsonPropertyName("root_dir")]
    public string RootDir { get; set; } = string.Empty;

    [JsonPropertyName("exe_path")]
    public string ExePath { get; set; } = string.Empty;

    [JsonPropertyName("bin_dir")]
    public string BinDir { get; set; } = string.Empty;

    [JsonPropertyName("variant")]
    public string? Variant { get; set; }

    public string DisplayLabel => string.IsNullOrWhiteSpace(Variant)
        ? $"{Version} [{Source}]"
        : $"{Version} ({Variant}) [{Source}]";

    public override string ToString() => DisplayLabel;
}

public sealed class ExternalDbClient
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("exe_path")]
    public string ExePath { get; set; } = string.Empty;
}

public sealed class Inventory
{
    [JsonPropertyName("binaries")]
    public SortedDictionary<string, List<BinaryItem>> Binaries { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    [JsonPropertyName("active_versions")]
    public Dictionary<string, string> ActiveVersions { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    [JsonPropertyName("detected_db_clients")]
    public List<ExternalDbClient> DetectedDbClients { get; set; } = [];
}
