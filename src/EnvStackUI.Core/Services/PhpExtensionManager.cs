using System.Text;
using EnvStackUI.Core.Config;
using EnvStackUI.Core.Scanning;

namespace EnvStackUI.Core.Services;

/// <summary>
/// Membaca dan mengubah status ekstensi PHP (regular &amp; zend_extension seperti Xdebug/OPcache) pada etc/php/php.ini.
/// </summary>
public static class PhpExtensionManager
{
    private static bool IsZendExtension(string name)
        => name.Equals("opcache", StringComparison.OrdinalIgnoreCase)
           || name.Equals("xdebug", StringComparison.OrdinalIgnoreCase);

    public static string NormalizeExtToken(string raw)
    {
        var commentIdx = raw.IndexOfAny([';', '#']);
        var noComment = commentIdx >= 0 ? raw[..commentIdx] : raw;
        var unquoted = noComment.Trim().Trim('"', '\'');
        var filePart = Path.GetFileName(unquoted.Replace('\\', '/')).Trim().ToLowerInvariant();
        if (filePart.EndsWith(".dll", StringComparison.Ordinal))
            filePart = filePart[..^4];
        else if (filePart.EndsWith(".so", StringComparison.Ordinal))
            filePart = filePart[..^3];
        if (filePart.StartsWith("php_", StringComparison.Ordinal))
            filePart = filePart[4..];
        return filePart;
    }

    private static (bool Commented, bool IsZend, string Token)? ParseIniExtensionLine(string line)
    {
        var trimmed = line.Trim();
        var commented = false;
        var rest = trimmed;
        if (trimmed.StartsWith(';'))
        {
            commented = true;
            rest = trimmed[1..].Trim();
        }

        bool isZend;
        string val;
        if (rest.StartsWith("zend_extension", StringComparison.OrdinalIgnoreCase))
        {
            var rhs = rest["zend_extension".Length..].TrimStart();
            if (!rhs.StartsWith('=')) return null;
            isZend = true;
            val = rhs[1..];
        }
        else if (rest.StartsWith("extension", StringComparison.OrdinalIgnoreCase))
        {
            var rhs = rest["extension".Length..].TrimStart();
            if (!rhs.StartsWith('=')) return null;
            isZend = false;
            val = rhs[1..];
        }
        else
        {
            return null;
        }

        var token = NormalizeExtToken(val);
        return string.IsNullOrEmpty(token) ? null : (commented, isZend, token);
    }

    private static int ParseXdebugPort(string iniContent)
    {
        foreach (var line in iniContent.Split(['\r', '\n']))
        {
            var trimmed = line.Trim();
            if (trimmed.StartsWith(';') || trimmed.StartsWith('#')) continue;
            if (trimmed.StartsWith("xdebug.client_port", StringComparison.OrdinalIgnoreCase))
            {
                var rhs = trimmed["xdebug.client_port".Length..].TrimStart();
                if (rhs.StartsWith('='))
                {
                    var val = rhs[1..];
                    var cIdx = val.IndexOfAny([';', '#']);
                    var clean = (cIdx >= 0 ? val[..cIdx] : val).Trim();
                    if (int.TryParse(clean, out var port) && port > 0 && port <= 65535)
                    {
                        return port;
                    }
                }
            }
        }
        return 9003;
    }

    public static PhpExtensionsPayload ListExtensions(PortablePaths paths, AppConfig config, Inventory inventory)
    {
        var phpBin = BinaryScanner.GetActiveBinary(inventory, config, "php")
            ?? throw new InvalidOperationException("No active PHP binary installed or selected.");
        var extDir = Path.Combine(phpBin.RootDir, "ext");
        var iniPath = PhpIniManager.EnsurePhpIni(phpBin.RootDir, paths, config);
        var iniContent = File.ReadAllText(iniPath, Encoding.UTF8);

        return BuildPayload(phpBin.Version, extDir, iniPath, iniContent);
    }

