using EnvStackUI.Core.Config;

namespace EnvStackUI.Core.Scanning;

/// <summary>
/// Memindai seluruh binary runtime & service baik di folder portable bin/ maupun external_bin_roots.
/// </summary>
public static class BinaryScanner
{
    private static readonly HashSet<string> SkippedSubDirs = new(StringComparer.OrdinalIgnoreCase)
    {
        "bin", "cmd", "apache24", "mingw64", "usr", "etc", "lib", "tmp", "dev"
    };

    private static string[] GetKindAliases(string kind) => kind.ToLowerInvariant() switch
    {
        "nginx" => ["nginx"],
        "apache" => ["apache", "httpd"],
        "php" => ["php"],
        "mysql" => ["mysql", "mariadb"],
        "postgres" => ["postgres", "postgresql", "pgsql"],
        "redis" => ["redis", "valkey"],
        "mailpit" => ["mailpit"],
        "node" => ["node", "nodejs"],
        "composer" => ["composer"],
        "git" => ["git"],
        "python" => ["python"],
        "go" => ["go", "golang"],
        _ => []
    };

    private static string[] GetCandidateExeRelPaths(string kind) => kind.ToLowerInvariant() switch
    {
        "nginx" => ["nginx.exe"],
        "apache" => ["bin/httpd.exe", "Apache24/bin/httpd.exe", "httpd.exe"],
        "php" => ["php.exe", "php-cgi.exe"],
        "mysql" => ["bin/mysqld.exe", "bin/mariadbd.exe", "mysqld.exe", "mariadbd.exe"],
        "postgres" => ["bin/postgres.exe", "pgsql/bin/postgres.exe", "postgres.exe"],
        "redis" => ["redis-server.exe", "bin/redis-server.exe", "valkey-server.exe"],
        "mailpit" => ["mailpit.exe"],
        "node" => ["node.exe"],
        "composer" => ["composer.bat", "composer.phar"],
        "git" => ["cmd/git.exe", "bin/git.exe", "git.exe"],
        "python" => ["python.exe"],
        "go" => ["bin/go.exe", "go.exe"],
        _ => []
    };

    private static (string ExePath, string BinDir)? FindExeInDir(string dir, string kind)
    {
        foreach (var rel in GetCandidateExeRelPaths(kind))
        {
            var candidate = Path.Combine(dir, rel.Replace('/', Path.DirectorySeparatorChar));
            if (File.Exists(candidate))
            {
                var binDir = Path.GetDirectoryName(candidate) ?? dir;
                return (candidate, binDir);
            }
        }
        return null;
    }

    private static string? DetectVariant(string kind, string dir, string exePath)
    {
        return kind.ToLowerInvariant() switch
        {
            "php" => File.Exists(Path.Combine(dir, "php8apache2_4.dll"))
                     || File.Exists(Path.Combine(dir, "php7apache2_4.dll"))
                     || File.Exists(Path.Combine(dir, "php8ts.dll"))
                     || File.Exists(Path.Combine(dir, "php7ts.dll"))
                ? "TS"
                : "NTS",
            "mysql" => Path.GetFileName(exePath).Contains("mariadb", StringComparison.OrdinalIgnoreCase)
                ? "MariaDB"
                : "MySQL",
            "postgres" => "PostgreSQL",
            "redis" => Path.GetFileName(exePath).Contains("valkey", StringComparison.OrdinalIgnoreCase)
                ? "Valkey"
                : "Redis",
            _ => null
        };
    }

    public static string CleanVersionLabel(string dirName, string kind)
    {
        string[] prefixes =
        [
            $"{kind}-", "httpd-", "node-", "mariadb-", "mysql-",
            "postgresql-", "postgres-", "redis-", "valkey-", "php-"
        ];

        foreach (var prefix in prefixes)
        {
            if (dirName.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && dirName.Length > prefix.Length)
            {
                return dirName[prefix.Length..];
            }
        }
        return dirName;
    }

