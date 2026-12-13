using System.Text;
using EnvStackUI.Core.Config;
using EnvStackUI.Core.Security;

namespace EnvStackUI.Core.Sites;

/// <summary>
/// Menghasilkan berkas konfigurasi virtual host Nginx dan Apache untuk setiap situs lokal.
/// </summary>
public static class VhostGenerator
{
    public static string RenderNginxSiteConf(SiteInfo site, AppConfig config, string sslDir)
    {
        var docRoot = PortablePaths.SlashPath(site.DocRoot);
        var phpPort = site.PhpCgiPort;
        var httpPort = config.Ports.NginxHttp;
        var httpsPort = config.Ports.NginxHttps;
        var domain = site.Domain;

        var sb = new StringBuilder();
        sb.AppendLine("server {");
        sb.AppendLine($"    listen {httpPort};");
        sb.AppendLine($"    server_name {domain} *.{domain};");
        sb.AppendLine($"    root \"{docRoot}\";");
        sb.AppendLine("    index index.php index.html index.htm;");
        sb.AppendLine("    charset utf-8;");
        sb.AppendLine();
        sb.AppendLine("    location / {");
        sb.AppendLine("        try_files $uri $uri/ /index.php?$query_string;");
        sb.AppendLine("    }");
        sb.AppendLine();
        sb.AppendLine("    location ~ \\.php$ {");
        sb.AppendLine("        try_files $uri =404;");
        sb.AppendLine($"        fastcgi_pass 127.0.0.1:{phpPort};");
        sb.AppendLine("        fastcgi_index index.php;");
        sb.AppendLine("        fastcgi_param SCRIPT_FILENAME $document_root$fastcgi_script_name;");
        sb.AppendLine("        include fastcgi_params;");
        sb.AppendLine("    }");
        sb.AppendLine();
        sb.AppendLine("    location ~ /\\.ht {");
        sb.AppendLine("        deny all;");
        sb.AppendLine("    }");
        sb.AppendLine("}");

        if (config.AutoSsl)
        {
            var cert = PortablePaths.SlashPath(LocalSslManager.SiteCertPath(sslDir, domain));
            var key = PortablePaths.SlashPath(LocalSslManager.SiteKeyPath(sslDir, domain));
            sb.AppendLine();
            sb.AppendLine("server {");
            sb.AppendLine($"    listen {httpsPort} ssl;");
            sb.AppendLine($"    server_name {domain} *.{domain};");
            sb.AppendLine($"    root \"{docRoot}\";");
            sb.AppendLine("    index index.php index.html index.htm;");
            sb.AppendLine("    charset utf-8;");
            sb.AppendLine();
            sb.AppendLine($"    ssl_certificate \"{cert}\";");
            sb.AppendLine($"    ssl_certificate_key \"{key}\";");
            sb.AppendLine("    ssl_protocols TLSv1.2 TLSv1.3;");
            sb.AppendLine();
            sb.AppendLine("    location / {");
            sb.AppendLine("        try_files $uri $uri/ /index.php?$query_string;");
            sb.AppendLine("    }");
            sb.AppendLine();
            sb.AppendLine("    location ~ \\.php$ {");
            sb.AppendLine("        try_files $uri =404;");
            sb.AppendLine($"        fastcgi_pass 127.0.0.1:{phpPort};");
            sb.AppendLine("        fastcgi_index index.php;");
            sb.AppendLine("        fastcgi_param SCRIPT_FILENAME $document_root$fastcgi_script_name;");
            sb.AppendLine("        include fastcgi_params;");
            sb.AppendLine("    }");
            sb.AppendLine();
            sb.AppendLine("    location ~ /\\.ht {");
            sb.AppendLine("        deny all;");
            sb.AppendLine("    }");
            sb.AppendLine("}");
        }

        return sb.ToString();
    }

