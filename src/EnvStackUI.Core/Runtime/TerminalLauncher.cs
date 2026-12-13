using System.Diagnostics;
using System.Text;
using EnvStackUI.Core.Config;
using EnvStackUI.Core.Scanning;
using EnvStackUI.Core.Services;
using EnvStackUI.Core.Sites;

namespace EnvStackUI.Core.Runtime;

/// <summary>
/// Meluncurkan terminal portable (Windows Terminal, PowerShell, Git Bash terisolasi, CMD)
/// dengan injeksi PATH runtime aktif, PHP versi pinned per-proyek, serta shim CLI envstack.cmd.
/// </summary>
public static class TerminalLauncher
{
    private static readonly string[] RuntimeOrder =
    [
        "php", "node", "composer", "git", "python", "go",
        "mysql", "postgres", "redis", "nginx", "apache", "mailpit"
    ];

    public static string NormPathKey(string raw)
        => raw.Trim().TrimEnd('\\', '/').ToLowerInvariant();

    public static List<string> BinDirsForItem(BinaryItem bin, string kind)
    {
        var dirs = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        PushBinDirs(dirs, seen, bin, kind);
        return dirs;
    }

    private static void PushBinDirs(List<string> dirs, HashSet<string> seen, BinaryItem bin, string kind)
    {
        foreach (var candidate in new[] { bin.BinDir, bin.RootDir })
        {
            if (Directory.Exists(candidate) && seen.Add(NormPathKey(candidate)))
            {
                dirs.Add(candidate);
            }
        }

        if (kind.Equals("python", StringComparison.OrdinalIgnoreCase))
        {
            var scripts = Path.Combine(bin.RootDir, "Scripts");
            if (Directory.Exists(scripts) && seen.Add(NormPathKey(scripts)))
            {
                dirs.Add(scripts);
            }
        }
    }

    public static (BinaryItem Item, string BashExe)? ResolveGitBashBinary(AppConfig config, Inventory inventory)
    {
        var gitBins = inventory.Binaries.TryGetValue("git", out var list) ? list : [];

        static string? BashFor(BinaryItem item)
        {
            var p = Path.Combine(item.RootDir, "git-bash.exe");
            return File.Exists(p) ? p : null;
        }

        // Prioritas 1: Git aktif yang bersifat portable
        var active = BinaryScanner.GetActiveBinary(inventory, config, "git");
        if (active is not null && active.Source == "portable" && BashFor(active) is { } p1)
            return (active, p1);

        // Prioritas 2: Git portable mana pun yang terpasang di EnvStackUI
        foreach (var bin in gitBins)
        {
            if (bin.Source == "portable" && BashFor(bin) is { } p2)
                return (bin, p2);
        }

        // Prioritas 3: Git eksternal aktif
        if (active is not null && BashFor(active) is { } p3)
            return (active, p3);

        // Prioritas 4: Git eksternal lainnya
        foreach (var bin in gitBins)
        {
            if (BashFor(bin) is { } p4)
                return (bin, p4);
        }

        return null;
    }

    public static List<string> BuildGitBashBinDirs(BinaryItem gitItem, AppConfig config, Inventory inventory, string? cwd = null)
    {
        var otherGitDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (inventory.Binaries.TryGetValue("git", out var gitBins))
        {
            foreach (var item in gitBins)
            {
                if (!item.Id.Equals(gitItem.Id, StringComparison.OrdinalIgnoreCase))
                {
                    foreach (var d in BinDirsForItem(item, "git")) otherGitDirs.Add(NormPathKey(d));
                    otherGitDirs.Add(NormPathKey(item.RootDir));
                }
            }
        }

        var dirs = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var d in BinDirsForItem(gitItem, "git"))
        {
            if (seen.Add(NormPathKey(d))) dirs.Add(d);
        }

