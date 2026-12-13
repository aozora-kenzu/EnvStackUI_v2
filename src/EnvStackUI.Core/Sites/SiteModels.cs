using System.Text.Json.Serialization;

namespace EnvStackUI.Core.Sites;

public sealed class SiteInfo
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("domain")]
    public string Domain { get; set; } = string.Empty;

    [JsonPropertyName("path")]
    public string Path { get; set; } = string.Empty;

    [JsonPropertyName("doc_root")]
    public string DocRoot { get; set; } = string.Empty;

    [JsonPropertyName("framework")]
    public string Framework { get; set; } = "Static";

    [JsonPropertyName("has_ssl")]
    public bool HasSsl { get; set; }

    [JsonPropertyName("is_linked")]
    public bool IsLinked { get; set; }

    [JsonPropertyName("http_url")]
    public string HttpUrl { get; set; } = string.Empty;

    [JsonPropertyName("https_url")]
    public string HttpsUrl { get; set; } = string.Empty;

    [JsonPropertyName("php_version_id")]
    public string? PhpVersionId { get; set; }

    [JsonPropertyName("php_version_label")]
    public string? PhpVersionLabel { get; set; }

    [JsonPropertyName("php_cgi_port")]
    public int PhpCgiPort { get; set; } = 9000;
}

public sealed class HostsSyncStatus
{
    [JsonPropertyName("in_sync")]
    public bool InSync { get; set; }

    [JsonPropertyName("needs_uac")]
    public bool NeedsUac { get; set; }

    [JsonPropertyName("pending_add")]
    public List<string> PendingAdd { get; set; } = [];

    [JsonPropertyName("pending_remove")]
    public List<string> PendingRemove { get; set; } = [];

    [JsonPropertyName("managed_domains")]
    public List<string> ManagedDomains { get; set; } = [];
}

public sealed class VhostConfigs
{
    [JsonPropertyName("domain")]
    public string Domain { get; set; } = string.Empty;

    [JsonPropertyName("nginx_conf")]
    public string NginxConf { get; set; } = string.Empty;

    [JsonPropertyName("apache_conf")]
    public string ApacheConf { get; set; } = string.Empty;
}
