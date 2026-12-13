using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using EnvStackUI.Core.Config;

namespace EnvStackUI.Core.Packages;

/// <summary>
/// Mengambil daftar rilis resmi online untuk 13 kategori paket dengan caching disk 24 jam
/// dan pencarian ukuran berkas paralel (HTTP HEAD).
/// </summary>
public sealed class PackageCatalogService
{
    public const long CacheTtlSeconds = 86_400;
    private static readonly string UserAgent = $"EnvStackUI/{PortablePaths.AppVersion}";

    private readonly HttpClient _http;
    private readonly SemaphoreSlim _cacheLock = new(1, 1);
    private Dictionary<string, CachedCategory> _cache = new(StringComparer.OrdinalIgnoreCase);

    public PackageCatalogService(HttpClient? httpClient = null)
    {
        _http = httpClient ?? CreateHttpClient(TimeSpan.FromSeconds(30));
    }

    public static HttpClient CreateHttpClient(TimeSpan timeout)
    {
        var client = new HttpClient { Timeout = timeout };
        client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", UserAgent);
        return client;
    }

    public static string FormatBytes(long bytes)
    {
        if (bytes >= 1024L * 1024L) return string.Create(CultureInfo.InvariantCulture, $"{bytes / (1024.0 * 1024.0):F1} MB");
        if (bytes >= 1024L) return string.Create(CultureInfo.InvariantCulture, $"{bytes / 1024.0:F0} KB");
        return $"{bytes} B";
    }

    public void LoadCacheFromDisk(PortablePaths paths)
    {
        if (!File.Exists(paths.PackagesCacheFile)) return;
        try
        {
            var raw = File.ReadAllText(paths.PackagesCacheFile, Encoding.UTF8);
            var parsed = JsonSerializer.Deserialize<Dictionary<string, CachedCategory>>(raw, ConfigStore.JsonOptions);
            if (parsed is not null)
            {
                _cache = new Dictionary<string, CachedCategory>(parsed, StringComparer.OrdinalIgnoreCase);
            }
        }
        catch
        {
            _cache = new Dictionary<string, CachedCategory>(StringComparer.OrdinalIgnoreCase);
        }
    }

    public static void SaveCacheToDisk(PortablePaths paths, Dictionary<string, CachedCategory> cache)
    {
        Directory.CreateDirectory(paths.DataCache);
        var json = JsonSerializer.Serialize(cache, ConfigStore.JsonOptions);
        File.WriteAllText(paths.PackagesCacheFile, json, new UTF8Encoding(false));
    }

    public async Task<List<OnlineVersionItem>> GetVersionsAsync(
        PortablePaths paths,
        string kind,
        bool forceRefresh = false,
        CancellationToken ct = default)
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        if (!forceRefresh)
        {
            await _cacheLock.WaitAsync(ct);
            try
            {
                if (_cache.TryGetValue(kind, out var cached) && now - cached.FetchedAt < CacheTtlSeconds)
                {
                    return cached.Items;
                }
            }
            finally
            {
                _cacheLock.Release();
            }
        }

        var items = await FetchOnlineVersionsAsync(kind, ct);

        await _cacheLock.WaitAsync(ct);
        try
        {
            _cache[kind] = new CachedCategory { FetchedAt = now, Items = items };
            try { SaveCacheToDisk(paths, _cache); } catch { }
        }
        finally
        {
            _cacheLock.Release();
        }

