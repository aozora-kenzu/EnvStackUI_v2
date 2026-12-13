using System.Text.Json.Serialization;

namespace EnvStackUI.Core.Packages;

public sealed class OnlineVersionItem
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("kind")]
    public string Kind { get; set; } = string.Empty;

    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("version")]
    public string Version { get; set; } = string.Empty;

    [JsonPropertyName("variant")]
    public string? Variant { get; set; }

    [JsonPropertyName("url")]
    public string Url { get; set; } = string.Empty;

    /// <summary>"zip" | "tar.gz" | "phar" | "php-single" | "7z-sfx"</summary>
    [JsonPropertyName("archive_type")]
    public string ArchiveType { get; set; } = "zip";

    [JsonPropertyName("target_folder")]
    public string TargetFolder { get; set; } = string.Empty;

    [JsonPropertyName("source_label")]
    public string SourceLabel { get; set; } = string.Empty;

    [JsonPropertyName("size_bytes")]
    public long? SizeBytes { get; set; }

    [JsonPropertyName("size_label")]
    public string? SizeLabel { get; set; }

    [JsonPropertyName("tags")]
    public List<string> Tags { get; set; } = [];
}

public sealed class DownloadProgress
{
    [JsonPropertyName("package_id")]
    public string PackageId { get; set; } = string.Empty;

    /// <summary>"downloading" | "extracting" | "done" | "error"</summary>
    [JsonPropertyName("stage")]
    public string Stage { get; set; } = "downloading";

    [JsonPropertyName("downloaded")]
    public long Downloaded { get; set; }

    [JsonPropertyName("total")]
    public long? Total { get; set; }

    [JsonPropertyName("speed_bps")]
    public long SpeedBps { get; set; }

    [JsonPropertyName("eta_seconds")]
    public long? EtaSeconds { get; set; }

    [JsonPropertyName("message")]
    public string? Message { get; set; }
}

public sealed class CachedCategory
{
    [JsonPropertyName("fetched_at")]
    public long FetchedAt { get; set; }

    [JsonPropertyName("items")]
    public List<OnlineVersionItem> Items { get; set; } = [];
}
