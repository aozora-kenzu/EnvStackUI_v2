using System.Text;
using EnvStackUI.Core.Config;
using EnvStackUI.Core.Scanning;
using EnvStackUI.Core.Security;
using EnvStackUI.Core.Sites;

namespace EnvStackUI.Core.Services;

/// <summary>
/// Menghasilkan berkas konfigurasi utama nginx.conf, httpd.conf, my.ini, dan redis.conf secara portable.
/// </summary>
public static class WebServerConfigGenerator
{
    public static string ResolveApacheSrvRoot(string rootDir)
    {
        var nested = Path.Combine(rootDir, "Apache24");
        return File.Exists(Path.Combine(nested, "bin", "httpd.exe")) ? nested : rootDir;
    }

    public static bool ApacheUsesModPhp(Inventory inventory, AppConfig config)
    {
        var php = BinaryScanner.GetActiveBinary(inventory, config, "php");
        return php is not null
               && string.Equals(php.Variant, "TS", StringComparison.OrdinalIgnoreCase)
               && File.Exists(Path.Combine(php.RootDir, "php8apache2_4.dll"));
    }

    public static string WriteNginxMainConf(BinaryItem bin, PortablePaths paths, AppConfig config)
    {
        Directory.CreateDirectory(paths.EtcNginx);
        Directory.CreateDirectory(paths.Logs);
        Directory.CreateDirectory(paths.Tmp);

        var nginxDir = bin.RootDir;
        var mimeTypes = File.Exists(Path.Combine(nginxDir, "conf", "mime.types"))
            ? PortablePaths.SlashPath(Path.Combine(nginxDir, "conf", "mime.types"))
            : PortablePaths.SlashPath(Path.Combine(nginxDir, "mime.types"));

        var fastcgiParamsDst = Path.Combine(paths.EtcNginx, "fastcgi_params");
        if (!File.Exists(fastcgiParamsDst))
        {
            var src = Path.Combine(nginxDir, "conf", "fastcgi_params");
            if (File.Exists(src))
            {
                File.Copy(src, fastcgiParamsDst, overwrite: true);
            }
            else
            {
                File.WriteAllText(fastcgiParamsDst,
                    "fastcgi_param QUERY_STRING $query_string;\n" +
                    "fastcgi_param REQUEST_METHOD $request_method;\n" +
                    "fastcgi_param CONTENT_TYPE $content_type;\n" +
                    "fastcgi_param CONTENT_LENGTH $content_length;\n" +
                    "fastcgi_param SCRIPT_NAME $fastcgi_script_name;\n" +
                    "fastcgi_param REQUEST_URI $request_uri;\n" +
                    "fastcgi_param DOCUMENT_URI $document_uri;\n" +
                    "fastcgi_param DOCUMENT_ROOT $document_root;\n" +
                    "fastcgi_param SERVER_PROTOCOL $server_protocol;\n" +
                    "fastcgi_param REQUEST_SCHEME $scheme;\n" +
                    "fastcgi_param HTTPS $https if_not_empty;\n" +
                    "fastcgi_param GATEWAY_INTERFACE CGI/1.1;\n" +
                    "fastcgi_param SERVER_SOFTWARE nginx/$nginx_version;\n" +
                    "fastcgi_param REMOTE_ADDR $remote_addr;\n" +
                    "fastcgi_param REMOTE_PORT $remote_port;\n" +
                    "fastcgi_param SERVER_ADDR $server_addr;\n" +
                    "fastcgi_param SERVER_PORT $server_port;\n" +
                    "fastcgi_param SERVER_NAME $server_name;\n" +
                    "fastcgi_param REDIRECT_STATUS 200;\n",
                    new UTF8Encoding(false));
            }
        }

        var wwwRoot = PortablePaths.SlashPath(paths.ActiveWwwRoot(config));
        var adminerDir = PortablePaths.SlashPath(paths.UsrAdminer);
        var sitesGlob = PortablePaths.SlashPath(Path.Combine(paths.EtcNginxSites, "*.conf"));
        var accessLog = PortablePaths.SlashPath(Path.Combine(paths.Logs, "nginx-access.log"));
        var errorLog = PortablePaths.SlashPath(Path.Combine(paths.Logs, "nginx-error.log"));
        var pidFile = PortablePaths.SlashPath(Path.Combine(paths.Tmp, "nginx.pid"));
        var tempRoot = PortablePaths.SlashPath(paths.Tmp);
        var fcgiParams = PortablePaths.SlashPath(fastcgiParamsDst);

        var tld = PortablePaths.NormalizeTld(config.Tld);
        var localhostExtraSan = !tld.Equals("localhost", StringComparison.OrdinalIgnoreCase)
            ? new[] { $"localhost.{tld}" }
            : null;
        const string localhostServerNames = "localhost 127.0.0.1";

        var nginxSslBlock = string.Empty;
        if (config.AutoSsl)
        {
            try
            {
                var (certPath, keyPath) = LocalSslManager.EnsureSiteCert(paths.EtcSsl, "localhost", localhostExtraSan);
                var cert = PortablePaths.SlashPath(certPath);
                var key = PortablePaths.SlashPath(keyPath);
                nginxSslBlock = $$"""

    server {
        listen {{config.Ports.NginxHttps}} ssl default_server;
        server_name {{localhostServerNames}};
        root "{{wwwRoot}}";
        index index.php index.html index.htm;
        autoindex on;

        ssl_certificate "{{cert}}";
        ssl_certificate_key "{{key}}";
        ssl_protocols TLSv1.2 TLSv1.3;

        location ^~ /__adminer {
            alias "{{adminerDir}}";
            index index.php;
            location ~ \.php$ {
                fastcgi_pass 127.0.0.1:{{config.Ports.PhpCgi}};
                fastcgi_index index.php;
                fastcgi_param SCRIPT_FILENAME $request_filename;
                include "{{fcgiParams}}";
            }
        }

        location / {
            try_files $uri $uri/ /index.php?$query_string;
        }

        location ~ \.php$ {
            try_files $uri =404;
            fastcgi_pass 127.0.0.1:{{config.Ports.PhpCgi}};
            fastcgi_index index.php;
            fastcgi_param SCRIPT_FILENAME $document_root$fastcgi_script_name;
            include "{{fcgiParams}}";
        }
    }
""";
            }
            catch
            {
                // Abaikan jika pembuatan cert localhost gagal
            }
        }

        var conf = $$"""
worker_processes  1;
error_log  "{{errorLog}}" warn;
pid        "{{pidFile}}";

events {
    worker_connections  1024;
}

http {
    include       "{{mimeTypes}}";
    default_type  application/octet-stream;

    sendfile        on;
    keepalive_timeout  65;
    client_max_body_size 128M;
    server_names_hash_bucket_size 64;

    access_log  "{{accessLog}}";
    client_body_temp_path "{{tempRoot}}/nginx_body";
    proxy_temp_path "{{tempRoot}}/nginx_proxy";
    fastcgi_temp_path "{{tempRoot}}/nginx_fastcgi";

    server {
        listen {{config.Ports.NginxHttp}} default_server;
        server_name {{localhostServerNames}};
        root "{{wwwRoot}}";
        index index.php index.html index.htm;
        autoindex on;

        location ^~ /__adminer {
            alias "{{adminerDir}}";
            index index.php;
            location ~ \.php$ {
                fastcgi_pass 127.0.0.1:{{config.Ports.PhpCgi}};
                fastcgi_index index.php;
                fastcgi_param SCRIPT_FILENAME $request_filename;
                include "{{fcgiParams}}";
            }
        }

        location / {
            try_files $uri $uri/ /index.php?$query_string;
        }

        location ~ \.php$ {
            try_files $uri =404;
            fastcgi_pass 127.0.0.1:{{config.Ports.PhpCgi}};
            fastcgi_index index.php;
            fastcgi_param SCRIPT_FILENAME $document_root$fastcgi_script_name;
            include "{{fcgiParams}}";
        }
    }
{{nginxSslBlock}}
    include "{{sitesGlob}}";
}
""";

        var confPath = Path.Combine(paths.EtcNginx, "nginx.conf");
        File.WriteAllText(confPath, conf, new UTF8Encoding(false));
        return confPath;
    }

