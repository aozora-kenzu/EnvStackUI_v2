using EnvStackUI.Core.Config;
using EnvStackUI.Core.Scanning;
using EnvStackUI.Core.Sites;

namespace EnvStackUI.Core.Tests;

public sealed class ScannerAndSitesTests
{
    [Fact]
    public void BinaryScanner_DetectsPortableAndExternalBinaries_AndAutoSelectsLatest()
    {
        using var tmp = new TestTempRoot();
        var cfg = ConfigStore.LoadConfig(tmp.Paths);

        // Buat 2 versi PHP portable (8.3.12 NTS & 8.4.4 TS)
        var php83 = Path.Combine(tmp.Paths.Bin, "php", "php-8.3.12-nts");
        var php84 = Path.Combine(tmp.Paths.Bin, "php", "php-8.4.4-ts");
        Directory.CreateDirectory(php83);
        Directory.CreateDirectory(php84);
        File.WriteAllText(Path.Combine(php83, "php.exe"), "");
        File.WriteAllText(Path.Combine(php83, "php-cgi.exe"), "");
        File.WriteAllText(Path.Combine(php84, "php.exe"), "");
        File.WriteAllText(Path.Combine(php84, "php-cgi.exe"), "");
        File.WriteAllText(Path.Combine(php84, "php8ts.dll"), "");

        // Buat Nginx portable + folder external bin/node/node-v22.12.0
        var nginxDir = Path.Combine(tmp.Paths.Bin, "nginx", "nginx-1.26.2");
        Directory.CreateDirectory(nginxDir);
        File.WriteAllText(Path.Combine(nginxDir, "nginx.exe"), "");

        var extRoot = Path.Combine(tmp.RootDir, "ext_stack");
        var extNode = Path.Combine(extRoot, "node", "node-v22.12.0");
        Directory.CreateDirectory(extNode);
        File.WriteAllText(Path.Combine(extNode, "node.exe"), "");
        cfg.ExternalBinRoots.Add(extRoot);

        var (inv, changed) = BinaryScanner.ScanInventory(tmp.Paths, cfg);
        Assert.True(changed);
        Assert.Equal(2, inv.Binaries["php"].Count);
        Assert.StartsWith("8.4.4", inv.Binaries["php"][0].Version);
        Assert.Equal("TS", inv.Binaries["php"][0].Variant);
        Assert.Equal("NTS", inv.Binaries["php"][1].Variant);

        Assert.Single(inv.Binaries["nginx"]);
        Assert.Single(inv.Binaries["node"]);
        Assert.Equal("external", inv.Binaries["node"][0].Source);
        Assert.Equal(inv.Binaries["php"][0].Id, cfg.ActiveVersions["php"]);
    }

    [Fact]
    public void SiteScanner_DetectsFrameworks_ReadsEnvStackRc_AndResolvesPinnedPorts()
    {
        using var tmp = new TestTempRoot();
        var cfg = ConfigStore.LoadConfig(tmp.Paths);

        // Siapkan 2 versi PHP untuk uji pin
        var php83 = Path.Combine(tmp.Paths.Bin, "php", "php-8.3.12");
        var php84 = Path.Combine(tmp.Paths.Bin, "php", "php-8.4.4");
        Directory.CreateDirectory(php83);
        Directory.CreateDirectory(php84);
        File.WriteAllText(Path.Combine(php83, "php.exe"), "");
        File.WriteAllText(Path.Combine(php83, "php-cgi.exe"), "");
        File.WriteAllText(Path.Combine(php84, "php.exe"), "");
        File.WriteAllText(Path.Combine(php84, "php-cgi.exe"), "");
        var (inv, _) = BinaryScanner.ScanInventory(tmp.Paths, cfg);

        // Buat proyek Laravel dengan .envstackrc pin ke 8.3.12
        var laravelDir = Path.Combine(tmp.Paths.WwwDefault, "shop-app");
        Directory.CreateDirectory(Path.Combine(laravelDir, "public"));
        File.WriteAllText(Path.Combine(laravelDir, "artisan"), "");
        File.WriteAllText(Path.Combine(laravelDir, "public", "index.php"), "<?php echo 'ok';");
        SiteScanner.WriteEnvStackRcPhp(laravelDir, "8.3.12");
        Assert.Equal("8.3.12", SiteScanner.ReadEnvStackRcPhp(laravelDir));

        // Buat proyek WordPress linked site di luar www/
        var wpDir = Path.Combine(tmp.RootDir, "external_blog");
        Directory.CreateDirectory(wpDir);
        File.WriteAllText(Path.Combine(wpDir, "wp-config.php"), "<?php");
        cfg.LinkedSites.Add(wpDir);

        Assert.True(SiteScanner.SyncEnvStackRcPinsToConfig(tmp.Paths.WwwDefault, cfg, inv));
        var sites = SiteScanner.ScanSites(tmp.Paths.WwwDefault, cfg, inv, tmp.Paths.EtcSsl, tmp.Paths.Root, (80, 443));

        var laravelSite = Assert.Single(sites, s => s.Name == "shop-app");
        Assert.Equal("shop-app.test", laravelSite.Domain);
        Assert.Equal("Laravel", laravelSite.Framework);
        Assert.EndsWith("public", laravelSite.DocRoot);
        Assert.Equal(9001, laravelSite.PhpCgiPort); // Port khusus pin (9000 + 1)
        Assert.NotNull(laravelSite.PhpVersionId);

        var wpSite = Assert.Single(sites, s => s.Name == "external_blog");
        Assert.Equal("WordPress", wpSite.Framework);
        Assert.True(wpSite.IsLinked);
        Assert.Equal(9000, wpSite.PhpCgiPort);
    }

