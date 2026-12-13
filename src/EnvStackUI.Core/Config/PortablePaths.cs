using System.Text.RegularExpressions;

namespace EnvStackUI.Core.Config;

/// <summary>
/// Menyimpan seluruh jalur direktori portable EnvStackUI relatif terhadap lokasi executable.
/// Seluruh data, konfigurasi, cache, state jendela, database, dan log disimpan di folder data/.
/// </summary>
public sealed class PortablePaths
{
    public const string AppVersion = "2.0.1";
    public const string DefaultGitHubRepo = "aozora-kenzu/EnvStackUI_v2";

    public static readonly string[] AllBinaryKinds =
    [
        "nginx", "apache", "php", "mysql", "postgres", "redis",
        "mailpit", "node", "composer", "git", "python", "go"
    ];

    public static readonly string[] OptionalServices =
    [
        "mysql", "postgres", "redis", "mailpit"
    ];

    public string Root { get; }
    public string Bin { get; }
    public string Etc { get; }
    public string EtcNginx { get; }
    public string EtcNginxSites { get; }
    public string EtcApache { get; }
    public string EtcApacheSites { get; }
    public string EtcPhp { get; }
    public string EtcMysql { get; }
    public string EtcPostgres { get; }
    public string EtcRedis { get; }
    public string EtcSsl { get; }
    public string EtcSslCerts { get; }
    public string WwwDefault { get; }
    public string Data { get; }
    public string DataCache { get; }
    public string DataMysql { get; }
    public string DataPostgres { get; }
    public string DataRedis { get; }
    public string Logs { get; }
    public string Tmp { get; }
    public string TmpUpdates { get; }
    public string Usr { get; }
    public string UsrAdminer { get; }
    public string ConfigFile { get; }
    public string WindowStateFile { get; }
    public string PackagesCacheFile { get; }

    private PortablePaths(string root)
    {
        Root = Path.GetFullPath(root);
        Bin = Path.Combine(Root, "bin");
        Etc = Path.Combine(Root, "etc");
        EtcNginx = Path.Combine(Etc, "nginx");
        EtcNginxSites = Path.Combine(EtcNginx, "sites-enabled");
        EtcApache = Path.Combine(Etc, "apache");
        EtcApacheSites = Path.Combine(EtcApache, "sites-enabled");
        EtcPhp = Path.Combine(Etc, "php");
        EtcMysql = Path.Combine(Etc, "mysql");
        EtcPostgres = Path.Combine(Etc, "postgres");
        EtcRedis = Path.Combine(Etc, "redis");
        EtcSsl = Path.Combine(Etc, "ssl");
        EtcSslCerts = Path.Combine(EtcSsl, "certs");
        WwwDefault = Path.Combine(Root, "www");

        // Seluruh data aplikasi portable dipusatkan di folder data/ di sebelah executable
        Data = Path.Combine(Root, "data");
        DataCache = Path.Combine(Data, "cache");
        DataMysql = Path.Combine(Data, "mysql");
        DataPostgres = Path.Combine(Data, "postgres");
        DataRedis = Path.Combine(Data, "redis");
        Logs = Path.Combine(Data, "logs");
        ConfigFile = Path.Combine(Data, "envstack.json");
        WindowStateFile = Path.Combine(Data, "window-state.json");
        PackagesCacheFile = Path.Combine(DataCache, "packages_cache.json");

        Tmp = Path.Combine(Root, "tmp");
        TmpUpdates = Path.Combine(Tmp, "updates");
        Usr = Path.Combine(Root, "usr");
        UsrAdminer = Path.Combine(Usr, "adminer");
    }

    public static PortablePaths FromRoot(string root) => new(root);

    public static PortablePaths Resolve()
    {
        var customRoot = Environment.GetEnvironmentVariable("ENVSTACK_ROOT");
        if (!string.IsNullOrWhiteSpace(customRoot))
        {
            return new PortablePaths(customRoot.Trim());
        }

        var baseDir = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

#if DEBUG
        // Saat berjalan di mode Debug (bin/Debug/net10.0-windows), gunakan .portable_dev di root repo
        var probe = new DirectoryInfo(baseDir);
        while (probe is not null)
        {
            if (File.Exists(Path.Combine(probe.FullName, "EnvStackUI.slnx")))
            {
                return new PortablePaths(Path.Combine(probe.FullName, ".portable_dev"));
            }
            probe = probe.Parent;
        }
#endif

        return new PortablePaths(baseDir);
    }

    public void EnsureDirectories()
    {
        string[] dirs =
        [
            Root, Bin, Etc, EtcNginx, EtcNginxSites, EtcApache, EtcApacheSites,
            EtcPhp, EtcMysql, EtcPostgres, EtcRedis, EtcSsl, EtcSslCerts,
            WwwDefault, Data, DataCache, DataMysql, DataPostgres, DataRedis,
            Logs, Tmp, TmpUpdates, Usr, UsrAdminer
        ];

        foreach (var dir in dirs)
        {
            Directory.CreateDirectory(dir);
        }

        foreach (var kind in AllBinaryKinds)
        {
            Directory.CreateDirectory(Path.Combine(Bin, kind));
        }
    }

    public string ActiveWwwRoot(AppConfig config)
    {
        if (!string.IsNullOrWhiteSpace(config.WwwRoot))
        {
            return config.WwwRoot.Trim();
        }
        return WwwDefault;
    }

    /// <summary>
    /// Menormalisasi path Windows ke forward-slash untuk konfigurasi Nginx, Apache, MariaDB, dan PostgreSQL.
    /// </summary>
    public static string SlashPath(string path)
    {
        var s = path.Replace('\\', '/');
        if (s.StartsWith("//?/", StringComparison.Ordinal))
        {
            s = s[4..];
        }
        return s;
    }

    public static string NormalizeWebServer(string? raw)
    {
        return (raw ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "nginx" => "nginx",
            "none" => "none",
            _ => "apache"
        };
    }

    public static List<string> NormalizeEnabledServices(IEnumerable<string>? list)
    {
        if (list is null) return [];
        var set = new HashSet<string>(list.Select(s => s.Trim()), StringComparer.OrdinalIgnoreCase);
        return OptionalServices.Where(set.Contains).ToList();
    }

    public static string NormalizeFontScale(string? raw)
    {
        return (raw ?? string.Empty).Trim().ToLowerInvariant() switch
        {
            "compact" => "compact",
            "comfortable" => "comfortable",
            _ => "default"
        };
    }

    public static string NormalizeTld(string? raw)
    {
        var trimmed = (raw ?? string.Empty).Trim().TrimStart('.').ToLowerInvariant();
        var cleaned = Regex.Replace(trimmed, @"[^a-z0-9-]", "");
        return string.IsNullOrEmpty(cleaned) ? "test" : cleaned;
    }
}
