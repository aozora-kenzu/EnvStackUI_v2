using System.Diagnostics;
using System.Text;
using EnvStackUI.Core.Config;

namespace EnvStackUI.Core.Packages;

/// <summary>
/// Mengunduh, mengekstrak, mengimpor arsip kustom, serta menghapus paket portable di bin/ dan usr/adminer/.
/// </summary>
public sealed class PackageInstaller
{
    private static readonly string UserAgent = $"EnvStackUI/{PortablePaths.AppVersion}";
    private readonly HttpClient _http;
    private readonly PackageCatalogService _catalog;

    public event Action<DownloadProgress>? ProgressChanged;

    public PackageInstaller(PackageCatalogService catalog, HttpClient? httpClient = null)
    {
        _catalog = catalog;
        _http = httpClient ?? PackageCatalogService.CreateHttpClient(TimeSpan.FromMinutes(10));
    }

    public static string SanitizeFolderName(string raw)
    {
        var sb = new StringBuilder(raw.Length);
        foreach (var c in raw.Trim())
        {
            sb.Append(char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.' ? c : '-');
        }
        var trimmed = sb.ToString().Trim('.');
        return string.IsNullOrEmpty(trimmed) ? "custom-version" : trimmed;
    }

    public async Task<string> InstallOnlinePackageAsync(
        PortablePaths paths,
        AppConfig config,
        OnlineVersionItem item,
        CancellationToken ct = default)
    {
        try
        {
            return await InstallOnlineInnerAsync(paths, config, item, ct);
        }
        catch (Exception ex)
        {
            EmitProgress(item.Id, "error", 0, null, 0, null, ex.Message);
            throw;
        }
    }

    private async Task<string> InstallOnlineInnerAsync(
        PortablePaths paths,
        AppConfig config,
        OnlineVersionItem item,
        CancellationToken ct)
    {
        if (item.Kind.Equals("adminer", StringComparison.OrdinalIgnoreCase) || item.ArchiveType == "php-single")
        {
            Directory.CreateDirectory(paths.UsrAdminer);
            var indexPhp = Path.Combine(paths.UsrAdminer, "index.php");
            await DownloadToFileAsync(item.Url, indexPhp, item.Id, ct);
            AdminerManager.WriteAdminerThemeCss(paths.UsrAdminer, config.FontScale);
            AdminerManager.WriteAdminerPluginsPhp(paths.UsrAdminer);
            EmitProgress(item.Id, "done", 100, 100, 0, 0, null);
            return paths.UsrAdminer;
        }

        var safeFolder = SanitizeFolderName(item.TargetFolder);
        var destDir = Path.Combine(paths.Bin, item.Kind, safeFolder);
        Directory.CreateDirectory(paths.Tmp);

        if (item.ArchiveType == "phar")
        {
            Directory.CreateDirectory(destDir);
            var pharPath = Path.Combine(destDir, "composer.phar");
            await DownloadToFileAsync(item.Url, pharPath, item.Id, ct);
            File.WriteAllText(Path.Combine(destDir, "composer.bat"), "@php \"%~dp0composer.phar\" %*\r\n", Encoding.ASCII);
            EmitProgress(item.Id, "done", 100, 100, 0, 0, null);
            return destDir;
        }

        var urlLower = item.Url.ToLowerInvariant();
        var is7z = item.ArchiveType is "7z-sfx" or "7z" || urlLower.EndsWith(".7z.exe") || urlLower.EndsWith(".7z");
        var isTarGz = item.ArchiveType == "tar.gz" || urlLower.EndsWith(".tar.gz") || urlLower.EndsWith(".tgz");
        var ext = urlLower.EndsWith(".7z.exe") || item.ArchiveType == "7z-sfx" ? "7z.exe"
            : is7z ? "7z"
            : isTarGz ? "tar.gz"
            : "zip";

        var tmpArchive = Path.Combine(paths.Tmp, $"{SanitizeFolderName(item.Id)}.{ext}");
        try
        {
            await DownloadToFileAsync(item.Url, tmpArchive, item.Id, ct).ConfigureAwait(false);

            EmitProgress(item.Id, "extracting", 0, null, 0, null, null);
            var extractSw = Stopwatch.StartNew();
            long lastEmitMs = -200;
            void OnExtractProgress(int extracted, int total)
            {
                var nowMs = extractSw.ElapsedMilliseconds;
                if (extracted == 0 || extracted == total || nowMs - lastEmitMs >= 120)
                {
                    EmitProgress(item.Id, "extracting", extracted, total > 0 ? total : null, 0, null, null);
                    lastEmitMs = nowMs;
                }
            }

            await Task.Run(() =>
            {
                if (is7z) ArchiveExtractor.Extract7zSfx(tmpArchive, destDir, OnExtractProgress);
                else if (isTarGz) ArchiveExtractor.ExtractTarGzFlattened(tmpArchive, destDir, OnExtractProgress);
                else ArchiveExtractor.ExtractZipFlattened(tmpArchive, destDir, OnExtractProgress);
            }, ct).ConfigureAwait(false);

            EmitProgress(item.Id, "done", 100, 100, 0, 0, null);
            return destDir;
        }
        finally
        {
            try { if (File.Exists(tmpArchive)) File.Delete(tmpArchive); } catch { }
        }
    }

    public async Task<string> InstallCustomArchiveAsync(
        PortablePaths paths,
        AppConfig config,
        string kind,
        string versionName,
        string source,
        bool isLocalFile,
        CancellationToken ct = default)
    {
        if (!PortablePaths.AllBinaryKinds.Contains(kind, StringComparer.OrdinalIgnoreCase) &&
            !kind.Equals("adminer", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException($"Unsupported target category '{kind}'.");
        }

        const string progressId = "custom";
        var srcTrimmed = (source ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(srcTrimmed))
        {
            throw new ArgumentException("Source URL or file path cannot be empty.");
        }

        var lastSeg = srcTrimmed.Split(['/', '\\']).LastOrDefault() ?? "custom";
        var qIdx = lastSeg.IndexOf('?');
        if (qIdx >= 0) lastSeg = lastSeg[..qIdx];

        foreach (var suffix in new[] { ".tar.gz", ".tgz", ".7z.exe", ".7z", ".zip", ".phar" })
        {
            if (lastSeg.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            {
                lastSeg = lastSeg[..^suffix.Length];
                break;
            }
        }

        var targetFolder = SanitizeFolderName(string.IsNullOrWhiteSpace(versionName) ? lastSeg : versionName);
        var lower = srcTrimmed.ToLowerInvariant();
        var is7z = lower.EndsWith(".7z.exe") || lower.EndsWith(".7z");
        var isTarGz = lower.EndsWith(".tar.gz") || lower.EndsWith(".tgz");
        var isPhar = lower.EndsWith(".phar");
        var isAdminerSingle = kind.Equals("adminer", StringComparison.OrdinalIgnoreCase) && lower.EndsWith(".php");

        if (isLocalFile)
        {
            if (!File.Exists(srcTrimmed))
                throw new FileNotFoundException($"Archive file not found: {srcTrimmed}");

            if (isAdminerSingle)
            {
                try
                {
                    Directory.CreateDirectory(paths.UsrAdminer);
                    File.Copy(srcTrimmed, Path.Combine(paths.UsrAdminer, "index.php"), overwrite: true);
                    AdminerManager.WriteAdminerThemeCss(paths.UsrAdminer, config.FontScale);
                    AdminerManager.WriteAdminerPluginsPhp(paths.UsrAdminer);
                    EmitProgress(progressId, "done", 100, 100, 0, 0, null);
                    return paths.UsrAdminer;
                }
                catch (Exception ex)
                {
                    EmitProgress(progressId, "error", 0, null, 0, null, ex.Message);
                    throw;
                }
            }

            var destDir = Path.Combine(paths.Bin, kind, targetFolder);
            try
            {
                if (isPhar)
                {
                    Directory.CreateDirectory(destDir);
                    File.Copy(srcTrimmed, Path.Combine(destDir, "composer.phar"), overwrite: true);
                    File.WriteAllText(Path.Combine(destDir, "composer.bat"), "@php \"%~dp0composer.phar\" %*\r\n", Encoding.ASCII);
                }
                else
                {
                    EmitProgress(progressId, "extracting", 0, null, 0, null, null);
                    var extractSw = Stopwatch.StartNew();
                    long lastEmitMs = -200;
                    void OnExtractProgress(int extracted, int total)
                    {
                        var nowMs = extractSw.ElapsedMilliseconds;
                        if (extracted == 0 || extracted == total || nowMs - lastEmitMs >= 120)
                        {
                            EmitProgress(progressId, "extracting", extracted, total > 0 ? total : null, 0, null, null);
                            lastEmitMs = nowMs;
                        }
                    }

                    await Task.Run(() =>
                    {
                        if (is7z) ArchiveExtractor.Extract7zSfx(srcTrimmed, destDir, OnExtractProgress);
                        else if (isTarGz) ArchiveExtractor.ExtractTarGzFlattened(srcTrimmed, destDir, OnExtractProgress);
                        else ArchiveExtractor.ExtractZipFlattened(srcTrimmed, destDir, OnExtractProgress);
                    }, ct).ConfigureAwait(false);
                }
                EmitProgress(progressId, "done", 100, 100, 0, 0, null);
                return destDir;
            }
            catch (Exception ex)
            {
                EmitProgress(progressId, "error", 0, null, 0, null, ex.Message);
                throw;
            }
        }

        var item = new OnlineVersionItem
        {
            Id = progressId,
            Kind = kind,
            Name = targetFolder,
            Version = targetFolder,
            Variant = "Custom",
            Url = srcTrimmed,
            ArchiveType = is7z ? "7z-sfx" : isTarGz ? "tar.gz" : isPhar ? "phar" : kind == "adminer" ? "php-single" : "zip",
            TargetFolder = targetFolder,
            SourceLabel = "custom-url",
            Tags = ["custom"]
        };

        return await InstallOnlinePackageAsync(paths, config, item, ct);
    }

    public async Task EnsureAdminerAsync(PortablePaths paths, AppConfig config, CancellationToken ct = default)
    {
        var index = Path.Combine(paths.UsrAdminer, "index.php");
        if (!File.Exists(index))
        {
            var versions = await _catalog.GetVersionsAsync(paths, "adminer", forceRefresh: false, ct);
            var latest = versions.FirstOrDefault()
                ?? throw new InvalidOperationException("No Adminer release available.");
            await InstallOnlinePackageAsync(paths, config, latest, ct);
        }
        AdminerManager.SyncAdminerThemeIfInstalled(paths, config);
    }

    public static void UninstallPackage(PortablePaths paths, string kind, string targetFolder)
    {
        if (kind.Equals("adminer", StringComparison.OrdinalIgnoreCase))
        {
            foreach (var f in new[] { "index.php", "adminer.css", "adminer-plugins.php" })
            {
                var p = Path.Combine(paths.UsrAdminer, f);
                if (File.Exists(p)) File.Delete(p);
            }
            var fonts = Path.Combine(paths.UsrAdminer, "fonts");
            if (Directory.Exists(fonts)) Directory.Delete(fonts, recursive: true);
            return;
        }

        if (!PortablePaths.AllBinaryKinds.Contains(kind, StringComparer.OrdinalIgnoreCase))
        {
            throw new ArgumentException($"Unsupported package category '{kind}'.");
        }

        if (string.IsNullOrWhiteSpace(targetFolder) ||
            targetFolder.Contains("..", StringComparison.Ordinal) ||
            targetFolder.Contains('/') ||
            targetFolder.Contains('\\'))
        {
            throw new ArgumentException($"Invalid package folder name '{targetFolder}'.", nameof(targetFolder));
        }

        var safeFolder = SanitizeFolderName(targetFolder);
        var kindRoot = Path.GetFullPath(Path.Combine(paths.Bin, kind));
        var targetDir = Path.GetFullPath(Path.Combine(kindRoot, safeFolder));

        if (!Directory.Exists(targetDir))
        {
            throw new DirectoryNotFoundException($"Portable package folder not found: {targetDir}");
        }
        if (!targetDir.StartsWith(kindRoot + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("Refusing to delete unsafe path.");
        }

        Directory.Delete(targetDir, recursive: true);
    }

    private async Task DownloadToFileAsync(string url, string destPath, string packageId, CancellationToken ct)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(destPath)!);
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.TryAddWithoutValidation("User-Agent", UserAgent);
        using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
        resp.EnsureSuccessStatusCode();

        var total = resp.Content.Headers.ContentLength;
        await using var netStream = await resp.Content.ReadAsStreamAsync(ct);
        await using var fileStream = File.Create(destPath);

        var buffer = new byte[65536];
        long downloaded = 0;
        var sw = Stopwatch.StartNew();
        long lastEmitMs = -200;

        while (true)
        {
            var n = await netStream.ReadAsync(buffer, ct);
            if (n <= 0) break;
            await fileStream.WriteAsync(buffer.AsMemory(0, n), ct);
            downloaded += n;

            var elapsedMs = sw.ElapsedMilliseconds;
            if (elapsedMs - lastEmitMs >= 100)
            {
                var elapsedSec = Math.Max(0.05, elapsedMs / 1000.0);
                var speed = (long)(downloaded / elapsedSec);
                long? eta = total.HasValue && speed > 0
                    ? Math.Max(0, (total.Value - downloaded) / speed)
                    : null;
                EmitProgress(packageId, "downloading", downloaded, total, speed, eta, null);
                lastEmitMs = elapsedMs;
            }
        }

        var totalSec = Math.Max(0.05, sw.Elapsed.TotalSeconds);
        EmitProgress(packageId, "downloading", downloaded, total, (long)(downloaded / totalSec), 0, null);
    }

    private void EmitProgress(string packageId, string stage, long downloaded, long? total, long speedBps, long? eta, string? message)
    {
        ProgressChanged?.Invoke(new DownloadProgress
        {
            PackageId = packageId,
            Stage = stage,
            Downloaded = downloaded,
            Total = total,
            SpeedBps = speedBps,
            EtaSeconds = eta,
            Message = message
        });
    }
}
