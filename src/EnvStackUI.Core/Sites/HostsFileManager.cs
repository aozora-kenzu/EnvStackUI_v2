using System.Text;
using EnvStackUI.Core.Config;
using EnvStackUI.Core.Security;

namespace EnvStackUI.Core.Sites;

/// <summary>
/// Menyinkronkan blok domain terkelola EnvStackUI pada berkas hosts Windows dengan UAC on-demand.
/// </summary>
public static class HostsFileManager
{
    public const string HostsPath = @"C:\Windows\System32\drivers\etc\hosts";
    public const string MarkerStart = "# >>> EnvStackUI Managed Hosts";
    public const string MarkerEnd = "# <<< EnvStackUI Managed Hosts";

    public static List<string> ExtractManagedDomains(string hostsContent)
    {
        var domains = new List<string>();
        var inBlock = false;
        foreach (var rawLine in hostsContent.Split(['\r', '\n']))
        {
            var trimmed = rawLine.Trim();
            if (trimmed == MarkerStart)
            {
                inBlock = true;
                continue;
            }
            if (trimmed == MarkerEnd) break;

            if (inBlock && !string.IsNullOrEmpty(trimmed) && !trimmed.StartsWith('#'))
            {
                var parts = trimmed.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length >= 2)
                {
                    domains.Add(parts[1]);
                }
            }
        }
        return domains;
    }

    public static string MergeHostsBlock(string existing, IReadOnlyList<string> domains)
    {
        var kept = new List<string>();
        var inBlock = false;

        foreach (var line in existing.Replace("\r\n", "\n").Split('\n'))
        {
            var trimmed = line.Trim();
            if (trimmed == MarkerStart)
            {
                inBlock = true;
                continue;
            }
            if (trimmed == MarkerEnd)
            {
                inBlock = false;
                continue;
            }
            if (!inBlock)
            {
                kept.Add(line);
            }
        }

        while (kept.Count > 0 && string.IsNullOrWhiteSpace(kept[^1]))
        {
            kept.RemoveAt(kept.Count - 1);
        }

        var sb = new StringBuilder(string.Join("\r\n", kept));
        if (domains.Count > 0)
        {
            if (sb.Length > 0) sb.Append("\r\n\r\n");
            sb.Append(MarkerStart).Append("\r\n");
            foreach (var d in domains)
            {
                sb.Append("127.0.0.1 ").Append(d).Append("\r\n");
            }
            sb.Append(MarkerEnd).Append("\r\n");
        }
        else if (sb.Length > 0)
        {
            sb.Append("\r\n");
        }

        return sb.ToString();
    }

    public static HostsSyncStatus CheckSyncStatus(IReadOnlyList<SiteInfo> sites, string tld, string? customHostsPath = null)
    {
        var cleanTld = PortablePaths.NormalizeTld(tld);
        if (cleanTld.Equals("localhost", StringComparison.OrdinalIgnoreCase))
        {
            return new HostsSyncStatus
            {
                InSync = true,
                NeedsUac = false
            };
        }

        var path = customHostsPath ?? HostsPath;
        var existing = ReadHostsFileSafe(path);
        var desired = sites.Select(s => s.Domain).ToList();
        var managed = ExtractManagedDomains(existing);

        var desiredSet = new HashSet<string>(desired, StringComparer.OrdinalIgnoreCase);
        var managedSet = new HashSet<string>(managed, StringComparer.OrdinalIgnoreCase);

        var pendingAdd = desired.Where(d => !managedSet.Contains(d)).ToList();
        var pendingRemove = managed.Where(d => !desiredSet.Contains(d)).ToList();
        var inSync = pendingAdd.Count == 0 && pendingRemove.Count == 0;

        return new HostsSyncStatus
        {
            InSync = inSync,
            NeedsUac = !inSync,
            PendingAdd = pendingAdd,
            PendingRemove = pendingRemove,
            ManagedDomains = managed
        };
    }

    public static HostsSyncStatus SyncHostsFile(PortablePaths paths, IReadOnlyList<SiteInfo> sites, string tld)
    {
        var status = CheckSyncStatus(sites, tld);
        if (status.InSync) return status;

        var existing = File.Exists(HostsPath)
            ? File.ReadAllText(HostsPath, Encoding.UTF8)
            : string.Empty;
        var desired = sites.Select(s => s.Domain).ToList();
        var updated = MergeHostsBlock(existing, desired);

        Directory.CreateDirectory(paths.Tmp);
        var staged = Path.Combine(paths.Tmp, "hosts.staged");
        File.WriteAllText(staged, updated, new UTF8Encoding(false));

        try
        {
            var stagedEsc = staged.Replace("'", "''");
            var hostsEsc = HostsPath.Replace("'", "''");
            var psScript =
                $"Copy-Item -LiteralPath '{stagedEsc}' -Destination '{hostsEsc}' -Force\r\n" +
                "ipconfig /flushdns | Out-Null";
            ElevatedPowerShellRunner.RunElevated(psScript);
        }
        finally
        {
            try { if (File.Exists(staged)) File.Delete(staged); } catch { }
        }

        return CheckSyncStatus(sites, tld);
    }

    private static string ReadHostsFileSafe(string path)
    {
        if (!File.Exists(path)) return string.Empty;
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(fs, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            return reader.ReadToEnd();
        }
        catch
        {
            return string.Empty;
        }
    }
}
