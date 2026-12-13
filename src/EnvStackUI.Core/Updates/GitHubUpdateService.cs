using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using EnvStackUI.Core.Config;
using EnvStackUI.Core.Services;

namespace EnvStackUI.Core.Updates;

/// <summary>
/// Mengecek rilis terbaru dari GitHub Releases, memverifikasi SHA-256 &amp; header PE Windows,
/// serta melakukan atomic swap self-update (.exe -> .old) dengan rollback otomatis.
/// </summary>
public sealed class GitHubUpdateService
{
    private static readonly string UserAgent = $"EnvStackUI/{PortablePaths.AppVersion}";
    private readonly HttpClient _http;

    public event Action<UpdateProgress>? ProgressChanged;

    public GitHubUpdateService(HttpClient? httpClient = null)
    {
        _http = httpClient ?? new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
    }

    public static Version? ParseSemVer(string? raw)
    {
        var cleaned = (raw ?? string.Empty).Trim().TrimStart('v', 'V');
        var dashIdx = cleaned.IndexOf('-');
        if (dashIdx > 0) cleaned = cleaned[..dashIdx];
        return Version.TryParse(cleaned, out var v) ? v : null;
    }

    public static bool? CompareVersions(string current, string latestTag)
    {
        var cur = ParseSemVer(current);
        var lat = ParseSemVer(latestTag);
        if (cur is null || lat is null) return null;
        return lat > cur;
    }

    public static string ComputeSha256File(string filePath)
    {
        using var fs = File.OpenRead(filePath);
        var hash = SHA256.HashData(fs);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    public static string? ParseChecksumForAsset(string text, string assetName)
    {
        var target = assetName.Trim().ToLowerInvariant();
        foreach (var rawLine in text.Split(['\r', '\n']))
        {
            var trimmed = rawLine.Trim();
            if (string.IsNullOrEmpty(trimmed) || trimmed.StartsWith('#')) continue;
            var parts = trimmed.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 0) continue;

            var hash = parts[0].ToLowerInvariant();
            if (hash.Length != 64 || !hash.All(Uri.IsHexDigit)) continue;

            if (parts.Length >= 2)
            {
                var fileCol = parts[1].TrimStart('*');
                var cleanFile = Path.GetFileName(fileCol.Replace('\\', '/')).ToLowerInvariant();
                if (cleanFile == target) return hash;
            }
            else
            {
                return hash;
            }
        }
        return null;
    }

    public static void ValidatePeExecutable(string filePath, long minBytes = 1_000_000)
    {
        if (!File.Exists(filePath))
            throw new FileNotFoundException($"Missing update binary: {filePath}");

        var len = new FileInfo(filePath).Length;
        if (len < minBytes)
            throw new InvalidDataException($"Downloaded binary looks incomplete ({len} bytes).");

        using var fs = File.OpenRead(filePath);
        var magic = new byte[2];
        if (fs.Read(magic, 0, 2) < 2 || magic[0] != (byte)'M' || magic[1] != (byte)'Z')
        {
            throw new InvalidDataException("Downloaded file is not a valid Windows PE executable.");
        }
    }

    public static string OldBackupPath(string currentExe) => currentExe + ".old";

    public static string SwapExecutableFiles(string currentExe, string stagedExe)
    {
        var oldExe = OldBackupPath(currentExe);
        if (File.Exists(oldExe)) File.Delete(oldExe);

        File.Move(currentExe, oldExe);
        try
        {
            File.Move(stagedExe, currentExe);
        }
        catch
        {
            try
            {
                File.Copy(stagedExe, currentExe, overwrite: true);
                try { File.Delete(stagedExe); } catch { }
            }
            catch (Exception copyEx)
            {
                // Rollback agar user tidak pernah kehilangan executable
                try { File.Move(oldExe, currentExe); } catch { }
                throw new IOException($"Failed to place new update binary (rolled back cleanly): {copyEx.Message}", copyEx);
            }
        }

        return oldExe;
    }

    public static void RollbackExecutableSwap(string currentExe, string oldExe)
    {
        if (!File.Exists(oldExe)) return;
        try { if (File.Exists(currentExe)) File.Delete(currentExe); } catch { }
        try { File.Move(oldExe, currentExe); } catch { }
    }

    public static void HandlePrelaunchWait(string[] args)
    {
        int? waitPid = null;
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (args[i] == "--wait-pid" && int.TryParse(args[i + 1], out var pid))
            {
                waitPid = pid;
                break;
            }
        }

        if (waitPid is null) return;

        for (var i = 0; i < 80; i++)
        {
            if (!ProcessUtilities.IsPidAlive(waitPid.Value)) break;
            Thread.Sleep(100);
        }