    [Fact]
    public void VhostGenerator_RendersNginxAndApacheConfigsWithSslAndPinnedPort()
    {
        using var tmp = new TestTempRoot();
        var cfg = ConfigStore.LoadConfig(tmp.Paths);
        cfg.AutoSsl = true;

        var site = new SiteInfo
        {
            Name = "demo",
            Domain = "demo.test",
            Path = Path.Combine(tmp.Paths.WwwDefault, "demo"),
            DocRoot = Path.Combine(tmp.Paths.WwwDefault, "demo", "public"),
            PhpCgiPort = 9001
        };

        var nginxConf = VhostGenerator.RenderNginxSiteConf(site, cfg, tmp.Paths.EtcSsl);
        Assert.Contains("server_name demo.test *.demo.test;", nginxConf);
        Assert.Contains("fastcgi_pass 127.0.0.1:9001;", nginxConf);
        Assert.Contains("listen 443 ssl;", nginxConf);

        var apacheConf = VhostGenerator.RenderApacheSiteConf(site, cfg, tmp.Paths.EtcSsl, useFcgi: false);
        Assert.Contains("ServerName demo.test", apacheConf);
        Assert.Contains("ServerAlias *.demo.test", apacheConf);
        Assert.Contains("proxy:fcgi://127.0.0.1:9001/", apacheConf);
        Assert.Contains("SSLEngine on", apacheConf);
    }

    [Fact]
    public void HostsFileManager_MergesAndChecksSync_WithoutTouchingOtherEntries()
    {
        using var tmp = new TestTempRoot();
        var fakeHosts = Path.Combine(tmp.RootDir, "hosts.tmp");
        var initial = "127.0.0.1 localhost\r\n10.0.0.5 custom.internal\r\n";
        var merged = HostsFileManager.MergeHostsBlock(initial, ["app1.test", "app2.test"]);

        Assert.Contains("10.0.0.5 custom.internal", merged);
        Assert.Contains(HostsFileManager.MarkerStart, merged);
        Assert.Contains("127.0.0.1 app1.test", merged);
        Assert.Contains("127.0.0.1 app2.test", merged);

        var extracted = HostsFileManager.ExtractManagedDomains(merged);
        Assert.Equal(["app1.test", "app2.test"], extracted);

        File.WriteAllText(fakeHosts, merged);
        var sites = new List<SiteInfo>
        {
            new() { Name = "app1", Domain = "app1.test" },
            new() { Name = "app2", Domain = "app2.test" }
        };
        var syncedStatus = HostsFileManager.CheckSyncStatus(sites, "test", fakeHosts);
        Assert.True(syncedStatus.InSync);
        Assert.Empty(syncedStatus.PendingAdd);

        sites.Add(new SiteInfo { Name = "app3", Domain = "app3.test" });
        var outOfSync = HostsFileManager.CheckSyncStatus(sites, "test", fakeHosts);
        Assert.False(outOfSync.InSync);
        Assert.Equal(["app3.test"], outOfSync.PendingAdd);
    }

    [Fact]
    public void DefaultSiteSeeder_SeedsOnceAndRespectsUserDeletion()
    {
        using var tmp = new TestTempRoot();
        var cfg = ConfigStore.LoadConfig(tmp.Paths);

        Assert.True(DefaultSiteSeeder.EnsureDefaultWebsite(tmp.Paths.WwwDefault, cfg));
        var indexPhp = Path.Combine(tmp.Paths.WwwDefault, "index.php");
        Assert.True(File.Exists(indexPhp));
        Assert.True(cfg.DefaultSiteSeeded);

        // User menghapus index.php -> tidak boleh dibuat ulang
        File.Delete(indexPhp);
        Assert.False(DefaultSiteSeeder.EnsureDefaultWebsite(tmp.Paths.WwwDefault, cfg));
        Assert.False(File.Exists(indexPhp));
    }
}
