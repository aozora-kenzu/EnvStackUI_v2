using System.Text;
using EnvStackUI.Core.Config;
using EnvStackUI.Core.Scanning;

namespace EnvStackUI.Core.Services;

/// <summary>
/// Mengelola pembuatan dan sinkronisasi file php.ini (baik global maupun per-versi PHP pinned).
/// </summary>
public static class PhpIniManager
{
    private static readonly string[] DefaultExtensions =
    [
        "curl", "fileinfo", "gd", "intl", "mbstring", "mysqli",
        "openssl", "pdo_mysql", "pdo_sqlite", "zip"
    ];

    public static string PinnedPhpIniFilename(BinaryItem bin)
    {
        var raw = $"{bin.Version}-{bin.Variant ?? "nts"}";
        var sb = new StringBuilder(raw.Length);
        foreach (var c in raw)
        {
            sb.Append(char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_' ? c : '-');
        }
        return $"php-{sb}.ini";
    }

    public static string EnsurePhpIni(string phpDir, PortablePaths paths, AppConfig config)
        => EnsurePhpIniForVersion(phpDir, paths, config, "php.ini");

    public static string EnsurePhpIniForVersion(string phpDir, PortablePaths paths, AppConfig config, string fileName)
    {
        Directory.CreateDirectory(paths.EtcPhp);
        var iniPath = Path.Combine(paths.EtcPhp, fileName);
        var extDir = PortablePaths.SlashPath(Path.Combine(phpDir, "ext"));
        var targetExtLine = $"extension_dir = \"{extDir}\"";
        var targetSmtpLine = $"smtp_port = {config.Ports.MailpitSmtp}";

        if (!File.Exists(iniPath))
        {
            var devIni = Path.Combine(phpDir, "php.ini-development");
            var content = File.Exists(devIni)
                ? File.ReadAllText(devIni, Encoding.UTF8)
                : "[PHP]\nmax_execution_time = 120\nmemory_limit = 512M\nupload_max_filesize = 128M\npost_max_size = 128M\n";

            var sb = new StringBuilder(content);
            sb.AppendLine();
            sb.AppendLine("; --- EnvStackUI Overrides ---");
            sb.AppendLine(targetExtLine);
            sb.AppendLine("SMTP = 127.0.0.1");
            sb.AppendLine(targetSmtpLine);
            sb.AppendLine("cgi.fix_pathinfo = 1");
            foreach (var ext in DefaultExtensions)
            {
                sb.Append("extension=").AppendLine(ext);
            }

            File.WriteAllText(iniPath, sb.ToString(), new UTF8Encoding(false));
            return iniPath;
        }

        // Sinkronisasi extension_dir dan smtp_port ketika versi PHP atau port Mailpit berubah
        var raw = File.ReadAllText(iniPath, Encoding.UTF8);
        var lines = raw.Replace("\r\n", "\n").Split('\n');
        var updated = new List<string>(lines.Length + 2);
        var foundExt = false;
        var foundSmtp = false;
        var modified = false;

        foreach (var line in lines)
        {
            var trimmed = line.Trim();
            if (!trimmed.StartsWith(';') && trimmed.StartsWith("extension_dir", StringComparison.Ordinal) && trimmed.Contains('='))
            {
                foundExt = true;
                if (!trimmed.Equals(targetExtLine, StringComparison.Ordinal))
                {
                    updated.Add(targetExtLine);
                    modified = true;
                    continue;
                }
            }
            else if (!trimmed.StartsWith(';') && trimmed.StartsWith("smtp_port", StringComparison.Ordinal) && trimmed.Contains('='))
            {
                foundSmtp = true;
                if (!trimmed.Equals(targetSmtpLine, StringComparison.Ordinal))
                {
                    updated.Add(targetSmtpLine);
                    modified = true;
                    continue;
                }
            }
            updated.Add(line);
        }

        if (!foundExt)
        {
            updated.Add(targetExtLine);
            modified = true;
        }
        if (!foundSmtp)
        {
            updated.Add(targetSmtpLine);
            modified = true;
        }

        if (modified)
        {
            var next = string.Join("\n", updated);
            if (!next.EndsWith('\n')) next += "\n";
            File.WriteAllText(iniPath, next, new UTF8Encoding(false));
        }

        return iniPath;
    }
}