        Thread.Sleep(250);
        var currentExe = Environment.ProcessPath;
        if (!string.IsNullOrEmpty(currentExe))
        {
            var oldExe = OldBackupPath(currentExe);
            for (var i = 0; i < 5; i++)
            {
                if (!File.Exists(oldExe)) break;
                try { File.Delete(oldExe); break; } catch { Thread.Sleep(150); }
            }
        }
    }

    public static void CleanupOldUpdateFiles(PortablePaths paths)
    {
        var currentExe = Environment.ProcessPath;
        if (!string.IsNullOrEmpty(currentExe))
        {
            var oldExe = OldBackupPath(currentExe);
            if (File.Exists(oldExe))
            {
                try { File.Delete(oldExe); } catch { }
            }
        }

        if (Directory.Exists(paths.TmpUpdates))
        {
            foreach (var file in Directory.EnumerateFiles(paths.TmpUpdates))
            {
                try { File.Delete(file); } catch { }
            }
        }
    }

    public async Task<UpdateCheckResult> CheckForUpdatesAsync(string repo, CancellationToken ct = default)
    {
        var cleanRepo = repo.Trim().Trim('/');
        var releasePage = $"https://github.com/{cleanRepo}/releases";
        var apiUrl = $"https://api.github.com/repos/{cleanRepo}/releases/latest";

        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, apiUrl);
            req.Headers.TryAddWithoutValidation("User-Agent", UserAgent);
            req.Headers.TryAddWithoutValidation("Accept", "application/vnd.github+json");

            using var resp = await _http.SendAsync(req, ct);
            if (resp.StatusCode == HttpStatusCode.NotFound)
            {
                return new UpdateCheckResult
                {
                    Status = "no_releases",
                    CurrentVersion = PortablePaths.AppVersion,
                    ReleaseUrl = releasePage
                };
            }

            if (!resp.IsSuccessStatusCode)
            {
                return ErrorResult(releasePage, $"GitHub API returned HTTP {(int)resp.StatusCode}");
            }

            var raw = await resp.Content.ReadAsStringAsync(ct);
            var root = JsonNode.Parse(raw);
            var tag = root?["tag_name"]?.GetValue<string>() ?? string.Empty;
            var assets = root?["assets"]?.AsArray()
                .Select(a => (
                    Name: a?["name"]?.GetValue<string>() ?? string.Empty,
                    Url: a?["browser_download_url"]?.GetValue<string>() ?? string.Empty,
                    Size: a?["size"]?.GetValue<long>()))
                .ToList() ?? [];

            var bestAsset = PickWindowsAsset(assets);
            var checksumAsset = PickChecksumAsset(assets, bestAsset?.Name);
            var isNewer = CompareVersions(PortablePaths.AppVersion, tag) == true;

            return new UpdateCheckResult
            {
                Status = isNewer ? "update_available" : "up_to_date",
                CurrentVersion = PortablePaths.AppVersion,
                LatestVersion = tag.TrimStart('v', 'V'),
                ReleaseName = root?["name"]?.GetValue<string>(),
                ReleaseNotes = root?["body"]?.GetValue<string>(),
                ReleaseUrl = root?["html_url"]?.GetValue<string>() ?? releasePage,
                AssetName = bestAsset?.Name,
                AssetUrl = bestAsset?.Url,
                AssetSize = bestAsset?.Size,
                ChecksumUrl = checksumAsset?.Url,
                PublishedAt = root?["published_at"]?.GetValue<string>()
            };
        }
        catch (Exception ex)
        {
            return ErrorResult(releasePage, ex.Message);
        }
    }

    public async Task<string> DownloadAndStageUpdateAsync(
        PortablePaths paths,
        string assetUrl,
        string assetName,
        string? checksumUrl,
        CancellationToken ct = default)
    {
        var safeName = Path.GetFileName(assetName);
        if (string.IsNullOrWhiteSpace(safeName))
            throw new ArgumentException("Invalid asset name.");

        if (string.IsNullOrWhiteSpace(checksumUrl))
            throw new InvalidOperationException(
                "Update release is missing a SHA-256 checksum asset; refusing unverified installation.");

        Directory.CreateDirectory(paths.TmpUpdates);
        var isZip = safeName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);
        var rawDest = Path.Combine(paths.TmpUpdates, isZip ? "staged_download.zip" : "EnvStackUI.new.exe");
        var stagedExe = Path.Combine(paths.TmpUpdates, "EnvStackUI.new.exe");

        try { if (File.Exists(rawDest)) File.Delete(rawDest); } catch { }
        try { if (File.Exists(stagedExe)) File.Delete(stagedExe); } catch { }

        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, assetUrl);
            req.Headers.TryAddWithoutValidation("User-Agent", UserAgent);
            using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
            resp.EnsureSuccessStatusCode();

            var total = resp.Content.Headers.ContentLength;
            await using (var net = await resp.Content.ReadAsStreamAsync(ct))
            await using (var fs = File.Create(rawDest))
            {
                var buf = new byte[65536];
                long downloaded = 0;
                var sw = Stopwatch.StartNew();
                long lastEmit = -200;

                while (true)
                {
                    var n = await net.ReadAsync(buf, ct);
                    if (n <= 0) break;
                    await fs.WriteAsync(buf.AsMemory(0, n), ct);
                    downloaded += n;
                    if (sw.ElapsedMilliseconds - lastEmit >= 100)
                    {
                        var speed = (long)(downloaded / Math.Max(0.05, sw.Elapsed.TotalSeconds));
                        ProgressChanged?.Invoke(new UpdateProgress { Stage = "downloading", Downloaded = downloaded, Total = total, SpeedBps = speed });
                        lastEmit = sw.ElapsedMilliseconds;
                    }
                }

                if (total.HasValue && downloaded != total.Value)
                {
                    throw new IOException($"Incomplete update download ({downloaded} of {total.Value} bytes).");
                }
                ProgressChanged?.Invoke(new UpdateProgress { Stage = "verifying", Downloaded = downloaded, Total = total, SpeedBps = 0 });
            }

            // Verifikasi SHA-256 wajib (fail-closed): gagalkan update jika checksum tidak bisa diunduh, tidak valid, atau tidak cocok
            using var csReq = new HttpRequestMessage(HttpMethod.Get, checksumUrl);
            csReq.Headers.TryAddWithoutValidation("User-Agent", UserAgent);
            using var csResp = await _http.SendAsync(csReq, ct);
            if (!csResp.IsSuccessStatusCode)
            {
                throw new InvalidDataException(
                    $"Failed to download SHA-256 checksum file (HTTP {(int)csResp.StatusCode}); aborting update.");
            }

            var csText = await csResp.Content.ReadAsStringAsync(ct);
            var expected = ParseChecksumForAsset(csText, safeName)
                ?? throw new InvalidDataException($"SHA-256 checksum entry for '{safeName}' was not found or malformed.");

            var actual = await Task.Run(() => ComputeSha256File(rawDest), ct);
            if (!actual.Equals(expected, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException($"Update SHA-256 verification failed (expected {expected}, got {actual}).");
            }
        }
        catch
        {
            try { if (File.Exists(rawDest)) File.Delete(rawDest); } catch { }
            throw;
        }

        if (isZip)
        {
            try
            {
                await Task.Run(() => ExtractExeFromZip(rawDest, stagedExe), ct);
            }
            finally
            {
                try { if (File.Exists(rawDest)) File.Delete(rawDest); } catch { }
            }
        }

        try
        {
            ValidatePeExecutable(stagedExe);
        }
        catch
        {
            try { File.Delete(stagedExe); } catch { }
            throw;
        }

        return stagedExe;
    }

    private static void ExtractExeFromZip(string zipPath, string outExe)
    {
        using var zip = ZipFile.OpenRead(zipPath);
        var entry = zip.Entries.FirstOrDefault(e => e.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidDataException("No .exe executable found inside update archive.");

        using var src = entry.Open();
        using var dst = File.Create(outExe);
        src.CopyTo(dst);
    }

    private static (string Name, string Url, long? Size)? PickWindowsAsset(List<(string Name, string Url, long? Size)> assets)
    {
        return assets.FirstOrDefault(a => a.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) &&
                                          (a.Name.Contains("portable", StringComparison.OrdinalIgnoreCase) ||
                                           a.Name.Contains("win", StringComparison.OrdinalIgnoreCase) ||
                                           a.Name.Contains("x64", StringComparison.OrdinalIgnoreCase))) is { Name.Length: > 0 } hit1 ? hit1
            : assets.FirstOrDefault(a => a.Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) is { Name.Length: > 0 } hit2 ? hit2
            : assets.FirstOrDefault(a => a.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) &&
                                         (a.Name.Contains("portable", StringComparison.OrdinalIgnoreCase) ||
                                          a.Name.Contains("win", StringComparison.OrdinalIgnoreCase) ||
                                          a.Name.Contains("x64", StringComparison.OrdinalIgnoreCase))) is { Name.Length: > 0 } hit3 ? hit3
            : assets.FirstOrDefault(a => a.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)) is { Name.Length: > 0 } hit4 ? hit4
            : null;
    }

    private static (string Name, string Url, long? Size)? PickChecksumAsset(
        List<(string Name, string Url, long? Size)> assets,
        string? assetName)
    {
        if (!string.IsNullOrEmpty(assetName))
        {
            var exact = assets.FirstOrDefault(a => a.Name.Equals(assetName + ".sha256", StringComparison.OrdinalIgnoreCase));
            if (!string.IsNullOrEmpty(exact.Name)) return exact;
        }

        var fallback = assets.FirstOrDefault(a =>
            a.Name.Equals("checksums.txt", StringComparison.OrdinalIgnoreCase) ||
            a.Name.Equals("sha256sums.txt", StringComparison.OrdinalIgnoreCase) ||
            a.Name.EndsWith(".sha256", StringComparison.OrdinalIgnoreCase));
        return string.IsNullOrEmpty(fallback.Name) ? null : fallback;
    }

    private static UpdateCheckResult ErrorResult(string releasePage, string msg) => new()
    {
        Status = "error",
        CurrentVersion = PortablePaths.AppVersion,
        ReleaseUrl = releasePage,
        Error = msg
    };
}
