using System.Text;
using EnvStackUI.Core.Config;

namespace EnvStackUI.Core.Sites;

/// <summary>
/// Menyemai halaman default www/index.php sekali pada peluncuran pertama agar http://localhost langsung informatif.
/// </summary>
public static class DefaultSiteSeeder
{
    public static bool EnsureDefaultWebsite(string wwwRoot, AppConfig config)
    {
        if (config.DefaultSiteSeeded) return false;

        Directory.CreateDirectory(wwwRoot);
        var hasExisting = new[] { "index.php", "index.html", "index.htm" }
            .Any(name => File.Exists(Path.Combine(wwwRoot, name)));

        if (!hasExisting)
        {
            var dest = Path.Combine(wwwRoot, "index.php");
            File.WriteAllText(dest, DefaultIndexPhpTemplate, new UTF8Encoding(false));
        }

        config.DefaultSiteSeeded = true;
        return true;
    }

    public const string DefaultIndexPhpTemplate = """
<?php
if (isset($_GET['q']) && $_GET['q'] === 'info') {
    phpinfo();
    exit;
}

function es_h($val): string {
    return htmlspecialchars((string) $val, ENT_QUOTES, 'UTF-8');
}

function es_sanitize_label($name): string {
    $cleaned = preg_replace('/[^a-z0-9.-]/', '-', strtolower((string) $name));
    return trim((string) $cleaned, '-');
}

$rootDir = dirname(__DIR__);
$cfgCandidates = [
    $rootDir . DIRECTORY_SEPARATOR . 'data' . DIRECTORY_SEPARATOR . 'envstack.json',
    $rootDir . DIRECTORY_SEPARATOR . 'envstack.json',
];
$cfg = [];
foreach ($cfgCandidates as $cfgPath) {
    if (is_file($cfgPath)) {
        $raw = @file_get_contents($cfgPath);
        $decoded = is_string($raw) ? json_decode($raw, true) : null;
        if (is_array($decoded)) {
            $cfg = $decoded;
            break;
        }
    }
}

$tld = ltrim(trim((string) ($cfg['tld'] ?? 'test')), '.');
if ($tld === '') $tld = 'test';
$autoSsl = (bool) ($cfg['auto_ssl'] ?? true);
$ports = is_array($cfg['ports'] ?? null) ? $cfg['ports'] : [];

$nginxHttp = (int) ($ports['nginx_http'] ?? 80);
$nginxHttps = (int) ($ports['nginx_https'] ?? 443);
$apacheHttp = (int) ($ports['apache_http'] ?? 80);
$apacheHttps = (int) ($ports['apache_https'] ?? 443);
$mailpitPort = (int) ($ports['mailpit_http'] ?? 8025);

$serverPort = (int) ($_SERVER['SERVER_PORT'] ?? $apacheHttp);
$serverSoftware = (string) ($_SERVER['SERVER_SOFTWARE'] ?? 'Local Web Server');
if (stripos($serverSoftware, 'nginx') !== false) {
    $activeHttpPort = $nginxHttp;
    $activeHttpsPort = $nginxHttps;
} else {
    $activeHttpPort = $apacheHttp;
    $activeHttpsPort = $apacheHttps;
}

$sslCertsDir = $rootDir . DIRECTORY_SEPARATOR . 'etc' . DIRECTORY_SEPARATOR . 'ssl' . DIRECTORY_SEPARATOR . 'certs';
$wwwDir = __DIR__;
$projects = [];
$entries = @scandir($wwwDir);
if (is_array($entries)) {
    foreach ($entries as $entry) {
        if ($entry === '.' || $entry === '..' || str_starts_with($entry, '.')) continue;
        $fullPath = $wwwDir . DIRECTORY_SEPARATOR . $entry;
        if (!is_dir($fullPath)) continue;
        if (is_file($fullPath . DIRECTORY_SEPARATOR . 'EnvStackUI.slnx') || is_file($fullPath . DIRECTORY_SEPARATOR . 'src-tauri' . DIRECTORY_SEPARATOR . 'tauri.conf.json')) continue;

        $label = es_sanitize_label($entry);
        if ($label === '') continue;

        if (is_file($fullPath . DIRECTORY_SEPARATOR . 'artisan')) $framework = 'Laravel';
        elseif (is_file($fullPath . DIRECTORY_SEPARATOR . 'wp-config.php') || is_file($fullPath . DIRECTORY_SEPARATOR . 'wp-config-sample.php')) $framework = 'WordPress';
        elseif (is_file($fullPath . DIRECTORY_SEPARATOR . 'composer.json')) $framework = 'PHP / Composer';
        elseif (is_file($fullPath . DIRECTORY_SEPARATOR . 'index.php') || is_file($fullPath . DIRECTORY_SEPARATOR . 'public' . DIRECTORY_SEPARATOR . 'index.php')) $framework = 'PHP';
        else $framework = 'Static';

        $domain = $label . '.' . $tld;
        $hasCert = is_file($sslCertsDir . DIRECTORY_SEPARATOR . $domain . '.crt') && is_file($sslCertsDir . DIRECTORY_SEPARATOR . $domain . '.key');
        $httpUrl = 'http://' . $domain . ($activeHttpPort === 80 ? '' : ':' . $activeHttpPort);
        $httpsUrl = 'https://' . $domain . ($activeHttpsPort === 443 ? '' : ':' . $activeHttpsPort);
        $projects[] = [
            'name' => $entry,
            'domain' => $domain,
            'framework' => $framework,
            'has_ssl' => $hasCert,
            'url' => ($autoSsl && $hasCert) ? $httpsUrl : $httpUrl,
        ];
    }
}
?>
<!doctype html>
<html lang="en">
<head>
  <meta charset="utf-8" />
  <meta name="viewport" content="width=device-width,initial-scale=1" />
  <title>EnvStackUI — Local Workspace</title>
  <style>
    :root {
      --bg: #0d1117; --panel: #161b22; --darker: #010409;
      --border: #30363d; --border-dim: #21262d;
      --text: #e6edf3; --muted: #8b949e; --dim: #7d8590;
      --blue: #58a6ff; --green: #3fb950; --amber: #d29922;
    }
    * { box-sizing: border-box; }
    body {
      margin: 0; padding: 32px 24px;
      background: var(--bg); color: var(--text);
      font-family: 'Ioskeley Mono', Consolas, monospace; font-size: 13px; line-height: 1.5;
    }
    .wrap { max-width: 960px; margin: 0 auto; }
    .hero {
      background: var(--panel); border: 1px solid var(--border); border-radius: 6px;
      padding: 20px 24px; display: flex; justify-content: space-between; align-items: center; gap: 16px; flex-wrap: wrap;
    }
    h1 { margin: 0; font-size: 18px; letter-spacing: -0.02em; }
    .sub { color: var(--muted); font-size: 12px; margin-top: 4px; }
    .actions { display: flex; gap: 8px; flex-wrap: wrap; }
    .btn {
      display: inline-flex; align-items: center; gap: 6px; padding: 6px 12px;
      background: var(--darker); border: 1px solid var(--border); border-radius: 5px;
      color: var(--text); text-decoration: none; font-size: 12px;
    }
    .btn:hover { border-color: var(--blue); color: var(--blue); }
    .grid { display: grid; grid-template-columns: repeat(auto-fill, minmax(260px, 1fr)); gap: 12px; margin-top: 18px; }
    .card {
      background: var(--panel); border: 1px solid var(--border); border-radius: 6px; padding: 14px 16px;
      text-decoration: none; color: inherit; display: flex; flex-direction: column; gap: 6px;
    }
    .card:hover { border-color: var(--blue); }
    .row { display: flex; justify-content: space-between; align-items: center; gap: 8px; }
    .badge { font-size: 11px; padding: 2px 7px; border-radius: 99px; border: 1px solid var(--border); color: var(--muted); }
    .ssl { color: var(--green); border-color: rgba(63,185,80,0.4); }
    .domain { color: var(--blue); font-size: 12px; }
    .meta { margin-top: 20px; color: var(--dim); font-size: 11px; display: flex; gap: 16px; flex-wrap: wrap; }
  </style>
</head>
<body>
  <div class="wrap">
    <div class="hero">
      <div>
        <h1>EnvStackUI Local Server</h1>
        <div class="sub">PHP <?= es_h(PHP_VERSION) ?> &middot; <?= es_h($serverSoftware) ?> &middot; Document Root: <?= es_h($wwwDir) ?></div>
      </div>
      <div class="actions">
        <a class="btn" href="/__adminer/">Adminer DB</a>
        <a class="btn" href="http://127.0.0.1:<?= (int) $mailpitPort ?>" target="_blank">Mailpit UI</a>
        <a class="btn" href="?q=info">phpinfo()</a>
      </div>
    </div>

    <?php if (count($projects) === 0): ?>
      <div class="hero" style="margin-top:16px;">
        <div class="sub">No project directories found inside <code><?= es_h($wwwDir) ?></code> yet. Create a folder (e.g. <code>myapp</code>) to serve <code>myapp.<?= es_h($tld) ?></code>.</div>
      </div>
    <?php else: ?>
      <div class="grid">
        <?php foreach ($projects as $p): ?>
          <a class="card" href="<?= es_h($p['url']) ?>" target="_blank">
            <div class="row">
              <strong><?= es_h($p['name']) ?></strong>
              <span class="badge <?= $p['has_ssl'] ? 'ssl' : '' ?>"><?= $p['has_ssl'] ? 'HTTPS' : 'HTTP' ?></span>
            </div>
            <div class="domain"><?= es_h($p['domain']) ?></div>
            <div class="sub"><?= es_h($p['framework']) ?></div>
          </a>
        <?php endforeach; ?>
      </div>
    <?php endif; ?>

    <div class="meta">
      <span>EnvStackUI v2.0.0</span>
      <span>TLD: *.<?= es_h($tld) ?></span>
      <span>Port: <?= (int) $serverPort ?></span>
    </div>
  </div>
</body>
</html>
""";
}
