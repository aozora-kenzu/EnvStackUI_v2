using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json.Serialization;
using Microsoft.Win32;

namespace EnvStackUI.Core.Security;

public sealed class SslStatus
{
    [JsonPropertyName("ca_exists")]
    public bool CaExists { get; set; }

    [JsonPropertyName("ca_trusted")]
    public bool CaTrusted { get; set; }

    [JsonPropertyName("firefox_installed")]
    public bool FirefoxInstalled { get; set; }

    [JsonPropertyName("firefox_roots_enabled")]
    public bool FirefoxRootsEnabled { get; set; }

    [JsonPropertyName("ca_cert_path")]
    public string CaCertPath { get; set; } = string.Empty;

    [JsonPropertyName("cert_count")]
    public int CertCount { get; set; }

    [JsonIgnore]
    public bool FirefoxNeedsTrust => FirefoxInstalled && !FirefoxRootsEnabled;

    [JsonIgnore]
    public bool FullyTrusted => CaTrusted && !FirefoxNeedsTrust;
}

/// <summary>
/// Menghasilkan Root CA lokal (EnvStackUI Local Dev CA) dan sertifikat TLS per-domain
/// sesuai standar RFC 5280 / Mozilla PKIX (lengkap dengan SKI, AKI, SAN, dan EKU)
/// serta mendukung trust otomatis ke Windows Root Store dan policy Enterprise Roots Firefox.
/// </summary>
public static class LocalSslManager
{
    public const string CaCommonName = "EnvStackUI Local Dev CA";
    private const string AkiOid = "2.5.29.35";
    private const string SanOid = "2.5.29.17";
    private const string FirefoxPolicyRegPath = @"SOFTWARE\Policies\Mozilla\Firefox\Certificates";

    public static string CaCertPath(string sslDir) => Path.Combine(sslDir, "ca.crt");
    public static string CaKeyPath(string sslDir) => Path.Combine(sslDir, "ca.key");
    public static string SiteCertPath(string sslDir, string domain) => Path.Combine(sslDir, "certs", $"{domain}.crt");
    public static string SiteKeyPath(string sslDir, string domain) => Path.Combine(sslDir, "certs", $"{domain}.key");

