using System.Text;
using EnvStackUI.Core.Config;
using EnvStackUI.Core.Monitoring;
using EnvStackUI.Core.Packages;
using EnvStackUI.Core.Runtime;
using EnvStackUI.Core.Scanning;
using EnvStackUI.Core.Services;
using EnvStackUI.Core.Sites;

namespace EnvStackUI.Core.Tests;

public sealed class ServicesAndRuntimeTests
{
    [Fact]
    public void PhpExtensionManager_ListsTogglesRegularAndXdebugWithAutoPortBlock()
    {
        using var tmp = new TestTempRoot();
        var cfg = ConfigStore.LoadConfig(tmp.Paths);

        var phpDir = Path.Combine(tmp.Paths.Bin, "php", "php-8.4.4");
        var extDir = Path.Combine(phpDir, "ext");
        Directory.CreateDirectory(extDir);
        File.WriteAllText(Path.Combine(phpDir, "php.exe"), "");
        File.WriteAllText(Path.Combine(phpDir, "php-cgi.exe"), "");
        File.WriteAllText(Path.Combine(extDir, "php_curl.dll"), "");
        File.WriteAllText(Path.Combine(extDir, "php_gd.dll"), "");
        File.WriteAllText(Path.Combine(extDir, "php_xdebug.dll"), "");

        var (inv, _) = BinaryScanner.ScanInventory(tmp.Paths, cfg);

        var initial = PhpExtensionManager.ListExtensions(tmp.Paths, cfg, inv);
        Assert.True(initial.XdebugAvailable);
        Assert.False(initial.XdebugEnabled);
        Assert.Contains(initial.Extensions, e => e.Name == "gd" && e.Enabled);

        // Nonaktifkan gd
        var afterDisableGd = PhpExtensionManager.SetExtensionEnabled(tmp.Paths, cfg, inv, "gd", false);
        Assert.Contains(afterDisableGd.Extensions, e => e.Name == "gd" && !e.Enabled);

        // Aktifkan Xdebug -> zend_extension=php_xdebug.dll + blok [xdebug] port 9003
        var afterXdebug = PhpExtensionManager.SetExtensionEnabled(tmp.Paths, cfg, inv, "xdebug", true);
        Assert.True(afterXdebug.XdebugEnabled);
        Assert.Equal(9003, afterXdebug.XdebugPort);
        var iniText = File.ReadAllText(afterXdebug.IniPath);
        Assert.Contains("zend_extension=php_xdebug.dll", iniText);
        Assert.Contains("xdebug.client_port=9003", iniText);
    }

    [Fact]
    public void DatabaseManager_ValidatesIdentifiers_AndProtectsSystemSchemas()
    {
        Assert.Equal("app_db_01", DatabaseManager.ValidateDbName("  app_db_01 "));
        Assert.Throws<ArgumentException>(() => DatabaseManager.ValidateDbName(""));
        Assert.Throws<ArgumentException>(() => DatabaseManager.ValidateDbName("1starts_with_digit"));
        Assert.Throws<ArgumentException>(() => DatabaseManager.ValidateDbName("bad;DROP TABLE x;"));
        Assert.Throws<ArgumentException>(() => DatabaseManager.ValidateDbName(new string('a', 64)));

        Assert.Equal("my_project", DatabaseManager.ValidateDeletableDbName("mysql", "my_project"));
        Assert.Throws<InvalidOperationException>(() => DatabaseManager.ValidateDeletableDbName("mysql", "mysql"));
        Assert.Throws<InvalidOperationException>(() => DatabaseManager.ValidateDeletableDbName("mysql", "information_schema"));
        Assert.Throws<InvalidOperationException>(() => DatabaseManager.ValidateDeletableDbName("postgres", "postgres"));
        Assert.Throws<InvalidOperationException>(() => DatabaseManager.ValidateDeletableDbName("postgres", "template1"));
    }

    [Fact]
    public void AdminerManager_WritesGitHubDarkThemeAndLoopbackPlugin()
    {
        using var tmp = new TestTempRoot();
        var adminerDir = tmp.Paths.UsrAdminer;

        AdminerManager.WriteAdminerThemeCss(adminerDir, "comfortable");
        AdminerManager.WriteAdminerPluginsPhp(adminerDir);

        var css = File.ReadAllText(Path.Combine(adminerDir, "adminer.css"));
        Assert.Contains(AdminerManager.ThemeVersion, css);
        Assert.Contains("#0d1117", css);
        Assert.Contains("Ioskeley Mono", css);
        Assert.Contains("14px", css);
        Assert.Contains("h2 {", css);
        Assert.Contains("background: transparent !important;", css);
        Assert.Contains(".odd td", css);

        var pluginsPhp = File.ReadAllText(Path.Combine(adminerDir, "adminer-plugins.php"));
        Assert.Contains(AdminerManager.PluginsVersion, pluginsPhp);
        Assert.Contains("127.0.0.1", pluginsPhp);
        Assert.Contains("REMOTE_ADDR", pluginsPhp);
    }

