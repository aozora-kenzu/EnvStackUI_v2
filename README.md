<div align="center">

<img src="src/EnvStackUI.App/Assets/appicon.png" alt="EnvStackUI Logo" width="96" height="96" />

<h1>EnvStackUI v2 (v2.0.0)</h1>

<p><strong>100% Portable Windows Local Dev Stack &amp; Multi-Runtime Manager (Apache, Nginx, PHP, MariaDB, PostgreSQL, Redis, Mailpit)</strong><br />
Built with <strong>.NET 10</strong> + <strong>Avalonia UI 12</strong> &middot; Zero WebView2 Overhead &middot; Styled with Zed-Inspired Layout, GitHub Dark Palette &amp; Ioskeley Mono</p>

<p>
  <code>v2.0.0</code> &middot;
  <code>Windows 10/11 x64</code> &middot;
  <code>.NET 10</code> &middot;
  <code>Avalonia UI 12.2</code> &middot;
  <a href="LICENSE"><code>MIT License</code></a>
</p>

<p>
  <a href="https://github.com/aozora-kenzu/EnvStackUI_v2/actions/workflows/ci.yml"><img src="https://badges.botsec.dev/github/actions/workflow/status/aozora-kenzu/EnvStackUI_v2/ci.yml?logo=githubactions&amp;logoColor=white" alt="CI" /></a>
  <a href="https://github.com/aozora-kenzu/EnvStackUI_v2/actions/workflows/release.yml"><img src="https://badges.botsec.dev/github/actions/workflow/status/aozora-kenzu/EnvStackUI_v2/release.yml?logo=githubactions&amp;label=release&amp;logoColor=white" alt="Release build" /></a>
  <a href="https://github.com/aozora-kenzu/EnvStackUI_v2/releases"><img src="https://badges.botsec.dev/github/v/release/aozora-kenzu/EnvStackUI_v2?logo=github&amp;logoColor=white" alt="Release" /></a>
  <a href="https://github.com/aozora-kenzu/EnvStackUI_v2/commits/main"><img src="https://badges.botsec.dev/github/last-commit/aozora-kenzu/EnvStackUI_v2?logo=github&amp;logoColor=white" alt="Last commit" /></a>
</p>

<p>
  <a href="LICENSE"><img src="https://badges.botsec.dev/github/license/aozora-kenzu/EnvStackUI_v2?logo=github&amp;logoColor=white" alt="License" /></a>
  <a href="https://github.com/aozora-kenzu/EnvStackUI_v2/releases"><img src="https://badges.botsec.dev/github/downloads/aozora-kenzu/EnvStackUI_v2/total?logo=github&amp;logoColor=white" alt="Total downloads" /></a>
  <img src="https://badges.botsec.dev/badge/Windows-10%2F11-0078D4" alt="Windows 10/11" />
  <img src="https://badges.botsec.dev/badge/.NET-10-512BD4?logo=dotnet&amp;logoColor=white" alt=".NET 10" />
  <img src="https://badges.botsec.dev/badge/Avalonia-12.2-3fb950?logo=avaloniaui&amp;logoColor=white" alt="Avalonia 12.2" />
</p>

<p>
  <a href="https://t.me/AozoraKZ"><img src="https://badges.botsec.dev/badge/Telegram-2CA5E0?logo=telegram&amp;logoColor=white" alt="Telegram" /></a>
  <a href="mailto:aozora@botsec.dev"><img src="https://badges.botsec.dev/badge/Email-D14836?logo=gmail&amp;logoColor=white" alt="Email" /></a>
  <a href="https://botsec.dev"><img src="https://badges.botsec.dev/badge/Website-58a6ff?logo=googlechrome&amp;logoColor=white" alt="Website" /></a>
</p>

<br />

<img src="docs/screenshots/overview.png" alt="EnvStackUI Environment Overview" width="900" />

</div>

---

## Overview

**EnvStackUI v2** is a fast, 100% portable Windows local development stack manager built natively on **.NET 10** and **Avalonia UI 12** with zero WebView2 overhead, zero Windows Registry writes, and zero `%AppData%` clutter. Orchestrate **Apache**, **Nginx**, **PHP FastCGI**, **MariaDB / MySQL**, **PostgreSQL**, **Redis / Valkey**, and **Mailpit** alongside multi-version runtimes (**PHP, Node.js, Python, Go, Composer, PortableGit**) from a single self-contained `EnvStackUI.exe`.