    public static void EnsureRootCa(string sslDir)
    {
        var certsDir = Path.Combine(sslDir, "certs");
        Directory.CreateDirectory(certsDir);

        var crt = CaCertPath(sslDir);
        var key = CaKeyPath(sslDir);

        if (File.Exists(crt) && File.Exists(key))
        {
            return;
        }

        using var rsa = RSA.Create(2048);
        var subject = new X500DistinguishedName($"CN={CaCommonName}, O=EnvStackUI");
        var req = new CertificateRequest(subject, rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        req.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
        req.CertificateExtensions.Add(new X509KeyUsageExtension(
            X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign | X509KeyUsageFlags.DigitalSignature,
            true));
        var ski = new X509SubjectKeyIdentifierExtension(req.PublicKey, false);
        req.CertificateExtensions.Add(ski);
        req.CertificateExtensions.Add(X509AuthorityKeyIdentifierExtension.CreateFromSubjectKeyIdentifier(ski));

        var now = DateTimeOffset.UtcNow;
        using var caCert = req.CreateSelfSigned(now.AddDays(-1), now.AddDays(3650));

        File.WriteAllText(crt, caCert.ExportCertificatePem(), new UTF8Encoding(false));
        File.WriteAllText(key, rsa.ExportPkcs8PrivateKeyPem(), new UTF8Encoding(false));
    }

    public static void RegenerateRootCa(string sslDir)
    {
        var crt = CaCertPath(sslDir);
        var key = CaKeyPath(sslDir);
        if (File.Exists(crt)) File.Delete(crt);
        if (File.Exists(key)) File.Delete(key);

        var certsDir = Path.Combine(sslDir, "certs");
        if (Directory.Exists(certsDir))
        {
            foreach (var file in Directory.EnumerateFiles(certsDir))
            {
                try { File.Delete(file); } catch { }
            }
        }

        EnsureRootCa(sslDir);
    }

    public static (string CertPath, string KeyPath) EnsureSiteCert(
        string sslDir,
        string domain,
        IReadOnlyList<string>? extraDnsSans = null)
    {
        EnsureRootCa(sslDir);
        var caCrt = CaCertPath(sslDir);
        var caKey = CaKeyPath(sslDir);
        var certFile = SiteCertPath(sslDir, domain);
        var keyFile = SiteKeyPath(sslDir, domain);

        var requiredDns = BuildDnsSans(domain, extraDnsSans);

        if (File.Exists(certFile) && File.Exists(keyFile))
        {
            var olderThanCa = File.GetLastWriteTimeUtc(certFile) < File.GetLastWriteTimeUtc(caCrt);
            if (!olderThanCa && IsExistingLeafCertValid(certFile, caCrt, requiredDns))
            {
                return (certFile, keyFile);
            }
        }

        using var caCert = X509Certificate2.CreateFromPemFile(caCrt, caKey);
        using var leafRsa = RSA.Create(2048);

        var leafSubject = new X500DistinguishedName($"CN={domain}, O=EnvStackUI");
        var leafReq = new CertificateRequest(leafSubject, leafRsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        leafReq.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        leafReq.CertificateExtensions.Add(new X509KeyUsageExtension(
            X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment,
            true));
        leafReq.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(
            [new Oid("1.3.6.1.5.5.7.3.1")], // Server Authentication
            false));

        var san = new SubjectAlternativeNameBuilder();
        foreach (var dns in requiredDns)
        {
            san.AddDnsName(dns);
        }
        if (domain.Equals("localhost", StringComparison.OrdinalIgnoreCase))
        {
            san.AddIpAddress(IPAddress.Loopback);
            san.AddIpAddress(IPAddress.IPv6Loopback);
        }
        leafReq.CertificateExtensions.Add(san.Build());
        leafReq.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(leafReq.PublicKey, false));
        leafReq.CertificateExtensions.Add(
            X509AuthorityKeyIdentifierExtension.CreateFromCertificate(caCert, includeKeyIdentifier: true, includeIssuerAndSerial: false));

        var serial = RandomNumberGenerator.GetBytes(16);
        serial[0] = (byte)((serial[0] & 0x7F) | 0x01); // Pastikan bilangan serial selalu positif & non-zero

        var now = DateTimeOffset.UtcNow;
        var notBefore = now.AddDays(-1);
        var notAfter = now.AddDays(365);
        if (notBefore < caCert.NotBefore.ToUniversalTime()) notBefore = caCert.NotBefore.ToUniversalTime();
        if (notAfter > caCert.NotAfter.ToUniversalTime()) notAfter = caCert.NotAfter.ToUniversalTime();

        using var leafCert = leafReq.Create(caCert, notBefore, notAfter, serial);

        File.WriteAllText(certFile, leafCert.ExportCertificatePem(), new UTF8Encoding(false));
        File.WriteAllText(keyFile, leafRsa.ExportPkcs8PrivateKeyPem(), new UTF8Encoding(false));

        return (certFile, keyFile);
    }

    private static List<string> BuildDnsSans(string domain, IReadOnlyList<string>? extraDnsSans)
    {
        var list = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void Add(string? d)
        {
            var clean = (d ?? string.Empty).Trim();
            if (!string.IsNullOrEmpty(clean) && seen.Add(clean))
            {
                list.Add(clean);
            }
        }

        Add(domain);
        Add($"*.{domain}");
        if (!domain.Equals("localhost", StringComparison.OrdinalIgnoreCase))
        {
            Add("localhost");
        }
        if (extraDnsSans is not null)
        {
            foreach (var extra in extraDnsSans)
            {
                Add(extra);
                if (!string.IsNullOrWhiteSpace(extra) && !extra.StartsWith("*."))
                {
                    Add($"*.{extra.Trim()}");
                }
            }
        }
        return list;
    }

