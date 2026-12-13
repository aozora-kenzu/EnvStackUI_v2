using System.Text;
using EnvStackUI.Core.Config;

namespace EnvStackUI.Core.Packages;

/// <summary>
/// Menghasilkan tema CSS Adminer 5/6 lengkap (GitHub Dark + IoskeleyMono) serta plugin login
/// tanpa password khusus koneksi loopback (127.0.0.1 / ::1) untuk pengembangan lokal.
/// </summary>
public static class AdminerManager
{
    public const string ThemeVersion = "EnvStackUI-Adminer-GitHubDark-v3";
    public const string PluginsVersion = "EnvStackUI-Adminer-Plugins-v1";

    /// <summary>
    /// Callback opsional dari layer App untuk menyuplai byte font embedded IoskeleyMono.
    /// </summary>
    public static Func<string, byte[]?>? EmbeddedFontProvider { get; set; }

    public static void WriteAdminerFonts(string adminerDir)
    {
        if (EmbeddedFontProvider is null) return;
        var fontsDir = Path.Combine(adminerDir, "fonts");
        Directory.CreateDirectory(fontsDir);

        foreach (var fileName in new[] { "IoskeleyMono-Regular.ttf", "IoskeleyMono-SemiBold.ttf" })
        {
            var bytes = EmbeddedFontProvider(fileName);
            if (bytes is null || bytes.Length == 0) continue;

            var dest = Path.Combine(fontsDir, fileName);
            var unchanged = File.Exists(dest) && new FileInfo(dest).Length == bytes.Length;
            if (!unchanged)
            {
                File.WriteAllBytes(dest, bytes);
            }
        }
    }