Designed with a **Zed.dev-inspired 4-zone workspace**, strict **GitHub Dark** color palette, **Ioskeley Mono** typography, **52 locally embedded Hugeicons**, a collapsible **Bottom Live Log Drawer (`Ctrl+J`)**, and a global **Command Palette (`Ctrl+K`)**, EnvStackUI keeps daily operations (`Start All`, `Restart All`, `Stop All`, virtual hosts, databases, terminal, and live logs) one click away while bundling automatic `*.test` virtual hosts, `.envstackrc` per-project PHP pinning, native X.509 local HTTPS certificates, built-in RFC 1035 Wildcard DNS, a 13-category online package manager, an integrated CLI, and a built-in **MCP (Model Context Protocol)** server for AI coding agents.

---

## Screenshots

| Core Services &amp; Stack Control (`Services`) | Virtual Hosts, PHP Pinning &amp; Local SSL (`Sites`) |
| :---: | :---: |
| <img src="docs/screenshots/services.png" alt="Core Services and Stack Control" /> | <img src="docs/screenshots/sites.png" alt="Virtual Hosts and Local SSL" /> |
| **Runtimes, Terminal &amp; User PATH (`Runtimes &amp; PATH`)** | **13-Category Online Package Manager (`Packages`)** |
| <img src="docs/screenshots/runtimes.png" alt="Runtimes and Portable PATH" /> | <img src="docs/screenshots/packages.png" alt="13-Category Online Package Manager" /> |
| **Secret-Redacted Live Log Viewer (`Logs`)** | **Portable Configuration, Ports &amp; MCP (`Settings`)** |
| <img src="docs/screenshots/logs.png" alt="Secret-Redacted Live Log Viewer" /> | <img src="docs/screenshots/settings.png" alt="Portable Configuration and MCP Settings" /> |

---

## Highlights

- **Zed-Inspired GitHub Dark Shell &amp; Ioskeley Mono Typography**
  Frameless custom titlebar with global `Start` / `Restart` / `Stop` controls, collapsible 3-group left sidebar (`Ctrl+B`), bottom live logs drawer (`Ctrl+J`), global Command Palette (`Ctrl+K`), 52 locally embedded Hugeicons SVGs, custom dark modal overlays (zero OS `MessageBox`), floating bottom-right Mailpit email toast window, System Tray integration, Single-Instance activation, and multi-monitor safe window state persistence.
- **Unified Stack Orchestrator &amp; Database Suite**
  Switch cleanly between Apache and Nginx on unified `80 / 443` ports, auto-select `mod_php` (PHP TS) vs `mod_proxy_fcgi` (PHP NTS or pinned PHP), validate configs pre-start (`httpd -t` / `nginx -t`), diagnose port conflicts, auto-initialize MariaDB/PostgreSQL data directories inside `data/`, create/delete databases with identifier validation and system schema protection, and launch auto-hosted `/__adminer/` themed in GitHub Dark + `IoskeleyMono` (loopback-only `127.0.0.1` / `::1` passwordless login).
- **Auto Virtual Hosts, Linked Projects, Per-Site PHP Pinning, Local SSL &amp; Wildcard DNS**
  Real-time `www/` directory watcher with automatic framework detection (Laravel, WordPress, PHP/Composer, PHP, Static), Linked Projects outside `www/`, `.envstackrc` per-site PHP version pinning on isolated FastCGI ports (`9001+`), native .NET X.509 `EnvStackUI Local Dev CA` + per-domain SAN certificates, optional Windows `hosts` sync, and a built-in RFC 1035 UDP Wildcard DNS responder (`127.0.0.54:53`) + optional Windows NRPT rule for zero-edit `*.test` and nested subdomains.
- **13-Category Online Package Manager &amp; Pure-Managed Extractors**
  Browse official catalogs (24-hour disk cache + parallel HTTP `HEAD` size lookup) for PHP, Node.js, Python (Astral standalone), Nginx, Apache Lounge, MariaDB, PostgreSQL, Redis, Go, PortableGit (`.7z.exe` SFX), Mailpit, Composer, and Adminer — or import custom URLs / local archives using pure-managed `.zip`, `.tar.gz`, and `.7z` SFX extractors with zip-slip protection.
- **Portable Terminal, Per-Runtime User PATH, Unified CLI &amp; Built-In MCP Server**
  Launch Windows Terminal, PowerShell, isolated PortableGit Bash, or CMD preloaded with active runtimes, project-pinned PHP, and `envstack.cmd`. Manage Windows User `PATH` per runtime or globally on explicit click, control your stack via CLI (`EnvStackUI.exe status`, `sites`, `link`, `pin`, `logs`, `db`), and connect AI coding agents via `EnvStackUI.exe mcp`.