    public static PhpExtensionsPayload SetExtensionEnabled(
        PortablePaths paths,
        AppConfig config,
        Inventory inventory,
        string name,
        bool enabled)
    {
        var phpBin = BinaryScanner.GetActiveBinary(inventory, config, "php")
            ?? throw new InvalidOperationException("No active PHP binary installed or selected.");
        var extDir = Path.Combine(phpBin.RootDir, "ext");
        var iniPath = PhpIniManager.EnsurePhpIni(phpBin.RootDir, paths, config);
        var iniContent = File.ReadAllText(iniPath, Encoding.UTF8);

        var target = NormalizeExtToken(name);
        if (string.IsNullOrEmpty(target))
        {
            throw new ArgumentException("Invalid PHP extension name.", nameof(name));
        }

        var zend = IsZendExtension(target);
        var directive = zend ? "zend_extension" : "extension";
        var canonicalLine = zend ? $"{directive}=php_{target}.dll" : $"{directive}={target}";

        var rawLines = iniContent.Replace("\r\n", "\n").Split('\n');
        var outLines = new List<string>(rawLines.Length + 8);
        var found = false;
        var hasXdebugMode = false;

        foreach (var line in rawLines)
        {
            var trimmed = line.Trim();
            if (!trimmed.StartsWith(';') && trimmed.StartsWith("xdebug.mode", StringComparison.OrdinalIgnoreCase) && trimmed.Contains('='))
            {
                hasXdebugMode = true;
            }

            var parsed = ParseIniExtensionLine(line);
            if (parsed is not null && parsed.Value.Token.Equals(target, StringComparison.OrdinalIgnoreCase))
            {
                if (enabled)
                {
                    if (!found)
                    {
                        outLines.Add(canonicalLine);
                        found = true;
                    }
                    continue;
                }
                else
                {
                    outLines.Add(";" + canonicalLine);
                    found = true;
                    continue;
                }
            }

            outLines.Add(line);
        }

        if (enabled && !found)
        {
            outLines.Add(canonicalLine);
        }

        if (enabled && target.Equals("xdebug", StringComparison.OrdinalIgnoreCase) && !hasXdebugMode)
        {
            outLines.Add(string.Empty);
            outLines.Add("[xdebug]");
            outLines.Add("xdebug.mode=debug,develop");
            outLines.Add("xdebug.start_with_request=yes");
            outLines.Add("xdebug.client_host=127.0.0.1");
            outLines.Add("xdebug.client_port=9003");
        }

        var nextIni = string.Join("\n", outLines);
        if (!nextIni.EndsWith('\n')) nextIni += "\n";
        File.WriteAllText(iniPath, nextIni, new UTF8Encoding(false));

        return BuildPayload(phpBin.Version, extDir, iniPath, nextIni);
    }

    private static PhpExtensionsPayload BuildPayload(string phpVersion, string extDir, string iniPath, string iniContent)
    {
        var activeSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in iniContent.Split(['\r', '\n']))
        {
            var parsed = ParseIniExtensionLine(line);
            if (parsed is not null && !parsed.Value.Commented)
            {
                activeSet.Add(parsed.Value.Token);
            }
        }

        var extensions = new List<PhpExtensionItem>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (Directory.Exists(extDir))
        {
            foreach (var file in Directory.EnumerateFiles(extDir, "*.dll"))
            {
                var fname = Path.GetFileName(file);
                var extName = NormalizeExtToken(fname);
                if (string.IsNullOrEmpty(extName) || !seen.Add(extName)) continue;
                extensions.Add(new PhpExtensionItem
                {
                    Name = extName,
                    DllName = fname,
                    IsZend = IsZendExtension(extName),
                    Enabled = activeSet.Contains(extName)
                });
            }
        }

        extensions.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));

        var xdebug = extensions.FirstOrDefault(e => e.Name.Equals("xdebug", StringComparison.OrdinalIgnoreCase));
        return new PhpExtensionsPayload
        {
            IniPath = iniPath,
            PhpVersion = phpVersion,
            ExtDir = extDir,
            XdebugAvailable = xdebug is not null,
            XdebugEnabled = xdebug?.Enabled ?? false,
            XdebugPort = ParseXdebugPort(iniContent),
            Extensions = extensions
        };
    }
}
