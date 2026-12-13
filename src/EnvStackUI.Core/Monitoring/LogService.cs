using System.Text;
using System.Text.Json.Serialization;
using EnvStackUI.Core.Config;

namespace EnvStackUI.Core.Monitoring;

public sealed class LogFileInfo
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("size_bytes")]
    public long SizeBytes { get; set; }

    [JsonPropertyName("exists")]
    public bool Exists { get; set; }
}

public sealed class LogTailPayload
{
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    [JsonPropertyName("content")]
    public string Content { get; set; } = string.Empty;

    [JsonPropertyName("total_lines")]
    public int TotalLines { get; set; }
}

/// <summary>
/// Mengelola pencatatan log aplikasi & pembacaan log service dengan redaksi secret otomatis.
/// </summary>
public sealed class LogService
{
    private static readonly string[] KnownLogs =
    [
        "envstack.log",
        "nginx-error.log",
        "nginx-access.log",
        "apache-error.log",
        "apache-access.log",
        "php-cgi.log",
        "mysql-error.log",
        "postgres-error.log",
        "redis.log",
        "mailpit.log"
    ];

    private readonly object _appendLock = new();

    public event Action<string>? LogAppended;

    public void AppendAppLog(string logsDir, string level, string message)
    {
        Directory.CreateDirectory(logsDir);
        var safeMsg = SecretProtector.RedactSecrets(message);
        var ts = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
        var line = $"[{ts}] [{level}] {safeMsg}{Environment.NewLine}";
        var path = Path.Combine(logsDir, "envstack.log");

        lock (_appendLock)
        {
            try
            {
                var payload = Encoding.UTF8.GetBytes(line);
                using var fs = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
                fs.Write(payload, 0, payload.Length);
            }
            catch
            {
                // Abaikan error I/O sementara
            }
        }

        LogAppended?.Invoke(line);
    }

    public static List<LogFileInfo> ListLogs(string logsDir)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var items = new List<LogFileInfo>();

        foreach (var name in KnownLogs)
        {
            var path = Path.Combine(logsDir, name);
            var exists = File.Exists(path);
            long size = 0;
            if (exists)
            {
                try { size = new FileInfo(path).Length; } catch { }
            }

            items.Add(new LogFileInfo
            {
                Name = name,
                SizeBytes = size,
                Exists = exists
            });
            seen.Add(name);
        }

        if (Directory.Exists(logsDir))
        {
            try
            {
                foreach (var file in Directory.EnumerateFiles(logsDir, "*.log"))
                {
                    var name = Path.GetFileName(file);
                    if (seen.Add(name))
                    {
                        long size = 0;
                        try { size = new FileInfo(file).Length; } catch { }
                        items.Add(new LogFileInfo
                        {
                            Name = name,
                            SizeBytes = size,
                            Exists = true
                        });
                    }
                }
            }
            catch
            {
                // Abaikan error baca direktori
            }
        }

        return items;
    }

    public static LogTailPayload ReadLogTail(string logsDir, string name, int maxLines = 400, int maxTailBytes = 512 * 1024)
    {
        var safeName = Path.GetFileName(string.IsNullOrWhiteSpace(name) ? "envstack.log" : name);
        var path = Path.Combine(logsDir, safeName);
        if (!File.Exists(path))
        {
            return new LogTailPayload { Name = safeName, Content = string.Empty, TotalLines = 0 };
        }

        string raw;
        var truncatedHead = false;
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var chunkLimit = Math.Max(4096, maxTailBytes);
            if (fs.Length > chunkLimit)
            {
                // Lompat ke ekor berkas agar file log berukuran besar tidak memenuhi memori
                fs.Seek(-chunkLimit, SeekOrigin.End);
                truncatedHead = true;
            }
            using var reader = new StreamReader(fs, Encoding.UTF8, detectEncodingFromByteOrderMarks: !truncatedHead);
            raw = reader.ReadToEnd();
        }
        catch
        {
            return new LogTailPayload { Name = safeName, Content = string.Empty, TotalLines = 0 };
        }

        if (truncatedHead)
        {
            var firstNl = raw.IndexOf('\n');
            if (firstNl >= 0 && firstNl + 1 < raw.Length)
            {
                raw = raw[(firstNl + 1)..];
            }
        }

        var lines = raw.Replace("\r\n", "\n").Split('\n');
        // Hapus baris kosong trailing akibat newline akhir
        var count = lines.Length;
        if (count > 0 && lines[count - 1].Length == 0) count--;

        var take = Math.Max(1, maxLines);
        var start = Math.Max(0, count - take);
        var slice = lines.Skip(start).Take(count - start).Select(SecretProtector.RedactSecrets);

        return new LogTailPayload
        {
            Name = safeName,
            Content = string.Join("\n", slice),
            TotalLines = count
        };
    }

    public static void ClearLog(string logsDir, string name)
    {
        var safeName = Path.GetFileName(string.IsNullOrWhiteSpace(name) ? "envstack.log" : name);
        var path = Path.Combine(logsDir, safeName);
        if (!File.Exists(path)) return;

        using var fs = new FileStream(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
        fs.SetLength(0);
    }
}