    private static void ScanKindRoot(
        string kind,
        string catDir,
        string source,
        List<BinaryItem> items,
        HashSet<string> seenIds)
    {
        if (!Directory.Exists(catDir)) return;

        // 1. Cek instalasi flat di root kategori
        var flatHit = FindExeInDir(catDir, kind);
        if (flatHit is not null)
        {
            var id = catDir;
            if (seenIds.Add(id))
            {
                var name = Path.GetFileName(catDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                if (string.IsNullOrEmpty(name)) name = kind;
                items.Add(new BinaryItem
                {
                    Id = id,
                    Kind = kind,
                    Name = name,
                    Version = CleanVersionLabel(name, kind),
                    Source = source,
                    RootDir = catDir,
                    ExePath = flatHit.Value.ExePath,
                    BinDir = flatHit.Value.BinDir,
                    Variant = DetectVariant(kind, catDir, flatHit.Value.ExePath)
                });
            }
        }

        // 2. Cek subdirektori versi (mis. bin/php/php-8.4.28/php.exe)
        IEnumerable<string> subDirs;
        try
        {
            subDirs = Directory.EnumerateDirectories(catDir);
        }
        catch
        {
            return;
        }

        foreach (var sub in subDirs)
        {
            var dirName = Path.GetFileName(sub);
            if (string.IsNullOrEmpty(dirName) || SkippedSubDirs.Contains(dirName)) continue;

            var hit = FindExeInDir(sub, kind);
            if (hit is not null && seenIds.Add(sub))
            {
                items.Add(new BinaryItem
                {
                    Id = sub,
                    Kind = kind,
                    Name = dirName,
                    Version = CleanVersionLabel(dirName, kind),
                    Source = source,
                    RootDir = sub,
                    ExePath = hit.Value.ExePath,
                    BinDir = hit.Value.BinDir,
                    Variant = DetectVariant(kind, sub, hit.Value.ExePath)
                });
            }
        }
    }

    public static SortedDictionary<string, List<BinaryItem>> ScanBinariesFromRoots(
        string portableBin,
        IReadOnlyList<string> externalRoots)
    {
        var result = new SortedDictionary<string, List<BinaryItem>>(StringComparer.OrdinalIgnoreCase);

        foreach (var kind in PortablePaths.AllBinaryKinds)
        {
            var items = new List<BinaryItem>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            foreach (var alias in GetKindAliases(kind))
            {
                ScanKindRoot(kind, Path.Combine(portableBin, alias), "portable", items, seen);
            }

            foreach (var ext in externalRoots)
            {
                if (string.IsNullOrWhiteSpace(ext) || !Directory.Exists(ext)) continue;

                foreach (var alias in GetKindAliases(kind))
                {
                    ScanKindRoot(kind, Path.Combine(ext, alias), "external", items, seen);
                }

                var folderName = Path.GetFileName(ext.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                if (!string.IsNullOrEmpty(folderName) &&
                    GetKindAliases(kind).Any(a => a.Equals(folderName, StringComparison.OrdinalIgnoreCase)))
                {
                    ScanKindRoot(kind, ext, "external", items, seen);
                }

                // Mendukung linking langsung ke folder versi tunggal (mis. <folder>/nginx-1.28.0)
                var directHit = FindExeInDir(ext, kind);
                if (directHit is not null && seen.Add(ext))
                {
                    var name = string.IsNullOrEmpty(folderName) ? kind : folderName;
                    items.Add(new BinaryItem
                    {
                        Id = ext,
                        Kind = kind,
                        Name = name,
                        Version = CleanVersionLabel(name, kind),
                        Source = "external",
                        RootDir = ext,
                        ExePath = directHit.Value.ExePath,
                        BinDir = directHit.Value.BinDir,
                        Variant = DetectVariant(kind, ext, directHit.Value.ExePath)
                    });
                }
            }

            // Urutkan portable lebih dulu, lalu versi terbaru descending
            items.Sort((a, b) =>
            {
                var srcOrd = (a.Source != "portable").CompareTo(b.Source != "portable");
                return srcOrd != 0
                    ? srcOrd
                    : string.Compare(b.Version, a.Version, StringComparison.OrdinalIgnoreCase);
            });

            result[kind] = items;
        }

        return result;
    }

    public static List<ExternalDbClient> DetectDbClients(string portableRoot, IReadOnlyList<string> externalRoots)
    {
        var clients = new List<ExternalDbClient>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var programFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        var candidates = new List<(string Name, string Path)>
        {
            ("HeidiSQL", Path.Combine(portableRoot, "usr", "heidisql", "heidisql.exe")),
            ("HeidiSQL", Path.Combine(programFiles, "HeidiSQL", "heidisql.exe")),
            ("HeidiSQL", Path.Combine(programFilesX86, "HeidiSQL", "heidisql.exe")),
            ("DBeaver", Path.Combine(programFiles, "DBeaver", "dbeaver.exe")),
            ("TablePlus", Path.Combine(programFiles, "TablePlus", "TablePlus.exe"))
        };

        if (!string.IsNullOrEmpty(localAppData))
        {
            candidates.Add(("DBeaver", Path.Combine(localAppData, "DBeaver", "dbeaver.exe")));
            candidates.Add(("TablePlus", Path.Combine(localAppData, "TablePlus", "TablePlus.exe")));
        }

        foreach (var ext in externalRoots)
        {
            if (string.IsNullOrWhiteSpace(ext)) continue;
            candidates.Add(("HeidiSQL", Path.Combine(ext, "heidisql", "heidisql.exe")));
            candidates.Add(("DBeaver", Path.Combine(ext, "dbeaver", "dbeaver.exe")));
        }

        foreach (var (name, path) in candidates)
        {
            if (!string.IsNullOrWhiteSpace(path) && File.Exists(path) && seen.Add(path))
            {
                clients.Add(new ExternalDbClient { Name = name, ExePath = path });
            }
        }

        return clients;
    }

    public static (Inventory Inventory, bool ConfigChanged) ScanInventory(PortablePaths paths, AppConfig config)
    {
        var binaries = ScanBinariesFromRoots(paths.Bin, config.ExternalBinRoots);
        var changed = false;

        foreach (var (kind, items) in binaries)
        {
            var hasCurrent = config.ActiveVersions.TryGetValue(kind, out var currentId);
            var valid = hasCurrent && items.Any(i => i.Id.Equals(currentId, StringComparison.OrdinalIgnoreCase));

            if (!valid)
            {
                if (items.Count > 0)
                {
                    config.ActiveVersions[kind] = items[0].Id;
                    changed = true;
                }
                else if (hasCurrent)
                {
                    config.ActiveVersions.Remove(kind);
                    changed = true;
                }
            }
        }

        var inventory = new Inventory
        {
            Binaries = binaries,
            ActiveVersions = new Dictionary<string, string>(config.ActiveVersions, StringComparer.OrdinalIgnoreCase),
            DetectedDbClients = DetectDbClients(paths.Root, config.ExternalBinRoots)
        };

        return (inventory, changed);
    }

    public static BinaryItem? GetActiveBinary(Inventory inventory, AppConfig config, string kind)
    {
        if (!config.ActiveVersions.TryGetValue(kind, out var activeId)) return null;
        if (!inventory.Binaries.TryGetValue(kind, out var items)) return null;
        return items.FirstOrDefault(i => i.Id.Equals(activeId, StringComparison.OrdinalIgnoreCase));
    }
}
