using System.Text.Json.Serialization;

namespace EnvStackUI.Core.Services;

public sealed class ServiceStatus
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    [JsonPropertyName("label")]
    public string Label { get; set; } = string.Empty;

    /// <summary>"stopped" | "starting" | "running" | "error"</summary>
    [JsonPropertyName("state")]
    public string State { get; set; } = "stopped";

    [JsonPropertyName("port")]
    public int Port { get; set; }

    [JsonPropertyName("secondary_port")]
    public int? SecondaryPort { get; set; }

    [JsonPropertyName("pid")]
    public int? Pid { get; set; }

    [JsonPropertyName("version")]
    public string? Version { get; set; }

    [JsonPropertyName("source")]
    public string? Source { get; set; }

    [JsonPropertyName("installed")]
    public bool Installed { get; set; }

    [JsonPropertyName("last_error")]
    public string? LastError { get; set; }
}

public sealed class PhpExtensionItem
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("dll_name")]
    public string DllName { get; set; } = string.Empty;

    [JsonPropertyName("is_zend")]
    public bool IsZend { get; set; }

    [JsonPropertyName("enabled")]
    public bool Enabled { get; set; }
}

public sealed class PhpExtensionsPayload
{
    [JsonPropertyName("ini_path")]
    public string IniPath { get; set; } = string.Empty;

    [JsonPropertyName("php_version")]
    public string PhpVersion { get; set; } = string.Empty;

    [JsonPropertyName("ext_dir")]
    public string ExtDir { get; set; } = string.Empty;

    [JsonPropertyName("xdebug_available")]
    public bool XdebugAvailable { get; set; }

    [JsonPropertyName("xdebug_enabled")]
    public bool XdebugEnabled { get; set; }

    [JsonPropertyName("xdebug_port")]
    public int XdebugPort { get; set; } = 9003;

    [JsonPropertyName("extensions")]
    public List<PhpExtensionItem> Extensions { get; set; } = [];
}