    public static void WriteAdminerThemeCss(string adminerDir, string fontScale = "default")
    {
        Directory.CreateDirectory(adminerDir);
        WriteAdminerFonts(adminerDir);

        var scaleKey = PortablePaths.NormalizeFontScale(fontScale);
        var basePx = scaleKey switch
        {
            "compact" => "12px",
            "comfortable" => "14px",
            _ => "13px"
        };

        var header = $"/* {ThemeVersion}: github-dark|ioskeley-mono|{scaleKey} */";
        var css = $$"""
{{header}}
@font-face {
  font-family: 'Ioskeley Mono';
  font-style: normal;
  font-weight: 400;
  font-display: swap;
  src: url('fonts/IoskeleyMono-Regular.ttf') format('truetype');
}
@font-face {
  font-family: 'Ioskeley Mono';
  font-style: normal;
  font-weight: 600;
  font-display: swap;
  src: url('fonts/IoskeleyMono-SemiBold.ttf') format('truetype');
}

:root {
  color-scheme: dark;
  --bg: #0d1117;
  --surface: #161b22;
  --surface-2: #010409;
  --surface-bar: rgba(22, 27, 34, 0.94);
  --row-alt: #12171e;
  --hover: #21262d;
  --checked: #1b2a44;
  --border: #30363d;
  --border-subtle: #21262d;
  --text: #e6edf3;
  --text-muted: #8b949e;
  --text-dim: #7d8590;
  --accent: #58a6ff;
  --accent-btn: #2f81f7;
  --accent-hover: #388bfd;
  --accent-soft: rgba(88, 166, 255, 0.14);
  --btn-text: #ffffff;
  --green: #3fb950;
  --green-bg: rgba(63, 185, 80, 0.12);
  --red: #f85149;
  --red-bg: rgba(248, 81, 73, 0.12);
  --amber: #d29922;
  --amber-bg: rgba(210, 153, 34, 0.12);
  --purple: #bc8cff;
  --yellow: #e3b341;
  --font-mono: 'Ioskeley Mono', Consolas, monospace;
  --font-size: {{basePx}};
  --sidebar-w: 256px;
  --topbar-h: 46px;
}

* { box-sizing: border-box; }
html, body {
  background: var(--bg) !important;
  color: var(--text) !important;
  font-family: var(--font-mono) !important;
  font-size: var(--font-size) !important;
  line-height: 1.5 !important;
  margin: 0 !important;
  padding: 0 !important;
  -webkit-font-smoothing: antialiased;
}
a, a:link, a:visited {
  color: var(--accent) !important;
  text-decoration: none;
}
a:hover { text-decoration: underline; }
code, pre, kbd { font-family: var(--font-mono) !important; }

/* Left Sidebar (#menu) */
#menu {
  background: var(--surface) !important;
  color: var(--text) !important;
  border-right: 1px solid var(--border) !important;
  position: fixed !important;
  top: 0 !important;
  left: 0 !important;
  bottom: 0 !important;
  width: var(--sidebar-w) !important;
  margin: 0 !important;
  padding: 0 0 28px 0 !important;
  overflow-y: auto !important;
  z-index: 25;
}
#menu h1 {
  background: var(--surface) !important;
  background-image: none !important;
  color: var(--text) !important;
  border: 0 !important;
  border-bottom: 1px solid var(--border) !important;
  height: var(--topbar-h) !important;
  display: flex !important;
  align-items: center !important;
  gap: 6px;
  padding: 0 14px !important;
  margin: 0 !important;
  font-size: 13.5px !important;
  font-weight: 600 !important;
}
#menu h1 a {
  background: transparent !important;
  color: var(--text) !important;
  font-weight: 600 !important;
}
#menu h1 .version {
  color: var(--text-dim) !important;
  font-size: 11px !important;
  font-weight: 400 !important;
}
#menu p, #lang, #dbs, #logins {
  background: transparent !important;
  border: 0 !important;
  border-bottom: 1px solid var(--border-subtle) !important;
  color: var(--text-muted) !important;
  margin: 0 !important;
  padding: 10px 14px !important;
  font-size: 12px !important;
  box-sizing: border-box !important;
}
#lang {
  position: static !important;
  top: auto !important;
  left: auto !important;
  right: auto !important;
  width: 100% !important;
  line-height: 1.4 !important;
}
#lang select, #dbs select {
  width: 100%;
  margin-top: 5px;
}
#logins {
  display: flex;
  flex-direction: column;
  gap: 4px;
}
#logins a {
  display: block;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
  font-size: 11.5px !important;
  padding: 2px 4px;
  border-radius: 4px;
}
#logins a:hover { background: var(--hover) !important; }
#menu p.links {
  display: flex;
  flex-wrap: wrap;
  gap: 6px;
}
#menu p.links a {
  background: var(--surface-2) !important;
  border: 1px solid var(--border) !important;
  border-radius: 5px;
  padding: 3px 8px;
  font-size: 11.5px !important;
  color: var(--text-muted) !important;
}
#menu p.links a:hover {
  border-color: var(--accent) !important;
  color: var(--text) !important;
  text-decoration: none;
}
#tables {
  background: transparent !important;
  margin: 8px 0 !important;
  padding: 0 8px !important;
  list-style: none !important;
}
#tables li {
  background: transparent !important;
  border: 0 !important;
  margin: 2px 0 !important;
  padding: 2px 6px !important;
  border-radius: 6px;
  display: flex !important;
  align-items: center !important;
  gap: 6px;
  min-width: 0;
}
#tables li:hover { background: var(--hover) !important; }
#tables li a {
  background: transparent !important;
  color: var(--text-muted) !important;
  border-radius: 4px;
  padding: 2px 4px !important;
  font-family: var(--font-mono) !important;
  font-size: 12px !important;
}
#tables li a.select {
  color: var(--text-dim) !important;
  background: var(--surface-2) !important;
  border: 1px solid var(--border-subtle) !important;
  font-size: 10.5px !important;
  padding: 1px 6px !important;
  flex-shrink: 0;
}
#tables li a.select:hover {
  border-color: var(--accent) !important;
  color: var(--accent) !important;
}
#tables li a.structure {
  flex: 1;
  min-width: 0;
  overflow: hidden;
  text-overflow: ellipsis;
  white-space: nowrap;
  color: var(--text) !important;
}
#tables li a.active {
  background: var(--accent-soft) !important;
  color: var(--accent) !important;
  font-weight: 600 !important;
}

/* Top Bar (#breadcrumb + Search Ctrl+K + .logout) */
#breadcrumb {
  background: var(--surface-bar) !important;
  background-image: none !important;
  backdrop-filter: blur(8px);
  color: var(--text-muted) !important;
  border: 0 !important;
  border-bottom: 1px solid var(--border) !important;
  position: fixed !important;
  top: 0 !important;
  left: var(--sidebar-w) !important;
  right: 0 !important;
  height: var(--topbar-h) !important;
  margin: 0 !important;
  padding: 0 210px 0 24px !important;
  display: flex !important;
  align-items: center !important;
  gap: 8px;
  white-space: nowrap !important;
  overflow: hidden !important;
  z-index: 20;
}
#breadcrumb a {
  background: transparent !important;
  color: var(--text-muted) !important;
  font-weight: 500;
}
#breadcrumb a:hover { color: var(--accent) !important; }
#breadcrumb input[type="search"],
#breadcrumb input[type="text"],
#breadcrumb input {
  background: var(--surface-2) !important;
  color: var(--text) !important;
  border: 1px solid var(--border) !important;
  border-radius: 6px !important;
  height: 28px !important;
  padding: 0 10px !important;
  font-size: 12px !important;
  min-width: 170px;
}
.logout {
  background: transparent !important;
  border: 0 !important;
  position: fixed !important;
  top: 0 !important;
  right: 18px !important;
  height: var(--topbar-h) !important;
  display: flex !important;
  align-items: center !important;
  gap: 10px !important;
  margin: 0 !important;
  padding: 0 !important;
  color: var(--text-muted) !important;
  z-index: 30;
}
.logout input, .logout button {
  background: var(--surface-2) !important;
  color: var(--text) !important;
  border: 1px solid var(--border) !important;
  border-radius: 6px !important;
  height: 28px !important;
  padding: 0 12px !important;
  font-weight: 500 !important;
  margin: 0 !important;
}
.logout input:hover, .logout button:hover {
  border-color: var(--accent) !important;
  color: var(--accent) !important;
}

/* Main Content & Headings (timpa banner ungu/putih bawaan Adminer h2) */
#content {
  background: var(--bg) !important;
  color: var(--text) !important;
  margin: var(--topbar-h) 0 0 var(--sidebar-w) !important;
  padding: 24px 28px 76px 28px !important;
  min-height: calc(100vh - var(--topbar-h));
}
h1, h2, h3, h4 {
  background: transparent !important;
  background-image: none !important;
  color: var(--text) !important;
  letter-spacing: -0.02em;
}
h2 {
  background: transparent !important;
  background-image: none !important;
  color: var(--text) !important;
  border: 0 !important;
  border-bottom: 1px solid var(--border) !important;
  border-radius: 0 !important;
  font-size: 19px !important;
  font-weight: 600 !important;
  margin: 0 0 18px 0 !important;
  padding: 0 0 12px 0 !important;
}
h3 {
  font-size: 13.5px !important;
  font-weight: 600 !important;
  color: var(--text) !important;
  margin: 20px 0 8px 0 !important;
}

/* Login Card Centering */
#content > form:has(input[name="auth[password]"]) {
  max-width: 520px;
  margin: 32px auto;
  background: var(--surface) !important;
  border: 1px solid var(--border) !important;
  border-radius: 10px;
  padding: 22px 24px;
}
#content > form:has(input[name="auth[password]"]) table {
  width: 100%;
  border: 0 !important;
  background: transparent !important;
  margin: 0 0 14px 0 !important;
}
#content > form:has(input[name="auth[password]"]) th,
#content > form:has(input[name="auth[password]"]) td {
  border: 0 !important;
  background: transparent !important;
  padding: 6px 4px !important;
}
#content > form:has(input[name="auth[password]"]) th {
  width: 112px;
  font-weight: 500;
  color: var(--text-muted) !important;
  vertical-align: middle;
}
#content > form:has(input[name="auth[password]"]) input:not([type="checkbox"]):not([type="radio"]):not([type="submit"]),
#content > form:has(input[name="auth[password]"]) select {
  width: 100%;
}
#content > form:has(input[name="auth[password]"]) > p {
  display: flex;
  align-items: center;
  justify-content: space-between;
  gap: 12px;
  margin: 14px 0 0 0;
}
#content > form:has(input[name="auth[password]"]) > p label {
  display: inline-flex;
  align-items: center;
  gap: 7px;
  font-size: 12px;
  color: var(--text-muted);
  cursor: pointer;
}
#content > form:has(input[name="auth[password]"]) > p input[type="submit"] {
  width: auto !important;
  min-width: 108px;
  padding: 7px 18px !important;
  background: var(--accent-btn) !important;
  color: var(--btn-text) !important;
  border-color: var(--accent-btn) !important;
  font-weight: 600 !important;
}
#content > form:has(input[name="auth[password]"]) > p input[type="submit"]:hover {
  background: var(--accent-hover) !important;
  border-color: var(--accent-hover) !important;
}

/* Ctrl+K Jump Popup */
#jump-list {
  background: var(--surface) !important;
  border: 1px solid var(--border) !important;
  border-radius: 8px !important;
  box-shadow: 0 12px 32px rgba(0, 0, 0, 0.45);
  color: var(--text) !important;
}
#jump-list a { color: var(--text) !important; }
#jump-list a:hover, #jump-list .active {
  background: var(--accent-soft) !important;
  color: var(--accent) !important;
}

/* Navigation Pills & Tabs */
p.links, .links, .pages, .tabs {
  background: transparent !important;
  display: flex;
  flex-wrap: wrap;
  gap: 8px;
  margin: 8px 0 14px 0;
}
.links a, .pages a {
  background: var(--surface) !important;
  border: 1px solid var(--border) !important;
  border-radius: 6px;
  padding: 4px 10px;
  font-size: 12px;
  color: var(--text-muted) !important;
  margin: 0 !important;
}
.links a:hover, .pages a:hover {
  border-color: var(--accent) !important;
  color: var(--text) !important;
  text-decoration: none;
}

/* Tables (timpa zebra striping putih bawaan Adminer 5/6) */
table {
  background: var(--surface) !important;
  color: var(--text) !important;
  border: 1px solid var(--border) !important;
  border-radius: 8px !important;
  border-collapse: separate !important;
  border-spacing: 0 !important;
  overflow: hidden;
  margin: 12px 0 !important;
}
thead, thead tr, th, thead th, thead td {
  background: var(--surface-2) !important;
  color: var(--text-muted) !important;
  border: 0 !important;
  border-bottom: 1px solid var(--border) !important;
  font-size: 11.5px !important;
  font-weight: 600 !important;
  padding: 8px 11px !important;
  text-align: left;
  white-space: nowrap;
}
tbody, tbody tr, td, tbody th, tbody td {
  background: var(--surface) !important;
  color: var(--text) !important;
  border: 0 !important;
  border-bottom: 1px solid var(--border-subtle) !important;
  padding: 7px 11px !important;
  font-size: 12.5px !important;
}
tbody tr:nth-child(even) td,
tbody tr:nth-child(even) th,
tbody tr.odd td,
tbody tr.odd th,
.odd td,
.odd th {
  background: var(--row-alt) !important;
  color: var(--text) !important;
}
tbody tr:last-child td,
tbody tr:last-child th {
  border-bottom: 0 !important;
}
tbody tr:hover td,
tbody tr:hover th,
tr:hover td,
tr:hover th {
  background: var(--hover) !important;
}
.checked td,
.checked th,
.js .checkable .checked td,
.js .checkable .checked th {
  background: var(--checked) !important;
}
tfoot th, tfoot td {
  background: var(--surface-2) !important;
  color: var(--text-muted) !important;
  border-top: 1px solid var(--border) !important;
  border-bottom: 0 !important;
  font-weight: 600 !important;
}
td.number, th.number, .number, td[align="right"] {
  font-variant-numeric: tabular-nums !important;
}

/* Sticky Frosted Footer Bar */
.footer {
  background: transparent !important;
  border: 0 !important;
}
.footer > div {
  background: var(--surface-bar) !important;
  background-image: none !important;
  backdrop-filter: blur(10px);
  color: var(--text) !important;
  border-top: 1px solid var(--border) !important;
  left: var(--sidebar-w) !important;
  right: 0 !important;
  padding: 10px 28px !important;
  box-shadow: none !important;
}

/* Fieldsets & Form Controls */
fieldset {
  background: var(--surface) !important;
  border: 1px solid var(--border) !important;
  border-radius: 8px !important;
  padding: 10px 14px 12px 14px !important;
  margin: 8px 10px 10px 0 !important;
}
legend {
  background: var(--surface-2) !important;
  color: var(--text-muted) !important;
  border: 1px solid var(--border) !important;
  border-radius: 5px !important;
  padding: 2px 9px !important;
  font-size: 11px !important;
  font-weight: 500;
}
input, select, textarea {
  background: var(--surface-2) !important;
  color: var(--text) !important;
  border: 1px solid var(--border) !important;
  border-radius: 6px !important;
  padding: 6px 10px !important;
  font-family: var(--font-mono) !important;
  font-size: 12.5px !important;
}
input:focus, select:focus, textarea:focus {
  border-color: var(--accent) !important;
  outline: none !important;
}
input[type="checkbox"], input[type="radio"] {
  accent-color: var(--accent);
  padding: 0 !important;
}
input[type="submit"], button {
  background: var(--surface-2) !important;
  color: var(--text) !important;
  border: 1px solid var(--border) !important;
  border-radius: 6px !important;
  padding: 6px 13px !important;
  font-weight: 500 !important;
  cursor: pointer !important;
}
input[type="submit"]:hover, button:hover {
  border-color: var(--accent) !important;
  color: var(--accent) !important;
}
input[type="submit"].default,
input[name="drop"],
#content form p > input[type="submit"]:first-of-type,
fieldset input[type="submit"] {
  background: var(--accent-btn) !important;
  color: var(--btn-text) !important;
  border-color: var(--accent-btn) !important;
  font-weight: 600 !important;
}
input[type="submit"].default:hover,
fieldset input[type="submit"]:hover {
  background: var(--accent-hover) !important;
  border-color: var(--accent-hover) !important;
  color: var(--btn-text) !important;
}

/* Alerts & SQL Syntax Highlighting */
.message {
  background: var(--green-bg) !important;
  border: 1px solid var(--green) !important;
  color: var(--green) !important;
  border-radius: 8px !important;
  padding: 10px 14px !important;
}
.error {
  background: var(--red-bg) !important;
  border: 1px solid var(--red) !important;
  color: var(--red) !important;
  border-radius: 8px !important;
  padding: 10px 14px !important;
}
.warning {
  background: var(--amber-bg) !important;
  border: 1px solid var(--amber) !important;
  color: var(--amber) !important;
  border-radius: 8px !important;
  padding: 10px 14px !important;
}
pre, code, .sqlarea, .jush {
  background: var(--surface-2) !important;
  color: var(--text) !important;
  border-color: var(--border) !important;
  border-radius: 6px;
}
.jush-sql_code, .jush-sql, .jush-op { color: var(--text) !important; }
.jush-sql_keyword, .jush-kwd { color: var(--purple) !important; }
.jush-quo, .jush-sql_string { color: var(--green) !important; }
.jush-num { color: var(--yellow) !important; }
.jush-bac { color: var(--accent) !important; }

@media (max-width: 860px) {
  #menu { position: static !important; width: 100% !important; height: auto !important; border-right: 0 !important; border-bottom: 1px solid var(--border) !important; }
  #breadcrumb { position: static !important; padding: 8px 16px !important; height: auto !important; flex-wrap: wrap; }
  .logout { position: static !important; padding: 8px 16px !important; height: auto !important; }
  #content { margin: 0 !important; padding: 16px !important; }
  .footer > div { left: 0 !important; padding: 10px 16px !important; }
}

::-webkit-scrollbar { width: 8px; height: 8px; }
::-webkit-scrollbar-track { background: transparent; }
::-webkit-scrollbar-thumb { background: var(--border); border-radius: 4px; }
""";

        File.WriteAllText(Path.Combine(adminerDir, "adminer.css"), css, new UTF8Encoding(false));
    }