    public static string WriteApacheMainConf(BinaryItem bin, PortablePaths paths, AppConfig config, Inventory inventory)
    {
        Directory.CreateDirectory(paths.EtcApache);
        Directory.CreateDirectory(paths.Logs);
        Directory.CreateDirectory(paths.Tmp);

        var srvroot = ResolveApacheSrvRoot(bin.RootDir);
        var srvrootSlash = PortablePaths.SlashPath(srvroot);
        var wwwRoot = PortablePaths.SlashPath(paths.ActiveWwwRoot(config));
        var adminerDir = PortablePaths.SlashPath(paths.UsrAdminer);
        var sitesGlob = PortablePaths.SlashPath(Path.Combine(paths.EtcApacheSites, "*.conf"));
        var errorLog = PortablePaths.SlashPath(Path.Combine(paths.Logs, "apache-error.log"));
        var accessLog = PortablePaths.SlashPath(Path.Combine(paths.Logs, "apache-access.log"));
        var pidFile = PortablePaths.SlashPath(Path.Combine(paths.Tmp, "httpd.pid"));
        var sslScache = PortablePaths.SlashPath(Path.Combine(paths.Tmp, "ssl_scache"));

        var activePhp = BinaryScanner.GetActiveBinary(inventory, config, "php");
        var phpModuleBlock = new StringBuilder();
        var fcgiHandlerBlock = string.Empty;
        var localhostFcgiBlock = string.Empty;

        if (activePhp is not null)
        {
            var phpDir = activePhp.RootDir;
            var dll = Path.Combine(phpDir, "php8apache2_4.dll");
            if (string.Equals(activePhp.Variant, "TS", StringComparison.OrdinalIgnoreCase) && File.Exists(dll))
            {
                PhpIniManager.EnsurePhpIni(phpDir, paths, config);
                var iniDir = PortablePaths.SlashPath(paths.EtcPhp);
                string[] deps =
                [
                    "libcrypto-3-x64.dll", "libssl-3-x64.dll", "libsodium.dll",
                    "libssh2.dll", "libsqlite3.dll", "nghttp2.dll", "libpq.dll"
                ];
                foreach (var dep in deps)
                {
                    var depPath = Path.Combine(phpDir, dep);
                    if (File.Exists(depPath))
                    {
                        phpModuleBlock.AppendLine($"LoadFile \"{PortablePaths.SlashPath(depPath)}\"");
                    }
                }
                phpModuleBlock.AppendLine($"LoadModule php_module \"{PortablePaths.SlashPath(dll)}\"");
                phpModuleBlock.AppendLine($"PHPIniDir \"{iniDir}\"");
                phpModuleBlock.AppendLine("<IfModule mime_module>");
                phpModuleBlock.AppendLine("    AddType application/x-httpd-php .php");
                phpModuleBlock.AppendLine("</IfModule>");

                if (SiteScanner.ResolvePinnedPhpPorts(config, inventory).Count > 0)
                {
                    phpModuleBlock.AppendLine("LoadModule proxy_module modules/mod_proxy.so");
                    phpModuleBlock.AppendLine("LoadModule proxy_fcgi_module modules/mod_proxy_fcgi.so");
                    phpModuleBlock.AppendLine("ProxyTimeout 120");
                }
            }
            else
            {
                phpModuleBlock.AppendLine("LoadModule proxy_module modules/mod_proxy.so");
                phpModuleBlock.AppendLine("LoadModule proxy_fcgi_module modules/mod_proxy_fcgi.so");
                fcgiHandlerBlock =
                    "ProxyTimeout 120\n" +
                    "ProxyFCGIBackendType GENERIC\n" +
                    "ProxyFCGISetEnvIf \"reqenv('SCRIPT_FILENAME') =~ m#^(?:proxy:fcgi://[^/]+)?/([A-Za-z]:/.*)#\" SCRIPT_FILENAME \"$1\"\n" +
                    "<FilesMatch \\.php$>\n" +
                    $"    SetHandler \"proxy:fcgi://127.0.0.1:{config.Ports.PhpCgi}/\"\n" +
                    "</FilesMatch>\n";
                localhostFcgiBlock =
                    "    ProxyFCGIBackendType GENERIC\n" +
                    "    ProxyFCGISetEnvIf \"reqenv('SCRIPT_FILENAME') =~ m#^(?:proxy:fcgi://[^/]+)?/([A-Za-z]:/.*)#\" SCRIPT_FILENAME \"$1\"\n" +
                    "    <FilesMatch \\.php$>\n" +
                    $"        SetHandler \"proxy:fcgi://127.0.0.1:{config.Ports.PhpCgi}/\"\n" +
                    "    </FilesMatch>";
            }
        }

        var tld = PortablePaths.NormalizeTld(config.Tld);
        var localhostExtraSan = !tld.Equals("localhost", StringComparison.OrdinalIgnoreCase)
            ? new[] { $"localhost.{tld}" }
            : null;
        const string localhostAliases = "127.0.0.1";

        var localhostSslBlock = string.Empty;
        if (config.AutoSsl)
        {
            try
            {
                var (certPath, keyPath) = LocalSslManager.EnsureSiteCert(paths.EtcSsl, "localhost", localhostExtraSan);
                var cert = PortablePaths.SlashPath(certPath);
                var key = PortablePaths.SlashPath(keyPath);
                localhostSslBlock = $"""

<VirtualHost *:{config.Ports.ApacheHttps}>
    DocumentRoot "{wwwRoot}"
    ServerName localhost
    ServerAlias {localhostAliases}
    SSLEngine on
    SSLCertificateFile "{cert}"
    SSLCertificateKeyFile "{key}"
    <Directory "{wwwRoot}">
        Options Indexes FollowSymLinks
        AllowOverride All
        Require all granted
    </Directory>
    Alias /__adminer "{adminerDir}"
    <Directory "{adminerDir}">
        Options Indexes FollowSymLinks
        AllowOverride All
        Require all granted
    </Directory>
{localhostFcgiBlock}
</VirtualHost>
""";
            }
            catch
            {
                // Abaikan jika pembuatan cert localhost gagal
            }
        }

        var listenHttps = config.AutoSsl ? $"Listen {config.Ports.ApacheHttps}" : string.Empty;
        var conf = $$"""
Define SRVROOT "{{srvrootSlash}}"
ServerRoot "${SRVROOT}"
PidFile "{{pidFile}}"

Listen {{config.Ports.ApacheHttp}}
{{listenHttps}}

LoadModule access_compat_module modules/mod_access_compat.so
LoadModule alias_module modules/mod_alias.so
LoadModule authz_core_module modules/mod_authz_core.so
LoadModule authz_host_module modules/mod_authz_host.so
LoadModule autoindex_module modules/mod_autoindex.so
LoadModule dir_module modules/mod_dir.so
LoadModule env_module modules/mod_env.so
LoadModule headers_module modules/mod_headers.so
LoadModule log_config_module modules/mod_log_config.so
LoadModule mime_module modules/mod_mime.so
LoadModule rewrite_module modules/mod_rewrite.so
LoadModule setenvif_module modules/mod_setenvif.so
LoadModule socache_shmcb_module modules/mod_socache_shmcb.so
LoadModule ssl_module modules/mod_ssl.so
{{phpModuleBlock}}

ServerName localhost:{{config.Ports.ApacheHttp}}
ErrorLog "{{errorLog}}"
LogLevel warn
LogFormat "%h %l %u %t \"%r\" %>s %b \"%{Referer}i\" \"%{User-Agent}i\"" combined
LogFormat "%h %l %u %t \"%r\" %>s %b" common
CustomLog "{{accessLog}}" combined

AcceptFilter http none
AcceptFilter https none
EnableSendfile off
EnableMMAP off
SSLSessionCache "shmcb:{{sslScache}}(512000)"
SSLSessionCacheTimeout 300

TypesConfig conf/mime.types
DirectoryIndex index.php index.html index.htm

<Directory />
    AllowOverride none
    Require all denied
</Directory>

DocumentRoot "{{wwwRoot}}"
<Directory "{{wwwRoot}}">
    Options Indexes FollowSymLinks
    AllowOverride All
    Require all granted
</Directory>

Alias /__adminer "{{adminerDir}}"
<Directory "{{adminerDir}}">
    Options Indexes FollowSymLinks
    AllowOverride All
    Require all granted
</Directory>

{{fcgiHandlerBlock}}

<VirtualHost *:{{config.Ports.ApacheHttp}}>
    DocumentRoot "{{wwwRoot}}"
    ServerName localhost
    ServerAlias 127.0.0.1
    <Directory "{{wwwRoot}}">
        Options Indexes FollowSymLinks
        AllowOverride All
        Require all granted
    </Directory>
    Alias /__adminer "{{adminerDir}}"
    <Directory "{{adminerDir}}">
        Options Indexes FollowSymLinks
        AllowOverride All
        Require all granted
    </Directory>
{{localhostFcgiBlock}}
</VirtualHost>
{{localhostSslBlock}}

IncludeOptional "{{sitesGlob}}"
""";

        var confPath = Path.Combine(paths.EtcApache, "httpd.conf");
        File.WriteAllText(confPath, conf, new UTF8Encoding(false));
        return confPath;
    }