    [Fact]
    public void UserPathManager_ApplyPathUpdate_PreservesUserEntriesAndSwapsCleanly()
    {
        var raw = @"C:\Windows\System32;C:\EnvStack\bin\php\php-8.3;C:\Tools\Custom";
        var (joined, added) = UserPathManager.ApplyPathUpdate(
            raw,
            removeDirs: [@"C:\EnvStack\bin\php\php-8.3\"],
            addDirs: [@"C:\EnvStack\bin\php\php-8.4", @"C:\Tools\Custom"]);

        Assert.Equal(@"C:\Windows\System32;C:\Tools\Custom;C:\EnvStack\bin\php\php-8.4", joined);
        Assert.Equal([@"C:\EnvStack\bin\php\php-8.4"], added);
    }

    [Fact]
    public void TerminalLauncher_PrefersPortableGitBash_OverExternal()
    {
        using var tmp = new TestTempRoot();
        var cfg = ConfigStore.LoadConfig(tmp.Paths);

        var portableGit = Path.Combine(tmp.Paths.Bin, "git", "git-2.48.1");
        Directory.CreateDirectory(Path.Combine(portableGit, "cmd"));
        File.WriteAllText(Path.Combine(portableGit, "git-bash.exe"), "");
        File.WriteAllText(Path.Combine(portableGit, "cmd", "git.exe"), "");

        var extRoot = Path.Combine(tmp.RootDir, "ext_git_root");
        var extGit = Path.Combine(extRoot, "git", "git-2.49.0");
        Directory.CreateDirectory(Path.Combine(extGit, "cmd"));
        File.WriteAllText(Path.Combine(extGit, "git-bash.exe"), "");
        File.WriteAllText(Path.Combine(extGit, "cmd", "git.exe"), "");
        cfg.ExternalBinRoots.Add(extRoot);

        var (inv, _) = BinaryScanner.ScanInventory(tmp.Paths, cfg);
        var resolved = TerminalLauncher.ResolveGitBashBinary(cfg, inv);
        Assert.NotNull(resolved);
        Assert.Equal("portable", resolved!.Value.Item.Source);
        Assert.Equal(Path.Combine(portableGit, "git-bash.exe"), resolved.Value.BashExe);
    }

    [Fact]
    public void TerminalLauncher_BuildPowerShellPathPrefixCommand_InjectsAndEscapesPaths()
    {
        var cmd = TerminalLauncher.BuildPowerShellPathPrefixCommand(
            [@"C:\Dev's Stack\php", @"C:\EnvStack\tmp"],
            "EnvStackUI Portable Shell");

        Assert.StartsWith("$env:PATH = 'C:\\Dev''s Stack\\php;C:\\EnvStack\\tmp;' + $env:PATH;", cmd);
        Assert.Contains("Write-Host 'EnvStackUI Portable Shell' -ForegroundColor Cyan", cmd);

        var emptyCmd = TerminalLauncher.BuildPowerShellPathPrefixCommand([], "Shell");
        Assert.Equal("Write-Host 'Shell' -ForegroundColor Cyan", emptyCmd);
    }

    [Fact]
    public void LogService_ReadLogTail_SeeksTrailingChunkForLargeFiles()
    {
        using var tmp = new TestTempRoot();
        var sb = new StringBuilder();
        for (var i = 1; i <= 500; i++)
        {
            sb.Append($"[2026-12-14 00:00:00] line-{i:D4} padding-{new string('x', 40)}\n");
        }
        sb.Append("[2026-12-14 00:00:01] final Authorization: Bearer supersecret123456\n");
        File.WriteAllText(Path.Combine(tmp.Paths.Logs, "big.log"), sb.ToString(), new UTF8Encoding(false));

        var tail = LogService.ReadLogTail(tmp.Paths.Logs, "big.log", maxLines: 5, maxTailBytes: 4096);
        var lines = tail.Content.Split('\n', StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(5, lines.Length);
        Assert.Contains("line-0497", lines[0]);
        Assert.Contains("line-0500", lines[3]);
        Assert.DoesNotContain("supersecret123456", lines[4]);
        Assert.Contains("[REDACTED]", lines[4]);
    }

    [Fact]
    public void ProcessUtilities_RunCapture_HandlesLargeStderrWithoutDeadlockAndEnforcesTimeout()
    {
        // Tulis >12 KB ke stderr bersamaan dengan stdout — tidak boleh deadlock
        var output = ProcessUtilities.RunCapture(
            "powershell.exe",
            "-NoProfile -Command \"1..200 | ForEach-Object { [Console]::Error.WriteLine('err-' + ('E' * 80)) }; Write-Output 'CAPTURE_OK'\"",
            timeoutMs: 8000);
        Assert.Contains("CAPTURE_OK", output);

        // Pastikan timeout benar-benar menghentikan proses lambat
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var timedOut = ProcessUtilities.RunCapture(
            "powershell.exe",
            "-NoProfile -Command \"Start-Sleep -Seconds 15; Write-Output 'LATE'\"",
            timeoutMs: 600);
        sw.Stop();
        Assert.Equal(string.Empty, timedOut);
        Assert.True(sw.ElapsedMilliseconds < 5000, $"RunCapture took too long: {sw.ElapsedMilliseconds}ms");
    }

    [Fact]
    public void HostsFileManager_CheckSyncStatus_HandlesMissingOrUnreadableGracefully()
    {
        using var tmp = new TestTempRoot();
        var missingPath = Path.Combine(tmp.RootDir, "no-hosts-here");
        var sites = new List<SiteInfo>
        {
            new() { Name = "app", Domain = "app.test", Path = tmp.Paths.WwwDefault, DocRoot = tmp.Paths.WwwDefault }
        };

        var statusMissing = HostsFileManager.CheckSyncStatus(sites, "test", missingPath);
        Assert.False(statusMissing.InSync);
        Assert.Contains("app.test", statusMissing.PendingAdd);

        // Kunci file secara eksklusif (FileShare.None) -> CheckSyncStatus tidak boleh melempar exception
        var lockedPath = Path.Combine(tmp.RootDir, "locked-hosts");
        File.WriteAllText(lockedPath, "127.0.0.1 localhost\r\n");
        using (new FileStream(lockedPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var statusLocked = HostsFileManager.CheckSyncStatus(sites, "test", lockedPath);
            Assert.False(statusLocked.InSync);
            Assert.Contains("app.test", statusLocked.PendingAdd);
        }
    }
}
