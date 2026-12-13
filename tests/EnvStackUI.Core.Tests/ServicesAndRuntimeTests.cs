using EnvStackUI.Core.Config;
using EnvStackUI.Core.Packages;
using EnvStackUI.Core.Runtime;
using EnvStackUI.Core.Scanning;
using EnvStackUI.Core.Services;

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
}
