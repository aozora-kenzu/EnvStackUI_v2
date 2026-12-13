using System.Text.Json.Serialization;

namespace EnvStackUI.Core.Config;

public sealed class PortConfig
{
    [JsonPropertyName("nginx_http")]
    public int NginxHttp { get; set; } = 80;

    [JsonPropertyName("nginx_https")]
    public int NginxHttps { get; set; } = 443;

    [JsonPropertyName("apache_http")]
    public int ApacheHttp { get; set; } = 80;

    [JsonPropertyName("apache_https")]
    public int ApacheHttps { get; set; } = 443;

    [JsonPropertyName("php_cgi")]
    public int PhpCgi { get; set; } = 9000;

    [JsonPropertyName("mysql")]
    public int Mysql { get; set; } = 3306;

    [JsonPropertyName("postgres")]
    public int Postgres { get; set; } = 5432;

    [JsonPropertyName("redis")]
    public int Redis { get; set; } = 6379;

    [JsonPropertyName("mailpit_smtp")]
    public int MailpitSmtp { get; set; } = 1025;

    [JsonPropertyName("mailpit_http")]
    public int MailpitHttp { get; set; } = 8025;

    public PortConfig Clone() => new()
    {
        NginxHttp = NginxHttp,
        NginxHttps = NginxHttps,
        ApacheHttp = ApacheHttp,
        ApacheHttps = ApacheHttps,
        PhpCgi = PhpCgi,
        Mysql = Mysql,
        Postgres = Postgres,
        Redis = Redis,
        MailpitSmtp = MailpitSmtp,
        MailpitHttp = MailpitHttp
    };
}

public sealed class AppConfig
{
    [JsonPropertyName("font_scale")]
    public string FontScale { get; set; } = "default";

    [JsonPropertyName("www_root")]
    public string? WwwRoot { get; set; }

    [JsonPropertyName("tld")]
    public string Tld { get; set; } = "test";

    [JsonPropertyName("auto_vhost")]
    public bool AutoVhost { get; set; } = true;

    [JsonPropertyName("auto_ssl")]
    public bool AutoSsl { get; set; } = true;

    [JsonPropertyName("minimize_to_tray")]
    public bool MinimizeToTray { get; set; } = true;

    [JsonPropertyName("start_on_launch")]
    public bool StartOnLaunch { get; set; }

    [JsonPropertyName("mailpit_notifications")]
    public bool MailpitNotifications { get; set; } = true;

    [JsonPropertyName("ports")]
    public PortConfig Ports { get; set; } = new();

    [JsonPropertyName("active_versions")]
    public Dictionary<string, string> ActiveVersions { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    [JsonPropertyName("external_bin_roots")]
    public List<string> ExternalBinRoots { get; set; } = [];

    [JsonPropertyName("terminal_profile")]
    public string TerminalProfile { get; set; } = "wt";

    [JsonPropertyName("db_client_path")]
    public string? DbClientPath { get; set; }

    [JsonPropertyName("github_repo")]
    public string GitHubRepo { get; set; } = PortablePaths.DefaultGitHubRepo;

    [JsonPropertyName("auto_check_updates")]
    public bool AutoCheckUpdates { get; set; } = true;

    [JsonPropertyName("user_path_entries")]
    public List<string> UserPathEntries { get; set; } = [];

    [JsonPropertyName("default_site_seeded")]
    public bool DefaultSiteSeeded { get; set; }

    [JsonPropertyName("linked_sites")]
    public List<string> LinkedSites { get; set; } = [];

    [JsonPropertyName("wildcard_dns_enabled")]
    public bool WildcardDnsEnabled { get; set; }

    [JsonPropertyName("site_php_versions")]
    public Dictionary<string, string> SitePhpVersions { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    [JsonPropertyName("active_web_server")]
    public string ActiveWebServer { get; set; } = string.Empty;

    [JsonPropertyName("enabled_services")]
    public List<string>? EnabledServices { get; set; }

    [JsonPropertyName("sidebar_collapsed")]
    public bool SidebarCollapsed { get; set; }

    public AppConfig Clone() => new()
    {
        FontScale = FontScale,
        WwwRoot = WwwRoot,
        Tld = Tld,
        AutoVhost = AutoVhost,
        AutoSsl = AutoSsl,
        MinimizeToTray = MinimizeToTray,
        StartOnLaunch = StartOnLaunch,
        MailpitNotifications = MailpitNotifications,
        Ports = Ports.Clone(),
        ActiveVersions = new Dictionary<string, string>(ActiveVersions, StringComparer.OrdinalIgnoreCase),
        ExternalBinRoots = [.. ExternalBinRoots],
        TerminalProfile = TerminalProfile,
        DbClientPath = DbClientPath,
        GitHubRepo = GitHubRepo,
        AutoCheckUpdates = AutoCheckUpdates,
        UserPathEntries = [.. UserPathEntries],
        DefaultSiteSeeded = DefaultSiteSeeded,
        LinkedSites = [.. LinkedSites],
        WildcardDnsEnabled = WildcardDnsEnabled,
        SitePhpVersions = new Dictionary<string, string>(SitePhpVersions, StringComparer.OrdinalIgnoreCase),
        ActiveWebServer = ActiveWebServer,
        EnabledServices = EnabledServices is null ? null : [.. EnabledServices],
        SidebarCollapsed = SidebarCollapsed
    };
}

public sealed class WindowStateData
{
    [JsonPropertyName("x")]
    public int X { get; set; }

    [JsonPropertyName("y")]
    public int Y { get; set; }

    [JsonPropertyName("width")]
    public double Width { get; set; } = 1220;

    [JsonPropertyName("height")]
    public double Height { get; set; } = 780;

    [JsonPropertyName("is_maximized")]
    public bool IsMaximized { get; set; }

    [JsonPropertyName("has_position")]
    public bool HasPosition { get; set; }
}
