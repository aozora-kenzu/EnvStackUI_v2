using System.Buffers.Binary;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using EnvStackUI.Core.Config;
using EnvStackUI.Core.Security;

namespace EnvStackUI.Core.Tests;

public sealed class ConfigAndSecurityTests
{
    [Fact]
    public void PortablePaths_UsesDataDirectory_ForAllAppState()
    {
        using var tmp = new TestTempRoot();
        Assert.Equal(Path.Combine(tmp.RootDir, "data", "envstack.json"), tmp.Paths.ConfigFile);
        Assert.Equal(Path.Combine(tmp.RootDir, "data", "window-state.json"), tmp.Paths.WindowStateFile);
        Assert.Equal(Path.Combine(tmp.RootDir, "data", "logs"), tmp.Paths.Logs);
        Assert.Equal(Path.Combine(tmp.RootDir, "data", "cache", "packages_cache.json"), tmp.Paths.PackagesCacheFile);
        Assert.Equal(Path.Combine(tmp.RootDir, "data", "mysql"), tmp.Paths.DataMysql);
        Assert.Equal(Path.Combine(tmp.RootDir, "data", "postgres"), tmp.Paths.DataPostgres);
        Assert.Equal(Path.Combine(tmp.RootDir, "data", "redis"), tmp.Paths.DataRedis);
        Assert.True(Directory.Exists(tmp.Paths.Data));
        Assert.True(Directory.Exists(tmp.Paths.WwwDefault));
        Assert.True(Directory.Exists(tmp.Paths.Bin));
    }

    [Fact]
    public void ConfigStore_RoundTrip_PreservesCustomValuesAndDefaults()
    {
        using var tmp = new TestTempRoot();
        var cfg = ConfigStore.LoadConfig(tmp.Paths);
        Assert.Equal("test", cfg.Tld);
        Assert.Equal("default", cfg.FontScale);
        Assert.Equal("aozora-kenzu/EnvStackUI_v2", cfg.GitHubRepo);
        Assert.True(cfg.AutoSsl);

        // Pastikan konfigurasi lama aozora-kenzu/EnvStackUI otomatis dimigrasi ke EnvStackUI_v2
        cfg.GitHubRepo = "aozora-kenzu/EnvStackUI";
        ConfigStore.SaveConfig(tmp.Paths, cfg);
        Assert.Equal("aozora-kenzu/EnvStackUI_v2", ConfigStore.LoadConfig(tmp.Paths).GitHubRepo);

        cfg.Tld = ".DevLocal";
        cfg.FontScale = "comfortable";
        cfg.Ports.NginxHttp = 8080;
        cfg.LinkedSites.Add(@"C:\Projects\demo");

        ConfigStore.SaveConfig(tmp.Paths, cfg);

        var loaded = ConfigStore.LoadConfig(tmp.Paths);
        Assert.Equal("devlocal", loaded.Tld);
        Assert.Equal("comfortable", loaded.FontScale);
        Assert.Equal(8080, loaded.Ports.NginxHttp);
        Assert.Contains(@"C:\Projects\demo", loaded.LinkedSites);
    }

    [Fact]
    public void SecretProtector_DpapiRoundTrip_AndLogRedaction()
    {
        var encrypted = SecretProtector.ProtectString("my-token-123");
        Assert.StartsWith("dpapi:", encrypted);
        Assert.Equal("my-token-123", SecretProtector.UnprotectString(encrypted));
        Assert.Equal("legacy-plain", SecretProtector.UnprotectString("legacy-plain"));

        var log = "Authorization: Bearer abc.def.12345; PGPASSWORD=topsecret; password=hello_world; token=ghp_1234567890123456789012345";
        var redacted = SecretProtector.RedactSecrets(log);
        Assert.DoesNotContain("abc.def.12345", redacted);
        Assert.DoesNotContain("topsecret", redacted);
        Assert.DoesNotContain("hello_world", redacted);
        Assert.DoesNotContain("ghp_1234567890123456789012345", redacted);
        Assert.Contains("[REDACTED]", redacted);
    }

