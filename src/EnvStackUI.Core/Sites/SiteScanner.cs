using System.Text;
using EnvStackUI.Core.Config;
using EnvStackUI.Core.Scanning;
using EnvStackUI.Core.Security;

namespace EnvStackUI.Core.Sites;

/// <summary>
/// Memindai situs lokal dari www/ dan linked_sites, mendeteksi framework, serta menyelesaikan PHP version pin (.envstackrc).
/// </summary>
public static class SiteScanner
{
    private const string RcFileName = ".envstackrc";

    public static string? ReadEnvStackRcPhp(string siteDir)
    {
        var rcPath = Path.Combine(siteDir, RcFileName);
        if (!File.Exists(rcPath)) return null;

        try
        {
            foreach (var line in File.ReadLines(rcPath))
            {
                var trimmed = line.Trim();
                if (string.IsNullOrEmpty(trimmed) || trimmed.StartsWith('#')) continue;
                var eq = trimmed.IndexOf('=');
                if (eq > 0)
                {
                    var key = trimmed[..eq].Trim();
                    var val = trimmed[(eq + 1)..].Trim();
                    if (key.Equals("php", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(val))
                    {
                        return val;
                    }
                }
            }
        }
        catch
        {
            // Abaikan error baca .envstackrc
        }

        return null;
    }

    public static void WriteEnvStackRcPhp(string siteDir, string? version)
    {
        var rcPath = Path.Combine(siteDir, RcFileName);
        var kept = new List<string>();
        if (File.Exists(rcPath))
        {
            foreach (var line in File.ReadAllLines(rcPath))
            {
                var trimmed = line.Trim();
                var eq = trimmed.IndexOf('=');
                if (eq > 0 && trimmed[..eq].Trim().Equals("php", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                if (!string.IsNullOrEmpty(trimmed))
                {
                    kept.Add(line);
                }
            }
        }

        var cleanVer = version?.Trim();
        if (!string.IsNullOrEmpty(cleanVer))
        {
            kept.Add($"php={cleanVer}");
        }

        if (kept.Count == 0)
        {
            if (File.Exists(rcPath))
            {
                try { File.Delete(rcPath); } catch { }
            }
        }
        else
        {
            File.WriteAllText(rcPath, string.Join("\n", kept) + "\n", new UTF8Encoding(false));
        }
    }

    public static BinaryItem? FindPhpBinaryForPin(string? pin, IReadOnlyList<BinaryItem> phpBins)
    {
        var needle = (pin ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(needle)) return null;

        return phpBins.FirstOrDefault(b => b.Id.Equals(needle, StringComparison.OrdinalIgnoreCase))
            ?? phpBins.FirstOrDefault(b => b.Version.Equals(needle, StringComparison.OrdinalIgnoreCase))
            ?? phpBins.FirstOrDefault(b => b.Name.Equals(needle, StringComparison.OrdinalIgnoreCase));
    }

    public static Dictionary<string, int> ResolvePinnedPhpPorts(AppConfig config, Inventory inventory)
    {
        var phpBins = inventory.Binaries.TryGetValue("php", out var list) ? list : [];
        config.ActiveVersions.TryGetValue("php", out var globalId);

        var uniqueIds = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var rawPin in config.SitePhpVersions.Values)
        {
            var bin = FindPhpBinaryForPin(rawPin, phpBins);
            if (bin is not null && !bin.Id.Equals(globalId, StringComparison.OrdinalIgnoreCase))
            {
                uniqueIds.Add(bin.Id);
            }
        }

        var map = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var idx = 0;
        foreach (var id in uniqueIds)
        {
            var port = config.Ports.PhpCgi + idx + 1;
            if (port <= 65535)
            {
                map[id] = port;
            }
            idx++;
        }
        return map;
    }

    public static bool SyncEnvStackRcPinsToConfig(string wwwRoot, AppConfig config, Inventory inventory)
    {
        var phpBins = inventory.Binaries.TryGetValue("php", out var list) ? list : [];
        var tld = PortablePaths.NormalizeTld(config.Tld);
        var changed = false;

        var dirs = new List<string>();
        if (Directory.Exists(wwwRoot))
        {
            try { dirs.AddRange(Directory.EnumerateDirectories(wwwRoot)); } catch { }
        }
        foreach (var linked in config.LinkedSites)
        {
            if (Directory.Exists(linked)) dirs.Add(linked);
        }

        foreach (var dir in dirs)
        {
            var folderName = Path.GetFileName(dir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            if (string.IsNullOrEmpty(folderName) || folderName.StartsWith('.')) continue;

            var label = SanitizeDomainLabel(folderName);
            if (string.IsNullOrEmpty(label)) continue;

            var domainKey = $"{label}.{tld}".ToLowerInvariant();
            if (config.SitePhpVersions.ContainsKey(domainKey)) continue;

            var rcVer = ReadEnvStackRcPhp(dir);
            if (rcVer is not null)
            {
                var bin = FindPhpBinaryForPin(rcVer, phpBins);
                if (bin is not null)
                {
                    config.SitePhpVersions[domainKey] = bin.Id;
                    changed = true;
                }
            }
        }

        return changed;
    }

    public static string SanitizeDomainLabel(string name)
    {
        var sb = new StringBuilder(name.Length);
        foreach (var c in name.ToLowerInvariant())
        {
            sb.Append(char.IsAsciiLetterOrDigit(c) || c is '-' or '.' ? c : '-');
        }
        return sb.ToString().Trim('-');
    }

    private static (string DocRoot, string Framework) DetectDocRootAndFramework(string projectDir)
    {
        var publicDir = Path.Combine(projectDir, "public");
        var webDir = Path.Combine(projectDir, "web");

        string framework;
        if (File.Exists(Path.Combine(projectDir, "artisan")))
            framework = "Laravel";
        else if (File.Exists(Path.Combine(projectDir, "wp-config.php")) || File.Exists(Path.Combine(projectDir, "wp-config-sample.php")))
            framework = "WordPress";
        else if (File.Exists(Path.Combine(projectDir, "composer.json")))
            framework = "PHP / Composer";
        else if (File.Exists(Path.Combine(projectDir, "index.php")) || File.Exists(Path.Combine(publicDir, "index.php")))
            framework = "PHP";
        else
            framework = "Static";

        var docRoot = Directory.Exists(publicDir)
            ? publicDir
            : Directory.Exists(webDir)
                ? webDir
                : projectDir;

        return (docRoot, framework);
    }

    private static string FormatPhpLabel(BinaryItem bin)
        => string.IsNullOrWhiteSpace(bin.Variant) ? bin.Version : $"{bin.Version} ({bin.Variant})";

    private static SiteInfo? BuildSiteEntry(
        string path,
        string tld,
        string sslDir,
        (int HttpPort, int HttpsPort) webPorts,
        bool isLinked,
        AppConfig config,
        IReadOnlyList<BinaryItem> phpBins,
        Dictionary<string, int> pinnedPorts)
    {
        if (!Directory.Exists(path)) return null;
        var folderName = Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        if (string.IsNullOrEmpty(folderName) || folderName.StartsWith('.')) return null;

        // Abaikan folder source repo EnvStackUI sendiri jika berada di dalam www/
        if (File.Exists(Path.Combine(path, "src-tauri", "tauri.conf.json")) ||
            File.Exists(Path.Combine(path, "EnvStackUI.slnx")))
        {
            return null;
        }

        var label = SanitizeDomainLabel(folderName);
        if (string.IsNullOrEmpty(label)) return null;

        var domain = $"{label}.{tld}";
        var (docRoot, framework) = DetectDocRootAndFramework(path);
        var hasSsl = File.Exists(LocalSslManager.SiteCertPath(sslDir, domain))
                     && File.Exists(LocalSslManager.SiteKeyPath(sslDir, domain));

        var httpUrl = webPorts.HttpPort == 80 ? $"http://{domain}" : $"http://{domain}:{webPorts.HttpPort}";
        var httpsUrl = webPorts.HttpsPort == 443 ? $"https://{domain}" : $"https://{domain}:{webPorts.HttpsPort}";

        config.SitePhpVersions.TryGetValue(domain.ToLowerInvariant(), out var pinRaw);
        pinRaw ??= ReadEnvStackRcPhp(path);

        var pinnedBin = FindPhpBinaryForPin(pinRaw, phpBins);
        string? phpVersionId = null;
        string? phpVersionLabel = null;
        var phpCgiPort = config.Ports.PhpCgi;

        if (pinnedBin is not null)
        {
            phpVersionId = pinnedBin.Id;
            phpVersionLabel = FormatPhpLabel(pinnedBin);
            if (pinnedPorts.TryGetValue(pinnedBin.Id, out var p))
            {
                phpCgiPort = p;
            }
        }

        return new SiteInfo
        {
            Name = folderName,
            Domain = domain,
            Path = path,
            DocRoot = docRoot,
            Framework = framework,
            HasSsl = hasSsl,
            IsLinked = isLinked,
            HttpUrl = httpUrl,
            HttpsUrl = httpsUrl,
            PhpVersionId = phpVersionId,
            PhpVersionLabel = phpVersionLabel,
            PhpCgiPort = phpCgiPort
        };
    }

    public static List<SiteInfo> ScanSites(
        string wwwRoot,
        AppConfig config,
        Inventory inventory,
        string sslDir,
        string portableRoot,
        (int HttpPort, int HttpsPort) webPorts)
    {
        var tld = PortablePaths.NormalizeTld(config.Tld);
        var normRoot = portableRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var phpBins = inventory.Binaries.TryGetValue("php", out var list) ? list : [];
        var pinnedPorts = ResolvePinnedPhpPorts(config, inventory);

        var sites = new List<SiteInfo>();
        var seenDomains = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (Directory.Exists(wwwRoot))
        {
            try
            {
                foreach (var dir in Directory.EnumerateDirectories(wwwRoot))
                {
                    var normDir = dir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    if (normDir.Equals(normRoot, StringComparison.OrdinalIgnoreCase)) continue;

                    var entry = BuildSiteEntry(dir, tld, sslDir, webPorts, isLinked: false, config, phpBins, pinnedPorts);
                    if (entry is not null && seenDomains.Add(entry.Domain))
                    {
                        sites.Add(entry);
                    }
                }
            }
            catch
            {
                // Abaikan error enumerasi direktori
            }
        }

        foreach (var linked in config.LinkedSites)
        {
            var entry = BuildSiteEntry(linked, tld, sslDir, webPorts, isLinked: true, config, phpBins, pinnedPorts);
            if (entry is not null && seenDomains.Add(entry.Domain))
            {
                sites.Add(entry);
            }
        }

        sites.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        return sites;
    }
}