        foreach (var d in BuildActiveBinDirsForCwd(config, inventory, cwd))
        {
            var key = NormPathKey(d);
            if (!otherGitDirs.Contains(key) && seen.Add(key))
            {
                dirs.Add(d);
            }
        }
        return dirs;
    }

    private static BinaryItem? FindPinnedPhpForCwd(string cwd, AppConfig config, Inventory inventory)
    {
        var phpBins = inventory.Binaries.TryGetValue("php", out var list) ? list : [];
        if (phpBins.Count == 0) return null;

        var rcPin = SiteScanner.ReadEnvStackRcPhp(cwd);
        if (rcPin is not null)
        {
            var bin = SiteScanner.FindPhpBinaryForPin(rcPin, phpBins);
            if (bin is not null) return bin;
        }

        var tld = PortablePaths.NormalizeTld(config.Tld);
        var folder = Path.GetFileName(cwd.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        if (!string.IsNullOrEmpty(folder))
        {
            var label = SiteScanner.SanitizeDomainLabel(folder);
            var domainKey = $"{label}.{tld}".ToLowerInvariant();
            if (config.SitePhpVersions.TryGetValue(domainKey, out var rawPin))
            {
                return SiteScanner.FindPhpBinaryForPin(rawPin, phpBins);
            }
        }

        return null;
    }

    public static List<string> BuildActiveBinDirsForCwd(AppConfig config, Inventory inventory, string? cwd = null)
    {
        var dirs = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (!string.IsNullOrWhiteSpace(cwd) && Directory.Exists(cwd))
        {
            var pinnedPhp = FindPinnedPhpForCwd(cwd, config, inventory);
            if (pinnedPhp is not null)
            {
                PushBinDirs(dirs, seen, pinnedPhp, "php");
            }
        }

        foreach (var kind in RuntimeOrder)
        {
            var active = BinaryScanner.GetActiveBinary(inventory, config, kind);
            if (active is not null)
            {
                PushBinDirs(dirs, seen, active, kind);
            }
        }

        return dirs;
    }

    public static List<string> BuildActiveBinDirs(AppConfig config, Inventory inventory)
        => BuildActiveBinDirsForCwd(config, inventory, null);

    public static string BuildCombinedPath(IReadOnlyList<string> binDirs)
    {
        var current = Environment.GetEnvironmentVariable("PATH") ?? string.Empty;
        return binDirs.Count == 0 ? current : $"{string.Join(';', binDirs)};{current}";
    }

    /// <summary>
    /// Menyusun perintah PowerShell agar PATH portable tetap disuntikkan meskipun Windows Terminal (wt.exe)
    /// sudah terbuka sebagai instance tunggal dan mengabaikan environment proses peluncur.
    /// </summary>
    public static string BuildPowerShellPathPrefixCommand(IReadOnlyList<string> binDirs, string banner)
    {
        var escapedBanner = banner.Replace("'", "''");
        if (binDirs.Count == 0)
        {
            return $"Write-Host '{escapedBanner}' -ForegroundColor Cyan";
        }

        var prefix = string.Join(';', binDirs).Replace("'", "''");
        return $"$env:PATH = '{prefix};' + $env:PATH; Write-Host '{escapedBanner}' -ForegroundColor Cyan";
    }

    public static string? EnsureCliShim(string tmpDir)
    {
        var exe = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exe)) return null;
        try
        {
            Directory.CreateDirectory(tmpDir);
            var shimPath = Path.Combine(tmpDir, "envstack.cmd");
            File.WriteAllText(shimPath, $"@echo off\r\n\"{exe}\" %*\r\n", Encoding.ASCII);
            return tmpDir;
        }
        catch
        {
            return null;
        }
    }

    public static void OpenTerminal(
        string profile,
        string cwd,
        PortablePaths paths,
        AppConfig config,
        Inventory inventory)
    {
        var workDir = Directory.Exists(cwd) ? cwd : paths.ActiveWwwRoot(config);
        if (!Directory.Exists(workDir)) workDir = paths.Root;

        var binDirs = BuildActiveBinDirsForCwd(config, inventory, workDir);
        var shimDir = EnsureCliShim(paths.Tmp);
        if (shimDir is not null && !binDirs.Any(d => NormPathKey(d) == NormPathKey(shimDir)))
        {
            binDirs.Add(shimDir);
        }

        var combinedPath = BuildCombinedPath(binDirs);
        const string banner = "EnvStackUI Portable Shell";
        var psStartupCmd = BuildPowerShellPathPrefixCommand(binDirs, banner);

        switch ((profile ?? "wt").ToLowerInvariant())
        {
            case "wt":
                try
                {
                    var wtPsi = new ProcessStartInfo
                    {
                        FileName = "wt.exe",
                        UseShellExecute = false
                    };
                    wtPsi.ArgumentList.Add("-d");
                    wtPsi.ArgumentList.Add(workDir);
                    wtPsi.ArgumentList.Add("powershell.exe");
                    wtPsi.ArgumentList.Add("-NoExit");
                    wtPsi.ArgumentList.Add("-Command");
                    wtPsi.ArgumentList.Add(psStartupCmd);
                    wtPsi.Environment["PATH"] = combinedPath;
                    using var _ = Process.Start(wtPsi);
                    return;
                }
                catch
                {
                    OpenTerminal("powershell", workDir, paths, config, inventory);
                    return;
                }

            case "gitbash":
                var portableGit = ResolveGitBashBinary(config, inventory);
                if (portableGit is not null)
                {
                    var gbDirs = BuildGitBashBinDirs(portableGit.Value.Item, config, inventory, workDir);
                    if (shimDir is not null && !gbDirs.Any(d => NormPathKey(d) == NormPathKey(shimDir)))
                    {
                        gbDirs.Add(shimDir);
                    }
                    var gbPsi = new ProcessStartInfo
                    {
                        FileName = portableGit.Value.BashExe,
                        UseShellExecute = false
                    };
                    gbPsi.ArgumentList.Add($"--cd={workDir}");
                    gbPsi.Environment["PATH"] = BuildCombinedPath(gbDirs);
                    using var _ = Process.Start(gbPsi);
                    return;
                }

                var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
                var pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
                var sysBash = new[]
                {
                    Path.Combine(pf, "Git", "git-bash.exe"),
                    Path.Combine(pf86, "Git", "git-bash.exe")
                }.FirstOrDefault(File.Exists);

                if (sysBash is not null)
                {
                    var sysPsi = new ProcessStartInfo
                    {
                        FileName = sysBash,
                        UseShellExecute = false
                    };
                    sysPsi.ArgumentList.Add($"--cd={workDir}");
                    sysPsi.Environment["PATH"] = combinedPath;
                    using var _ = Process.Start(sysPsi);
                    return;
                }

                throw new FileNotFoundException("Git Bash (git-bash.exe) not found. Install Git in Packages or select PowerShell.");

            case "cmd":
                var cmdPsi = new ProcessStartInfo
                {
                    FileName = "cmd.exe",
                    WorkingDirectory = workDir,
                    UseShellExecute = false
                };
                cmdPsi.ArgumentList.Add("/K");
                cmdPsi.ArgumentList.Add($"title {banner}");
                cmdPsi.Environment["PATH"] = combinedPath;
                using (var _ = Process.Start(cmdPsi)) { }
                return;

            default:
                var psExe = HasCommand("pwsh.exe") ? "pwsh.exe" : "powershell.exe";
                var psPsi = new ProcessStartInfo
                {
                    FileName = psExe,
                    WorkingDirectory = workDir,
                    UseShellExecute = false
                };
                psPsi.ArgumentList.Add("-NoExit");
                psPsi.ArgumentList.Add("-Command");
                psPsi.ArgumentList.Add($"Write-Host '{banner}' -ForegroundColor Cyan");
                psPsi.Environment["PATH"] = combinedPath;
                using (var _ = Process.Start(psPsi)) { }
                return;
        }
    }

    private static bool HasCommand(string exe)
    {
        try
        {
            var (code, _, _) = ProcessUtilities.RunProcess("where.exe", [exe], timeoutMs: 3000);
            return code == 0;
        }
        catch
        {
            return false;
        }
    }
}