    public static string WriteMysqlIni(string baseDir, PortablePaths paths, AppConfig config)
    {
        Directory.CreateDirectory(paths.EtcMysql);
        Directory.CreateDirectory(paths.DataMysql);
        Directory.CreateDirectory(paths.Logs);

        var iniPath = Path.Combine(paths.EtcMysql, "my.ini");
        var ini = $"""
[mysqld]
port={config.Ports.Mysql}
basedir="{PortablePaths.SlashPath(baseDir)}"
datadir="{PortablePaths.SlashPath(paths.DataMysql)}"
log-error="{PortablePaths.SlashPath(Path.Combine(paths.Logs, "mysql-error.log"))}"
character-set-server=utf8mb4
collation-server=utf8mb4_unicode_ci
skip-external-locking

[client]
port={config.Ports.Mysql}
default-character-set=utf8mb4
""";
        File.WriteAllText(iniPath, ini, new UTF8Encoding(false));
        return iniPath;
    }

    public static string WriteRedisConf(PortablePaths paths, AppConfig config)
    {
        Directory.CreateDirectory(paths.EtcRedis);
        Directory.CreateDirectory(paths.DataRedis);

        var confPath = Path.Combine(paths.EtcRedis, "redis.conf");
        var body =
            $"port {config.Ports.Redis}\n" +
            "bind 127.0.0.1\n" +
            $"dir \"{PortablePaths.SlashPath(paths.DataRedis)}\"\n" +
            "appendonly yes\n";
        File.WriteAllText(confPath, body, new UTF8Encoding(false));
        return confPath;
    }
}