    private static bool IsExistingLeafCertValid(string leafCertPath, string caCertPath, IReadOnlyList<string> requiredDns)
    {
        try
        {
            using var leaf = X509CertificateLoader.LoadCertificateFromFile(leafCertPath);
            using var ca = X509CertificateLoader.LoadCertificateFromFile(caCertPath);

            // Pastikan belum kedaluwarsa & punya Authority Key Identifier (penting untuk Firefox/PKIX)
            if (leaf.NotAfter.ToUniversalTime() <= DateTime.UtcNow.AddDays(7)) return false;
            if (!leaf.Extensions.OfType<X509Extension>().Any(e => e.Oid?.Value == AkiOid)) return false;

            // Pastikan seluruh DNS SAN yang dibutuhkan ada di sertifikat
            var sanExt = leaf.Extensions.OfType<X509Extension>().FirstOrDefault(e => e.Oid?.Value == SanOid);
            var sanText = sanExt?.Format(false) ?? string.Empty;
            foreach (var dns in requiredDns)
            {
                if (!sanText.Contains(dns, StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
            }

            // Verifikasi rantai tanda tangan kriptografis terhadap ca.crt saat ini
            using var chain = new X509Chain();
            chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
            chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
            chain.ChainPolicy.CustomTrustStore.Add(ca);
            return chain.Build(leaf);
        }
        catch
        {
            return false;
        }
    }

    public static string? GetCertThumbprintSha1(string certPath)
    {
        if (!File.Exists(certPath)) return null;
        try
        {
            using var cert = X509CertificateLoader.LoadCertificateFromFile(certPath);
            return cert.Thumbprint.ToUpperInvariant();
        }
        catch
        {
            return null;
        }
    }

    public static bool IsCaTrusted(string sslDir)
    {
        var crt = CaCertPath(sslDir);
        var thumbprint = GetCertThumbprintSha1(crt);
        if (string.IsNullOrEmpty(thumbprint)) return false;

        return StoreContainsThumbprint(StoreLocation.LocalMachine, thumbprint)
               || StoreContainsThumbprint(StoreLocation.CurrentUser, thumbprint);
    }

    public static bool IsFirefoxInstalled()
    {
        var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        var localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        string[] candidates =
        [
            Path.Combine(pf, "Mozilla Firefox", "firefox.exe"),
            Path.Combine(pf86, "Mozilla Firefox", "firefox.exe"),
            Path.Combine(pf, "Firefox Developer Edition", "firefox.exe"),
            Path.Combine(pf, "Zen Browser", "zen.exe"),
            Path.Combine(localApp, "Mozilla Firefox", "firefox.exe")
        ];

        return candidates.Any(p => !string.IsNullOrWhiteSpace(p) && File.Exists(p));
    }

    public static bool IsFirefoxEnterpriseRootsEnabled()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(FirefoxPolicyRegPath, writable: false);
            var val = key?.GetValue("ImportEnterpriseRoots");
            return val is int i && i == 1;
        }
        catch
        {
            return false;
        }
    }

    private static bool StoreContainsThumbprint(StoreLocation location, string thumbprint)
    {
        try
        {
            using var store = new X509Store(StoreName.Root, location);
            store.Open(OpenFlags.ReadOnly);
            var matches = store.Certificates.Find(X509FindType.FindByThumbprint, thumbprint, validOnly: false);
            return matches.Count > 0;
        }
        catch
        {
            return false;
        }
    }

    public static SslStatus GetSslStatus(string sslDir)
    {
        var crt = CaCertPath(sslDir);
        var certsDir = Path.Combine(sslDir, "certs");
        var count = 0;
        if (Directory.Exists(certsDir))
        {
            try
            {
                count = Directory.EnumerateFiles(certsDir, "*.crt").Count();
            }
            catch
            {
                count = 0;
            }
        }

        return new SslStatus
        {
            CaExists = File.Exists(crt) && File.Exists(CaKeyPath(sslDir)),
            CaTrusted = IsCaTrusted(sslDir),
            FirefoxInstalled = IsFirefoxInstalled(),
            FirefoxRootsEnabled = IsFirefoxEnterpriseRootsEnabled(),
            CaCertPath = crt,
            CertCount = count
        };
    }

    /// <summary>
    /// Memasang EnvStackUI Local Dev CA ke Windows Trusted Root Store (LocalMachine\Root)
    /// sekaligus mengaktifkan policy Enterprise Roots untuk Mozilla Firefox agar HTTPS lokal langsung trusted.
    /// </summary>
    public static SslStatus TrustRootCa(string sslDir)
    {
        EnsureRootCa(sslDir);
        var crt = CaCertPath(sslDir);
        var escapedCrt = crt.Replace("'", "''");
        var psScript =
            "$ErrorActionPreference = 'Continue'\r\n" +
            $"certutil.exe -delstore Root '{CaCommonName}' | Out-Null\r\n" +
            $"certutil.exe -user -delstore Root '{CaCommonName}' | Out-Null\r\n" +
            "$ErrorActionPreference = 'Stop'\r\n" +
            $"certutil.exe -addstore Root '{escapedCrt}' | Out-Null\r\n" +
            "if ($LASTEXITCODE -ne 0) { throw \"certutil.exe failed with exit code $LASTEXITCODE\" }\r\n" +
            "New-Item -Path 'HKLM:\\SOFTWARE\\Policies\\Mozilla\\Firefox\\Certificates' -Force | Out-Null\r\n" +
            "Set-ItemProperty -Path 'HKLM:\\SOFTWARE\\Policies\\Mozilla\\Firefox\\Certificates' -Name 'ImportEnterpriseRoots' -Type DWord -Value 1";

        ElevatedPowerShellRunner.RunElevated(psScript);
        return GetSslStatus(sslDir);
    }
}