    [Fact]
    public void LocalSslManager_GeneratesRootCaAndSignedSiteCert()
    {
        using var tmp = new TestTempRoot();
        var sslDir = tmp.Paths.EtcSsl;

        LocalSslManager.EnsureRootCa(sslDir);
        var caPath = LocalSslManager.CaCertPath(sslDir);
        Assert.True(File.Exists(caPath));
        Assert.True(File.Exists(LocalSslManager.CaKeyPath(sslDir)));

        var (certPath, keyPath) = LocalSslManager.EnsureSiteCert(sslDir, "localhost", ["localhost.test"]);
        Assert.True(File.Exists(certPath));
        Assert.True(File.Exists(keyPath));

        using var ca = X509CertificateLoader.LoadCertificateFromFile(caPath);
        using var leaf = X509Certificate2.CreateFromPemFile(certPath, keyPath);
        Assert.NotNull(LocalSslManager.GetCertThumbprintSha1(caPath));
        Assert.Equal(40, LocalSslManager.GetCertThumbprintSha1(caPath)!.Length);
        Assert.Contains("localhost", leaf.Subject);
        Assert.Contains(LocalSslManager.CaCommonName, leaf.Issuer);

        // Pastikan ekstensi AKI (2.5.29.35) & SAN (2.5.29.17) termasuk localhost.test dan 127.0.0.1 ada
        Assert.Contains(leaf.Extensions.OfType<X509Extension>(), e => e.Oid?.Value == "2.5.29.35");
        var sanExt = Assert.Single(leaf.Extensions.OfType<X509Extension>(), e => e.Oid?.Value == "2.5.29.17");
        var sanText = sanExt.Format(false);
        Assert.Contains("localhost.test", sanText);
        Assert.Contains("127.0.0.1", sanText);

        // Verifikasi rantai sertifikat X509Chain penuh terhadap Root CA lokal
        using var chain = new X509Chain();
        chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
        chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
        chain.ChainPolicy.CustomTrustStore.Add(ca);
        Assert.True(chain.Build(leaf));

        var status = LocalSslManager.GetSslStatus(sslDir);
        Assert.True(status.CaExists);
        Assert.Equal(1, status.CertCount);
    }

    [Fact]
    public void WildcardDnsManager_BuildDnsResponse_ResolvesMatchingTldAndSubdomains()
    {
        var queryA = BuildDnsQuery("api.v2.myapp.test", qtype: 1);
        var respA = WildcardDnsManager.BuildDnsResponse(queryA, "test");
        Assert.NotNull(respA);
        Assert.Equal(0, respA![3] & 0x0F); // NOERROR
        Assert.Equal((ushort)1, BinaryPrimitives.ReadUInt16BigEndian(respA.AsSpan(6, 2))); // ANCOUNT = 1
        Assert.Equal(new byte[] { 127, 0, 0, 1 }, respA[^4..]);

        // AAAA query pada domain cocok -> NOERROR tetapi ANCOUNT=0
        var queryAaaa = BuildDnsQuery("myapp.test", qtype: 28);
        var respAaaa = WildcardDnsManager.BuildDnsResponse(queryAaaa, "test");
        Assert.NotNull(respAaaa);
        Assert.Equal(0, respAaaa![3] & 0x0F);
        Assert.Equal((ushort)0, BinaryPrimitives.ReadUInt16BigEndian(respAaaa.AsSpan(6, 2)));

        // Domain di luar TLD -> NXDOMAIN (rcode = 3)
        var queryOther = BuildDnsQuery("example.com", qtype: 1);
        var respOther = WildcardDnsManager.BuildDnsResponse(queryOther, "test");
        Assert.NotNull(respOther);
        Assert.Equal(3, respOther![3] & 0x0F);
        Assert.Equal((ushort)0, BinaryPrimitives.ReadUInt16BigEndian(respOther.AsSpan(6, 2)));

        // Paket terpotong -> null
        Assert.Null(WildcardDnsManager.BuildDnsResponse(new byte[5], "test"));
    }

    private static byte[] BuildDnsQuery(string domain, ushort qtype)
    {
        using var ms = new MemoryStream();
        ms.Write([0x12, 0x34, 0x01, 0x00, 0x00, 0x01, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00]);
        foreach (var label in domain.Split('.'))
        {
            var bytes = Encoding.ASCII.GetBytes(label);
            ms.WriteByte((byte)bytes.Length);
            ms.Write(bytes);
        }
        ms.WriteByte(0);
        Span<byte> tail = stackalloc byte[4];
        BinaryPrimitives.WriteUInt16BigEndian(tail[..2], qtype);
        BinaryPrimitives.WriteUInt16BigEndian(tail[2..], 1); // IN
        ms.Write(tail);
        return ms.ToArray();
    }
}