        return items;
    }

    public async Task<List<OnlineVersionItem>> FetchOnlineVersionsAsync(string kind, CancellationToken ct = default)
    {
        var items = kind.ToLowerInvariant() switch
        {
            "node" => ParseNodeIndexJson(await GetStringAsync("https://nodejs.org/dist/index.json", ct)),
            "php" => ParsePhpReleasesJson(await GetStringAsync("https://windows.php.net/downloads/releases/releases.json", ct)),
            "python" => ParsePythonStandaloneJson(await GetStringAsync("https://api.github.com/repos/astral-sh/python-build-standalone/releases/latest", ct)),
            "nginx" => ParseNginxHtml(await GetStringAsync("https://nginx.org/en/download.html", ct)),
            "apache" => ParseApacheHtml(await GetStringAsync("https://www.apachelounge.com/download/", ct)),
            "mysql" => await FetchMariaDbVersionsAsync(ct),
            "go" => ParseGoReleasesJson(await GetStringAsync("https://go.dev/dl/?mode=json", ct)),
            "postgres" => ParsePostgresReleasesJson(await GetStringAsync("https://api.github.com/repos/theseus-rs/postgresql-binaries/releases?per_page=8", ct)),
            "redis" => ParseRedisReleasesJson(await GetStringAsync("https://api.github.com/repos/redis-windows/redis-windows/releases?per_page=8", ct)),
            "git" => ParseGitReleasesJson(await GetStringAsync("https://api.github.com/repos/git-for-windows/git/releases?per_page=10", ct)),
            "mailpit" => ParseMailpitReleasesJson(await GetStringAsync("https://api.github.com/repos/axllent/mailpit/releases?per_page=8", ct)),
            "composer" => GetComposerVersions(),
            "adminer" => ParseAdminerReleaseJson(await GetStringAsync("https://api.github.com/repos/vrana/adminer/releases/latest", ct)),
            _ => throw new ArgumentException($"Unsupported package category '{kind}'.")
        };

        await FillMissingSizesAsync(items, ct);
        return items;
    }

    private async Task<string> GetStringAsync(string url, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.TryAddWithoutValidation("User-Agent", UserAgent);
        using var resp = await _http.SendAsync(req, ct);
        resp.EnsureSuccessStatusCode();
        return await resp.Content.ReadAsStringAsync(ct);
    }

    private async Task<List<OnlineVersionItem>> FetchMariaDbVersionsAsync(CancellationToken ct)
    {
        var indexRaw = await GetStringAsync("https://downloads.mariadb.org/rest-api/mariadb/", ct);
        var root = JsonNode.Parse(indexRaw);
        var majors = root?["major_releases"]?.AsArray()
            .Where(n => string.Equals(n?["release_status"]?.GetValue<string>(), "Stable", StringComparison.OrdinalIgnoreCase))
            .Select(n => n?["release_id"]?.GetValue<string>())
            .Where(s => !string.IsNullOrWhiteSpace(s))
            .Take(4)
            .ToList() ?? [];

        var list = new List<OnlineVersionItem>();
        foreach (var major in majors)
        {
            try
            {
                var relRaw = await GetStringAsync($"https://downloads.mariadb.org/rest-api/mariadb/{major}/", ct);
                var relNode = JsonNode.Parse(relRaw)?["releases"]?.AsObject();
                var first = relNode?.FirstOrDefault();
                if (first is null || string.IsNullOrEmpty(first.Value.Key)) continue;

                var relVer = first.Value.Key;
                var files = first.Value.Value?["files"]?.AsArray();
                var winZip = files?.FirstOrDefault(f =>
                    f?["os"]?.GetValue<string>() == "Windows" &&
                    f?["cpu"]?.GetValue<string>() == "x86_64" &&
                    f?["package_type"]?.GetValue<string>() == "ZIP file");

                var dlUrl = winZip?["file_download_url"]?.GetValue<string>();
                if (string.IsNullOrWhiteSpace(dlUrl)) continue;
                if (dlUrl.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
                {
                    dlUrl = "https://" + dlUrl["http://".Length..];
                }

                list.Add(new OnlineVersionItem
                {
                    Id = $"mariadb-{relVer}",
                    Kind = "mysql",
                    Name = $"MariaDB {relVer} (x64)",
                    Version = relVer,
                    Variant = "MariaDB Stable",
                    Url = dlUrl,
                    ArchiveType = "zip",
                    TargetFolder = $"mariadb-{relVer}-winx64",
                    SourceLabel = "mariadb.org",
                    Tags = ["stable"]
                });
            }
            catch
            {
                // Lanjutkan ke major berikutnya jika salah satu endpoint gagal
            }
        }
        return list;
    }

    private async Task FillMissingSizesAsync(List<OnlineVersionItem> items, CancellationToken ct)
    {
        var missing = items.Where(i => string.IsNullOrEmpty(i.SizeLabel)).ToList();
        if (missing.Count == 0) return;

        using var headClient = CreateHttpClient(TimeSpan.FromSeconds(4));
        var tasks = missing.Select(async item =>
        {
            try
            {
                using var req = new HttpRequestMessage(HttpMethod.Head, item.Url);
                req.Headers.TryAddWithoutValidation("User-Agent", UserAgent);
                using var resp = await headClient.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
                if (resp.IsSuccessStatusCode && resp.Content.Headers.ContentLength is > 0 and var len)
                {
                    item.SizeBytes = len;
                    item.SizeLabel = FormatBytes(len);
                }
            }
            catch
            {
                // Ukuran opsional
            }
        });

        await Task.WhenAll(tasks);
    }

    private static (int Maj, int Min, int Pat, bool IsStable) ParseVersionTuple(string raw)
    {
        var cleaned = raw.Trim().TrimStart('v', 'V');
        var isPre = cleaned.Contains('-') || cleaned.Any(char.IsAsciiLetter);
        var numeric = new string(cleaned.TakeWhile(c => char.IsAsciiDigit(c) || c == '.').ToArray());
        var parts = numeric.Split('.');
        int maj = parts.Length > 0 && int.TryParse(parts[0], out var m0) ? m0 : 0;
        int min = parts.Length > 1 && int.TryParse(parts[1], out var m1) ? m1 : 0;
        int pat = parts.Length > 2 && int.TryParse(parts[2], out var m2) ? m2 : 0;
        return (maj, min, pat, !isPre);
    }

    public static List<OnlineVersionItem> ParseNodeIndexJson(string json)
    {
        var arr = JsonNode.Parse(json)?.AsArray();
        if (arr is null) return [];

        var perMajor = new Dictionary<int, int>();
        var items = new List<OnlineVersionItem>();

        foreach (var node in arr)
        {
            var version = node?["version"]?.GetValue<string>() ?? string.Empty;
            var files = node?["files"]?.AsArray();
            if (files is null || !files.Any(f => f?.GetValue<string>() == "win-x64-zip")) continue;

            var lower = version.ToLowerInvariant();
            if (lower.Contains("alpha") || lower.Contains("beta") || lower.Contains("rc") || lower.Contains("nightly")) continue;

            var (maj, _, _, _) = ParseVersionTuple(version);
            if (maj == 0) continue;

            if (!perMajor.ContainsKey(maj) && perMajor.Count >= 6) break;
            var count = perMajor.GetValueOrDefault(maj);
            if (count >= 3) continue;
            perMajor[maj] = count + 1;

            string? ltsLabel = null;
            var ltsNode = node?["lts"];
            if (ltsNode is JsonValue ltsVal && ltsVal.TryGetValue<string>(out var codename) && !string.IsNullOrEmpty(codename))
            {
                ltsLabel = $"LTS ({codename})";
            }

            var verClean = version.TrimStart('v', 'V');
            var folder = $"node-{version}-win-x64";
            items.Add(new OnlineVersionItem
            {
                Id = $"node-{version}",
                Kind = "node",
                Name = $"Node.js {version}",
                Version = verClean,
                Variant = ltsLabel,
                Url = $"https://nodejs.org/dist/{version}/{folder}.zip",
                ArchiveType = "zip",
                TargetFolder = folder,
                SourceLabel = "nodejs.org",
                Tags = [ltsLabel is not null ? "lts" : "current"]
            });
        }

        return items;
    }

    public static List<OnlineVersionItem> ParsePhpReleasesJson(string json)
    {
        var obj = JsonNode.Parse(json)?.AsObject();
        if (obj is null) return [];

        var branches = obj.ToList();
        branches.Sort((a, b) =>
        {
            var ta = ParseVersionTuple(a.Key);
            var tb = ParseVersionTuple(b.Key);
            var c = tb.Maj.CompareTo(ta.Maj);
            return c != 0 ? c : tb.Min.CompareTo(ta.Min);
        });

        var items = new List<OnlineVersionItem>();
        foreach (var (_, branchNode) in branches)
        {
            var branchObj = branchNode?.AsObject();
            if (branchObj is null) continue;
            var fullVer = branchObj["version"]?.GetValue<string>() ?? string.Empty;

            foreach (var (buildKey, buildVal) in branchObj)
            {
                if (!buildKey.EndsWith("-x64", StringComparison.OrdinalIgnoreCase)) continue;
                var variant = buildKey.StartsWith("nts-", StringComparison.OrdinalIgnoreCase) ? "NTS"
                    : buildKey.StartsWith("ts-", StringComparison.OrdinalIgnoreCase) ? "TS"
                    : null;
                if (variant is null) continue;

                var zipObj = buildVal?["zip"];
                var zipPath = zipObj?["path"]?.GetValue<string>();
                if (string.IsNullOrWhiteSpace(zipPath)) continue;

                var sizeLabel = NormalizePhpSize(zipObj?["size"]?.ToString());
                var folder = zipPath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ? zipPath[..^4] : zipPath;
                var verDisplay = string.IsNullOrEmpty(fullVer) ? folder : fullVer;

                items.Add(new OnlineVersionItem
                {
                    Id = $"php-{verDisplay}-{variant.ToLowerInvariant()}",
                    Kind = "php",
                    Name = $"PHP {verDisplay} {variant} (x64)",
                    Version = verDisplay,
                    Variant = variant,
                    Url = $"https://windows.php.net/downloads/releases/{zipPath}",
                    ArchiveType = "zip",
                    TargetFolder = folder,
                    SourceLabel = "windows.php.net",
                    SizeLabel = sizeLabel,
                    Tags = [variant.ToLowerInvariant()]
                });
            }
        }

        return items;
    }

    private static string? NormalizePhpSize(string? raw)
    {
        var s = raw?.Trim();
        if (string.IsNullOrEmpty(s)) return null;
        if (s.EndsWith("mb", StringComparison.OrdinalIgnoreCase) &&
            double.TryParse(s[..^2].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var mb))
        {
            return string.Create(CultureInfo.InvariantCulture, $"{mb:F1} MB");
        }
        if (s.EndsWith("kb", StringComparison.OrdinalIgnoreCase) &&
            double.TryParse(s[..^2].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var kb))
        {
            return string.Create(CultureInfo.InvariantCulture, $"{kb:F0} KB");
        }
        if (long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var rawBytes))
        {
            return FormatBytes(rawBytes);
        }
        return s;
    }

    public static List<OnlineVersionItem> ParsePythonStandaloneJson(string json)
    {
        const string suffix = "-x86_64-pc-windows-msvc-install_only.tar.gz";
        var assets = JsonNode.Parse(json)?["assets"]?.AsArray();
        if (assets is null) return [];

        var items = new List<OnlineVersionItem>();
        foreach (var asset in assets)
        {
            var name = asset?["name"]?.GetValue<string>() ?? string.Empty;
            var url = asset?["browser_download_url"]?.GetValue<string>() ?? string.Empty;
            long? size = asset?["size"]?.GetValue<long>();

            if (!name.StartsWith("cpython-", StringComparison.Ordinal) || !name.EndsWith(suffix, StringComparison.Ordinal))
                continue;

            var rest = name["cpython-".Length..^suffix.Length];
            var plusIdx = rest.IndexOf('+');
            var ver = plusIdx >= 0 ? rest[..plusIdx] : rest;
            var buildTag = plusIdx >= 0 ? rest[(plusIdx + 1)..] : null;
            var (_, _, _, isStable) = ParseVersionTuple(ver);

            items.Add(new OnlineVersionItem
            {
                Id = $"python-{ver}",
                Kind = "python",
                Name = $"Python {ver} (Standalone x64)",
                Version = ver,
                Variant = buildTag is not null ? $"install_only+{buildTag}" : null,
                Url = url,
                ArchiveType = "tar.gz",
                TargetFolder = $"python-{ver}",
                SourceLabel = "astral-sh/python-build-standalone",
                SizeBytes = size,
                SizeLabel = size.HasValue ? FormatBytes(size.Value) : null,
                Tags = [isStable ? "stable" : "prerelease"]
            });
        }

        items.Sort((a, b) =>
        {
            var ta = ParseVersionTuple(a.Version);
            var tb = ParseVersionTuple(b.Version);
            var c = tb.IsStable.CompareTo(ta.IsStable);
            if (c != 0) return c;
            c = tb.Maj.CompareTo(ta.Maj);
            if (c != 0) return c;
            c = tb.Min.CompareTo(ta.Min);
            return c != 0 ? c : tb.Pat.CompareTo(ta.Pat);
        });

        return items;
    }

    public static List<OnlineVersionItem> ParseNginxHtml(string html)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var items = new List<OnlineVersionItem>();
        var idx = 0;

        while (idx < html.Length)
        {
            var pos = html.IndexOf("nginx-", idx, StringComparison.Ordinal);
            if (pos < 0) break;
            var end = html.IndexOf(".zip", pos, StringComparison.Ordinal);
            if (end > pos && end - pos < 30)
            {
                var ver = html[(pos + "nginx-".Length)..end];
                var valid = !string.IsNullOrEmpty(ver) &&
                            ver.Split('.').Length == 3 &&
                            ver.All(c => char.IsAsciiDigit(c) || c == '.');
                if (valid && seen.Add(ver))
                {
                    var (_, minor, _, _) = ParseVersionTuple(ver);
                    var channel = minor % 2 == 0 ? "Stable" : "Mainline";
                    items.Add(new OnlineVersionItem
                    {
                        Id = $"nginx-{ver}",
                        Kind = "nginx",
                        Name = $"Nginx {ver}",
                        Version = ver,
                        Variant = channel,
                        Url = $"https://nginx.org/download/nginx-{ver}.zip",
                        ArchiveType = "zip",
                        TargetFolder = $"nginx-{ver}",
                        SourceLabel = "nginx.org",
                        Tags = [channel.ToLowerInvariant()]
                    });
                    if (items.Count >= 12) break;
                }
            }
            idx = pos + 6;
        }
        return items;
    }

    public static List<OnlineVersionItem> ParseApacheHtml(string html)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var items = new List<OnlineVersionItem>();
        var idx = 0;

        while (idx < html.Length)
        {
            var pos = html.IndexOf("/download/", idx, StringComparison.Ordinal);
            if (pos < 0) break;
            var end = html.IndexOf(".zip", pos, StringComparison.Ordinal);
            if (end > pos && end - pos < 100)
            {
                var rel = html[pos..(end + 4)];
                if (rel.Contains("/binaries/httpd-", StringComparison.Ordinal) &&
                    rel.Contains("win64", StringComparison.OrdinalIgnoreCase) &&
                    !rel.Contains('"') && !rel.Contains('\'') &&
                    seen.Add(rel))
                {
                    var fname = rel[(rel.LastIndexOf('/') + 1)..];
                    var folder = fname[..^4];
                    var ver = folder.StartsWith("httpd-", StringComparison.OrdinalIgnoreCase)
                        ? folder["httpd-".Length..].Split('-')[0]
                        : folder;

                    items.Add(new OnlineVersionItem
                    {
                        Id = folder,
                        Kind = "apache",
                        Name = $"Apache {folder}",
                        Version = ver,
                        Variant = "Win64",
                        Url = $"https://www.apachelounge.com{rel}",
                        ArchiveType = "zip",
                        TargetFolder = folder,
                        SourceLabel = "apachelounge.com",
                        Tags = ["win64"]
                    });
                    if (items.Count >= 8) break;
                }
            }
            idx = pos + 10;
        }
        return items;
    }

    public static List<OnlineVersionItem> ParseGoReleasesJson(string json)
    {
        var arr = JsonNode.Parse(json)?.AsArray();
        if (arr is null) return [];

        var list = new List<OnlineVersionItem>();
        foreach (var rel in arr)
        {
            var rawVer = rel?["version"]?.GetValue<string>() ?? string.Empty;
            var stable = rel?["stable"]?.GetValue<bool>() ?? false;
            var files = rel?["files"]?.AsArray();
            var winFile = files?.FirstOrDefault(f =>
                f?["os"]?.GetValue<string>() == "windows" &&
                f?["arch"]?.GetValue<string>() == "amd64" &&
                f?["kind"]?.GetValue<string>() == "archive");

            var filename = winFile?["filename"]?.GetValue<string>();
            if (string.IsNullOrEmpty(filename)) continue;

            long? size = winFile?["size"]?.GetValue<long>();
            var ver = rawVer.StartsWith("go", StringComparison.OrdinalIgnoreCase) ? rawVer[2..] : rawVer;

            list.Add(new OnlineVersionItem
            {
                Id = rawVer,
                Kind = "go",
                Name = $"Go {ver} (win-amd64)",
                Version = ver,
                Variant = stable ? "Stable" : null,
                Url = $"https://go.dev/dl/{filename}",
                ArchiveType = "zip",
                TargetFolder = $"go-{ver}",
                SourceLabel = "go.dev",
                SizeBytes = size,
                SizeLabel = size.HasValue ? FormatBytes(size.Value) : null,
                Tags = [stable ? "stable" : "prerelease"]
            });
        }
        return list;
    }

    public static List<OnlineVersionItem> ParsePostgresReleasesJson(string json)
    {
        var arr = JsonNode.Parse(json)?.AsArray();
        if (arr is null) return [];

        var list = new List<OnlineVersionItem>();
        foreach (var rel in arr)
        {
            var asset = rel?["assets"]?.AsArray().FirstOrDefault(a =>
            {
                var n = (a?["name"]?.GetValue<string>() ?? string.Empty).ToLowerInvariant();
                return n.Contains("x86_64-pc-windows-msvc") && n.EndsWith(".zip");
            });
            if (asset is null) continue;

            var tag = rel?["tag_name"]?.GetValue<string>() ?? "latest";
            var ver = tag.TrimStart('v', 'V');
            long? size = asset["size"]?.GetValue<long>();

            list.Add(new OnlineVersionItem
            {
                Id = $"postgres-{ver}",
                Kind = "postgres",
                Name = $"PostgreSQL {ver} (x64)",
                Version = ver,
                Variant = "MSVC x64",
                Url = asset["browser_download_url"]?.GetValue<string>() ?? string.Empty,
                ArchiveType = "zip",
                TargetFolder = $"postgres-{ver}",
                SourceLabel = "theseus-rs/postgresql-binaries",
                SizeBytes = size,
                SizeLabel = size.HasValue ? FormatBytes(size.Value) : null,
                Tags = ["stable"]
            });
        }
        return list;
    }

    public static List<OnlineVersionItem> ParseRedisReleasesJson(string json)
    {
        var arr = JsonNode.Parse(json)?.AsArray();
        if (arr is null) return [];

        var list = new List<OnlineVersionItem>();
        foreach (var rel in arr)
        {
            var candidates = rel?["assets"]?.AsArray()
                .Where(a =>
                {
                    var n = (a?["name"]?.GetValue<string>() ?? string.Empty).ToLowerInvariant();
                    return n.Contains("windows") && n.Contains("x64") && n.EndsWith(".zip") && !n.Contains("with-service");
                })
                .ToList() ?? [];

            var picked = candidates.FirstOrDefault(a => (a?["name"]?.GetValue<string>() ?? "").Contains("msys2", StringComparison.OrdinalIgnoreCase))
                         ?? candidates.FirstOrDefault();
            if (picked is null) continue;

            var tag = rel?["tag_name"]?.GetValue<string>() ?? "latest";
            var ver = tag.TrimStart('v', 'V');
            var name = picked["name"]?.GetValue<string>() ?? string.Empty;
            long? size = picked["size"]?.GetValue<long>();

            list.Add(new OnlineVersionItem
            {
                Id = $"redis-{ver}",
                Kind = "redis",
                Name = $"Redis {ver} (x64)",
                Version = ver,
                Variant = name.Contains("msys2", StringComparison.OrdinalIgnoreCase) ? "MSYS2 x64" : "Cygwin x64",
                Url = picked["browser_download_url"]?.GetValue<string>() ?? string.Empty,
                ArchiveType = "zip",
                TargetFolder = $"redis-{ver}",
                SourceLabel = "redis-windows/redis-windows",
                SizeBytes = size,
                SizeLabel = size.HasValue ? FormatBytes(size.Value) : null,
                Tags = ["stable"]
            });
        }
        return list;
    }

    public static List<OnlineVersionItem> ParseGitReleasesJson(string json)
    {
        var arr = JsonNode.Parse(json)?.AsArray();
        if (arr is null) return [];

        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var list = new List<OnlineVersionItem>();
        foreach (var rel in arr)
        {
            var asset = rel?["assets"]?.AsArray().FirstOrDefault(a =>
            {
                var n = (a?["name"]?.GetValue<string>() ?? string.Empty).ToLowerInvariant();
                return n.StartsWith("portablegit-") && n.EndsWith("-64-bit.7z.exe");
            });
            if (asset is null) continue;

            var assetName = asset["name"]?.GetValue<string>() ?? string.Empty;
            var ver = assetName.Length > "PortableGit-".Length + "-64-bit.7z.exe".Length
                ? assetName["PortableGit-".Length..^"-64-bit.7z.exe".Length].Trim()
                : (rel?["tag_name"]?.GetValue<string>() ?? "latest").TrimStart('v', 'V');

            if (!seen.Add(ver)) continue;
            long? size = asset["size"]?.GetValue<long>();

            var prerelease = (rel?["prerelease"]?.GetValue<bool>() ?? false)
                             || ver.Contains("rc", StringComparison.OrdinalIgnoreCase);

            list.Add(new OnlineVersionItem
            {
                Id = $"git-{ver}",
                Kind = "git",
                Name = $"Git {ver} (PortableGit + Git Bash)",
                Version = ver,
                Variant = prerelease ? "PortableGit x64 (Pre-release)" : "PortableGit x64 + Git Bash",
                Url = asset["browser_download_url"]?.GetValue<string>() ?? string.Empty,
                ArchiveType = "7z-sfx",
                TargetFolder = $"git-{ver}",
                SourceLabel = "git-for-windows/git",
                SizeBytes = size,
                SizeLabel = size.HasValue ? FormatBytes(size.Value) : null,
                Tags = [prerelease ? "prerelease" : "stable"]
            });
        }
        // Utamakan rilis stable di atas pre-release (-rc)
        list.Sort((a, b) =>
        {
            var aStable = a.Tags.Contains("stable");
            var bStable = b.Tags.Contains("stable");
            return bStable.CompareTo(aStable);
        });
        return list;
    }

    public static List<OnlineVersionItem> ParseMailpitReleasesJson(string json)
    {
        var arr = JsonNode.Parse(json)?.AsArray();
        if (arr is null) return [];

        var list = new List<OnlineVersionItem>();
        foreach (var rel in arr)
        {
            var asset = rel?["assets"]?.AsArray().FirstOrDefault(a =>
            {
                var n = (a?["name"]?.GetValue<string>() ?? string.Empty).ToLowerInvariant();
                return n.Contains("windows") && n.Contains("amd64") && n.EndsWith(".zip");
            });
            if (asset is null) continue;

            var tag = rel?["tag_name"]?.GetValue<string>() ?? "latest";
            var ver = tag.TrimStart('v', 'V');
            long? size = asset["size"]?.GetValue<long>();

            list.Add(new OnlineVersionItem
            {
                Id = $"mailpit-{ver}",
                Kind = "mailpit",
                Name = $"Mailpit {tag}",
                Version = ver,
                Url = asset["browser_download_url"]?.GetValue<string>() ?? string.Empty,
                ArchiveType = "zip",
                TargetFolder = $"mailpit-{ver}",
                SourceLabel = "axllent/mailpit",
                SizeBytes = size,
                SizeLabel = size.HasValue ? FormatBytes(size.Value) : null,
                Tags = ["stable"]
            });
        }
        return list;
    }

    public static List<OnlineVersionItem> GetComposerVersions() =>
    [
        new OnlineVersionItem
        {
            Id = "composer-latest-stable",
            Kind = "composer",
            Name = "Composer (Latest Stable)",
            Version = "latest-stable",
            Variant = "Stable",
            Url = "https://getcomposer.org/download/latest-stable/composer.phar",
            ArchiveType = "phar",
            TargetFolder = "latest",
            SourceLabel = "getcomposer.org",
            Tags = ["stable"]
        },
        new OnlineVersionItem
        {
            Id = "composer-latest-2.2",
            Kind = "composer",
            Name = "Composer 2.2 LTS",
            Version = "2.2-lts",
            Variant = "LTS",
            Url = "https://getcomposer.org/download/latest-2.2.x/composer.phar",
            ArchiveType = "phar",
            TargetFolder = "lts-2.2",
            SourceLabel = "getcomposer.org",
            Tags = ["lts"]
        }
    ];

    public static List<OnlineVersionItem> ParseAdminerReleaseJson(string json)
    {
        var rel = JsonNode.Parse(json);
        var tag = rel?["tag_name"]?.GetValue<string>() ?? "latest";
        var ver = tag.TrimStart('v', 'V');
        var picked = rel?["assets"]?.AsArray().FirstOrDefault(a =>
        {
            var n = (a?["name"]?.GetValue<string>() ?? string.Empty).ToLowerInvariant();
            return n.StartsWith("adminer-") && n.EndsWith(".php") && !n.Contains("-en") && !n.Contains("mysql");
        });

        var url = picked?["browser_download_url"]?.GetValue<string>() ?? "https://www.adminer.org/latest.php";
        long? size = picked?["size"]?.GetValue<long>();

        return
        [
            new OnlineVersionItem
            {
                Id = $"adminer-{ver}",
                Kind = "adminer",
                Name = $"Adminer {ver} (GitHub Dark)",
                Version = ver,
                Variant = "Single PHP",
                Url = url,
                ArchiveType = "php-single",
                TargetFolder = "adminer",
                SourceLabel = "vrana/adminer",
                SizeBytes = size,
                SizeLabel = size.HasValue ? FormatBytes(size.Value) : null,
                Tags = ["stable"]
            }
        ];
    }
}