- **100% Portable `data/` Layout &amp; Verified Self-Updater**
  All configuration, caches, window geometry, logs, and database data live strictly inside `data/` alongside `EnvStackUI.exe`. Includes Windows DPAPI (`CurrentUser`) secret protection helpers, automatic log secret redaction, On-Demand UAC elevation only for explicit user-triggered Windows tasks, and a fail-closed SHA-256 + PE verified GitHub Releases self-updater with rollback safety.

---

## Features Overview

| Page / Mode | Capabilities |
| :--- | :--- |
| **Overview** | Global `Start All` / `Restart All` / `Stop All` / `Rescan` toolbar, 4 live KPI cards (Core Services, Virtual Hosts, Local HTTPS CA, Active Runtimes), quick per-service Start/Stop cards, quick workspace shortcuts (Terminal, Adminer DB, Mailpit UI, `www/`), and discovered sites quick-launch strip |
| **Services** | `Choose Services` stack selector modal (exclusive Apache / Nginx / None + optional MariaDB, PostgreSQL, Redis, Mailpit), version pickers, external binary folder linking, port conflict diagnostics, `PHP Extensions &amp; Xdebug` (`port 9003`) modal, and Database Manager (Create / Delete DB + Adminer / external DB client launcher) |
| **Sites** | Real-time `www/` watcher + `Link Project` external directory attachment, automatic framework &amp; docroot detection, per-site `.envstackrc` PHP version pinning (`9001+` isolated FastCGI workers), `Sync hosts` + built-in UDP Wildcard DNS / NRPT toggle, and one-click `EnvStackUI Local Dev CA` trust &amp; SAN certificate management |
| **Runtimes &amp; PATH** | 2-column runtime switcher across all 12 binary categories (`portable` + external binary roots), per-runtime Windows User `PATH` toggle, `Sync All to PATH` / `Clear Managed PATH`, and isolated Portable Terminal launcher (Windows Terminal, PowerShell, PortableGit Bash, CMD) |
| **Packages** | 13 official online catalogs with 24-hour disk cache, search + smart filter pills (`NTS`/`TS`, `LTS`/`Current`, `Stable`/`Mainline`, `Installed`), live download speed &amp; ETA progress bar, pure-managed `.zip`/`.tar.gz`/`.7z.exe` SFX extraction, and Custom Archive / URL importer |
| **Logs** | Full-page and collapsible bottom drawer (`Ctrl+J`) live log viewer with per-file tabs, real-time line filtering, `Show empty logs` and `Auto-scroll` toggles, `Clear Log`, and automatic secret redaction |
| **Settings** | Font scale (`IoskeleyMono`), custom `www` root, System Tray / launch / Mailpit popup toggles, Local TLD &amp; Root CA regeneration, unified HTTP/HTTPS and service port editor, default terminal &amp; DB client paths, GitHub updater repo, and one-click copyable AI MCP JSON snippet |
| **CLI &amp; MCP** | Single-binary CLI (`status`, `sites`, `link`, `unlink`, `pin`, `logs`, `db list\|create\|delete`) and JSON-RPC 2.0 stdio MCP server (`EnvStackUI.exe mcp`) exposing 6 read/write tools for AI coding agents |

---

## Portable Setup &amp; Directory Layout