    public static string RenderApacheSiteConf(SiteInfo site, AppConfig config, string sslDir, bool useFcgi)
    {
        var docRoot = PortablePaths.SlashPath(site.DocRoot);
        var httpPort = config.Ports.ApacheHttp;
        var httpsPort = config.Ports.ApacheHttps;
        var phpPort = site.PhpCgiPort;
        var effectiveFcgi = useFcgi || site.PhpCgiPort != config.Ports.PhpCgi;
        var domain = site.Domain;

        var fcgiBlock = effectiveFcgi
            ? "    ProxyFCGIBackendType GENERIC\n" +
              "    ProxyFCGISetEnvIf \"reqenv('SCRIPT_FILENAME') =~ m#^(?:proxy:fcgi://[^/]+)?/([A-Za-z]:/.*)#\" SCRIPT_FILENAME \"$1\"\n" +
              "    <FilesMatch \\.php$>\n" +
              $"        SetHandler \"proxy:fcgi://127.0.0.1:{phpPort}/\"\n" +
              "    </FilesMatch>\n"
            : string.Empty;

        var sb = new StringBuilder();
        sb.AppendLine($"<VirtualHost *:{httpPort}>");
        sb.AppendLine($"    DocumentRoot \"{docRoot}\"");
        sb.AppendLine($"    ServerName {domain}");
        sb.AppendLine($"    ServerAlias *.{domain}");
        sb.AppendLine($"    <Directory \"{docRoot}\">");
        sb.AppendLine("        Options Indexes FollowSymLinks");
        sb.AppendLine("        AllowOverride All");
        sb.AppendLine("        Require all granted");
        sb.AppendLine("    </Directory>");
        if (!string.IsNullOrEmpty(fcgiBlock)) sb.Append(fcgiBlock);
        sb.AppendLine("</VirtualHost>");

        if (config.AutoSsl)
        {
            var cert = PortablePaths.SlashPath(LocalSslManager.SiteCertPath(sslDir, domain));
            var key = PortablePaths.SlashPath(LocalSslManager.SiteKeyPath(sslDir, domain));
            sb.AppendLine();
            sb.AppendLine($"<VirtualHost *:{httpsPort}>");
            sb.AppendLine($"    DocumentRoot \"{docRoot}\"");
            sb.AppendLine($"    ServerName {domain}");
            sb.AppendLine($"    ServerAlias *.{domain}");
            sb.AppendLine("    SSLEngine on");
            sb.AppendLine($"    SSLCertificateFile \"{cert}\"");
            sb.AppendLine($"    SSLCertificateKeyFile \"{key}\"");
            sb.AppendLine($"    <Directory \"{docRoot}\">");
            sb.AppendLine("        Options Indexes FollowSymLinks");
            sb.AppendLine("        AllowOverride All");
            sb.AppendLine("        Require all granted");
            sb.AppendLine("    </Directory>");
            if (!string.IsNullOrEmpty(fcgiBlock)) sb.Append(fcgiBlock);
            sb.AppendLine("</VirtualHost>");
        }

        return sb.ToString();
    }

    public static void GenerateVhostConfigs(
        PortablePaths paths,
        AppConfig config,
        IReadOnlyList<SiteInfo> sites,
        bool apacheUseFcgi)
    {
        Directory.CreateDirectory(paths.EtcNginxSites);
        Directory.CreateDirectory(paths.EtcApacheSites);

        var desired = new HashSet<string>(sites.Select(s => $"auto.{s.Domain}.conf"), StringComparer.OrdinalIgnoreCase);

        // Bersihkan auto.*.conf yang sudah usang
        foreach (var dir in new[] { paths.EtcNginxSites, paths.EtcApacheSites })
        {
            foreach (var file in Directory.EnumerateFiles(dir, "auto.*.conf"))
            {
                var name = Path.GetFileName(file);
                if (!desired.Contains(name))
                {
                    try { File.Delete(file); } catch { }
                }
            }
        }

        if (!config.AutoVhost) return;

        var utf8NoBom = new UTF8Encoding(false);
        foreach (var site in sites)
        {
            if (config.AutoSsl)
            {
                try { LocalSslManager.EnsureSiteCert(paths.EtcSsl, site.Domain); } catch { }
            }

            var fileName = $"auto.{site.Domain}.conf";
            File.WriteAllText(Path.Combine(paths.EtcNginxSites, fileName), RenderNginxSiteConf(site, config, paths.EtcSsl), utf8NoBom);
            File.WriteAllText(Path.Combine(paths.EtcApacheSites, fileName), RenderApacheSiteConf(site, config, paths.EtcSsl, apacheUseFcgi), utf8NoBom);
        }
    }

    public static VhostConfigs ReadSiteVhosts(PortablePaths paths, string domain)
    {
        var safeDomain = Path.GetFileName(domain);
        var fileName = $"auto.{safeDomain}.conf";
        var nginxPath = Path.Combine(paths.EtcNginxSites, fileName);
        var apachePath = Path.Combine(paths.EtcApacheSites, fileName);

        return new VhostConfigs
        {
            Domain = safeDomain,
            NginxConf = File.Exists(nginxPath) ? File.ReadAllText(nginxPath) : string.Empty,
            ApacheConf = File.Exists(apachePath) ? File.ReadAllText(apachePath) : string.Empty
        };
    }
}
