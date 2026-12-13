using System.Text.Json.Serialization;

namespace EnvStackUI.Core.Updates;

public sealed class UpdateCheckResult
{
    /// <summary>"up_to_date" | "update_available" | "no_releases" | "error"</summary>
    [JsonPropertyName("status")]
    public string Status { get; set; } = "up_to_date";

    [JsonPropertyName("current_version")]
    public string CurrentVersion { get; set; } = string.Empty;

    [JsonPropertyName("latest_version")]
    public string? LatestVersion { get; set; }

    [JsonPropertyName("release_name")]
    public string? ReleaseName { get; set; }

    [JsonPropertyName("release_notes")]
    public string? ReleaseNotes { get; set; }

    [JsonPropertyName("release_url")]
    public string ReleaseUrl { get; set; } = string.Empty;

    [JsonPropertyName("asset_name")]
    public string? AssetName { get; set; }

    [JsonPropertyName("asset_url")]
    public string? AssetUrl { get; set; }

    [JsonPropertyName("asset_size")]
    public long? AssetSize { get; set; }

    [JsonPropertyName("checksum_url")]
    public string? ChecksumUrl { get; set; }

    [JsonPropertyName("published_at")]
    public string? PublishedAt { get; set; }

    [JsonPropertyName("error")]
    public string? Error { get; set; }
}

public sealed class UpdateProgress
{
    public string Stage { get; set; } = "downloading";
    public long Downloaded { get; set; }
    public long? Total { get; set; }
    public long SpeedBps { get; set; }
}