Download either standalone `EnvStackUI.exe` or `EnvStackUI-v2.0.0-win-x64-portable.zip` from the [Releases](https://github.com/aozora-kenzu/EnvStackUI_v2/releases) page (verified with their matching `.sha256` files), extract to any writable folder (including USB/external drives), and launch `EnvStackUI.exe`.

All application configuration, caches, window geometry, logs, and database data directories live strictly inside `data/` alongside `EnvStackUI.exe` — with **zero** Windows Registry writes and **zero** `%AppData%` footprint for application state. Optional Windows integrations (User `PATH`, `hosts` file, Root CA trust, NRPT rule) only run when explicitly triggered by the user.

```text
EnvStackUI/
├── EnvStackUI.exe
├── bin/                        # Portable runtimes & services (php, nginx, apache, mysql, postgres, redis, git, node, python, go, mailpit, composer)
├── data/
│   ├── envstack.json           # Portable app configuration, ports, active versions, linked sites & PHP pins
│   ├── window-state.json       # Persisted window size, position & Maximized state
│   ├── cache/
│   │   └── packages_cache.json # 24-hour cached official package catalogs
│   ├── logs/                   # Secret-redacted application & service logs
│   ├── mysql/                  # MariaDB / MySQL data directory
│   ├── postgres/               # PostgreSQL cluster data directory
│   └── redis/                  # Redis / Valkey persistence directory
├── etc/                        # Generated Apache, Nginx, PHP, DB, Redis configs & Local Dev CA certificates
├── www/                        # Default web projects directory (auto-seeded index.php on first run)
├── usr/
│   └── adminer/                # Auto-hosted Adminer + GitHub Dark theme + loopback-only passwordless plugin
└── tmp/                        # Temporary downloads, envstack.cmd CLI shim & staged updates
```

---

## CLI &amp; Built-In MCP Server

The same `EnvStackUI.exe` executable acts as the desktop GUI, a CLI tool, and a stdio MCP server:

```powershell
# CLI Mode
EnvStackUI.exe --version
EnvStackUI.exe status --json
EnvStackUI.exe sites --json
EnvStackUI.exe link C:\Projects\my-app
EnvStackUI.exe pin my-app.test 8.3.12
EnvStackUI.exe logs envstack.log --lines 100
EnvStackUI.exe db list mysql
EnvStackUI.exe db create mysql my_app_db
EnvStackUI.exe db delete mysql my_app_db
```

### MCP Server (`EnvStackUI.exe mcp`)

Add EnvStackUI to any MCP-compatible AI coding agent (Claude Code, Cursor, Windsurf, Antigravity) — or copy the prefilled JSON directly from **Settings > Built-in CLI &amp; AI MCP Server**:

```json
{
  "mcpServers": {
    "envstack": {
      "command": "C:\\Path\\To\\EnvStackUI.exe",
      "args": ["mcp"]
    }
  }
}
```

Exposed MCP tools: `envstack_status`, `envstack_list_sites`, `envstack_list_logs`, `envstack_read_log`, `envstack_list_databases`, and `envstack_create_database`.

---

## Build, Test &amp; Publish from Source

### Prerequisites
- [Windows 10 / 11 (x64)](https://www.microsoft.com/windows)
- [.NET 10 SDK](https://dotnet.microsoft.com/download)

### Quick Build &amp; Test (`build.bat`)
Runs Release xUnit tests and publishes a self-contained portable single-file executable to `dist\win-x64\EnvStackUI.exe` with `EnvStackUI.exe.sha256`:

```bat
build.bat
```

Optional flags:
- `build.bat --no-pause` — skip the final `pause` prompt for CI or automated terminal runs

### Manual Commands

```powershell
dotnet test EnvStackUI.slnx --configuration Release
dotnet build src\EnvStackUI.App\EnvStackUI.App.csproj -c Release
powershell -NoProfile -ExecutionPolicy Bypass -File scripts\publish.ps1
```

---

## Solution Architecture

```text
EnvStackUI/
├── build.bat                        # One-click Release test + portable single-file build wrapper
├── EnvStackUI.slnx                  # Solution file (Core + App + Core.Tests)
├── docs/
│   └── screenshots/                 # README application screenshots (overview, services, sites, runtimes, packages, logs, settings)
├── src/
│   ├── EnvStackUI.Core/             # Pure .NET 10 engine: Config, DPAPI, Scanner, Services, DB, Sites, SSL, DNS, Packages, Runtime, Monitoring, CLI, MCP, Updater
│   └── EnvStackUI.App/              # Avalonia UI 12 MVVM desktop app, GitHub Dark theme, embedded IoskeleyMono, HugeIcon & 52 Hugeicons SVGs
├── tests/
│   └── EnvStackUI.Core.Tests/       # Offline xUnit verification suite (21 tests across config, security, scanner, sites, services, packages, updater, CLI & MCP)
├── scripts/
│   ├── publish.ps1                  # Self-contained single-file publish + SHA-256 generator
│   └── generate-icon.ps1            # Custom GitHub Dark multi-size .ico + .png generator
└── .github/workflows/
    ├── ci.yml                       # Push/PR build & unit test pipeline
    └── release.yml                  # Tag-triggered portable exe/zip + SHA-256 + CHANGELOG release pipeline
```

---

## Support &amp; Links

- **Developer:** Aozora Kenzu / AKZ Team (`aozora@botsec.dev`)
- **Website:** [https://botsec.dev](https://botsec.dev)
- **Telegram:** [https://t.me/AozoraKZ](https://t.me/AozoraKZ)
- **GitHub:** [https://github.com/aozora-kenzu](https://github.com/aozora-kenzu)

---

## License

MIT License (Copyright (c) 2026 Aozora Kenzu / AKZ Team) — see [LICENSE](LICENSE).