    public static void WriteAdminerPluginsPhp(string adminerDir)
    {
        Directory.CreateDirectory(adminerDir);
        var php = $$"""
<?php
// {{PluginsVersion}}
// Allow passwordless local development login on loopback (127.0.0.1 / ::1) only.

class EnvStackLocalPasswordless {
    public function login(string $login, string $password) {
        $remote = $_SERVER['REMOTE_ADDR'] ?? '';
        if ($remote === '127.0.0.1' || $remote === '::1') {
            return true;
        }
        return null;
    }
}

return [new EnvStackLocalPasswordless()];
""";
        File.WriteAllText(Path.Combine(adminerDir, "adminer-plugins.php"), php, new UTF8Encoding(false));
    }

    public static void SyncAdminerThemeIfInstalled(PortablePaths paths, AppConfig config)
    {
        var indexPath = Path.Combine(paths.UsrAdminer, "index.php");
        if (!File.Exists(indexPath)) return;

        var scaleKey = PortablePaths.NormalizeFontScale(config.FontScale);
        var expectedHeader = $"/* {ThemeVersion}: github-dark|ioskeley-mono|{scaleKey} */";
        var cssPath = Path.Combine(paths.UsrAdminer, "adminer.css");

        var upToDate = File.Exists(cssPath) && File.ReadAllText(cssPath).StartsWith(expectedHeader, StringComparison.Ordinal);
        if (!upToDate)
        {
            WriteAdminerThemeCss(paths.UsrAdminer, scaleKey);
        }
        else
        {
            WriteAdminerFonts(paths.UsrAdminer);
        }

        var pluginsPath = Path.Combine(paths.UsrAdminer, "adminer-plugins.php");
        if (!File.Exists(pluginsPath) || !File.ReadAllText(pluginsPath).Contains(PluginsVersion, StringComparison.Ordinal))
        {
            WriteAdminerPluginsPhp(paths.UsrAdminer);
        }
    }
}
