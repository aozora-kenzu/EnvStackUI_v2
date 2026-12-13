# Changelog

All notable changes to **EnvStackUI** will be documented in this file.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project adheres to [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

## [2.0.0] - 2026-12-13

Complete native Windows rewrite on .NET 10 + Avalonia UI 12 with full v1 parity

### Added
- **Native Avalonia UI 12 + .NET 10 Desktop Shell**: Frameless Zed-inspired 4-zone GitHub Dark workspace (`#0d1117` / `#161b22` / `#010409`) powered by embedded `IoskeleyMono` typography, 52 locally embedded Hugeicons SVGs, collapsible sidebar (`Ctrl+B`), bottom live logs drawer (`Ctrl+J`), global Command Palette (`Ctrl+K`), System Tray icon, Single-Instance focus activation, and multi-monitor safe window state persistence (`data/window-state.json`).
- **Full Service Orchestration & Stack Selector (`Choose Services`)**: Manage Apache, Nginx, PHP FastCGI (with auto-respawn supervisor), MariaDB/MySQL, PostgreSQL, Redis/Valkey, and Mailpit with exclusive web server switching (`apache` / `nginx` / `none`), automatic `mod_php` vs `mod_proxy_fcgi` detection, pre-start config checks (`httpd -t` / `nginx -t`), port conflict diagnostics, and graceful process shutdown.
- **Database Management & GitHub Dark Adminer**: Auto-initialize MariaDB/MySQL and PostgreSQL data directories inside `data/`, list/create/delete databases with strict identifier validation and system schema protection, auto-host `/__adminer/` themed with GitHub Dark + `IoskeleyMono` and loopback-only passwordless login, and launch external DB clients (HeidiSQL, DBeaver, TablePlus).
- **Virtual Hosts, Linked Sites, Per-Site PHP Pinning, Native Local SSL & Wildcard DNS**: Real-time `www/` directory watcher, framework detection (Laravel, WordPress, PHP/Composer, PHP, Static), Linked Projects outside `www/`, `.envstackrc` per-project PHP pinning with isolated FastCGI workers (`9001+`), built-in .NET X.509 `EnvStackUI Local Dev CA` + per-domain SAN certificates, optional Windows `hosts` sync, and built-in RFC 1035 UDP Wildcard DNS server (`127.0.0.54:53`) + optional Windows NRPT integration.
- **PHP Extensions & Xdebug Manager**: Scan `ext/*.dll`, toggle `extension=` and `zend_extension=` directives in `etc/php/php.ini`, and auto-configure `[xdebug]` on port `9003`.
- **Multi-Runtime Switcher, Portable Terminal & Per-Runtime PATH**: Scan 12 runtime categories across portable `bin/` and external roots, switch active versions, launch Windows Terminal / PowerShell / isolated PortableGit Bash / CMD with project-aware `PATH` and `envstack.cmd` shim, and optionally toggle individual or all runtimes in User `PATH`.
- **13-Category Online Package Manager & Pure-Managed Extractors**: Official catalogs with 24-hour disk caching and parallel `HEAD` size lookups for PHP, Node.js, Python (Astral standalone), Nginx, Apache Lounge, MariaDB, PostgreSQL, Redis, Go, PortableGit (`.7z.exe` SFX), Mailpit, Composer, and Adminer, plus Custom URL / local archive import and pure-managed `.zip`, `.tar.gz`, and `.7z` SFX extraction.
- **Live Mailpit Toast Window & Secret-Redacted Live Log Viewer**: Floating frameless notification window for incoming local emails alongside full-page and drawer live log viewers with search filtering, empty-log hiding, and automatic secret redaction.
- **Unified CLI & Built-In MCP Server**: Single `EnvStackUI.exe` binary supporting CLI subcommands (`status`, `sites`, `link`, `unlink`, `pin`, `logs`, `db list|create|delete`) and JSON-RPC 2.0 stdio MCP server (`EnvStackUI.exe mcp`) exposing 6 AI coding agent tools.
- **Verified Portable Self-Updater & Automated Test Suite**: GitHub Releases self-updater with SHA-256 verification, PE executable validation, atomic `.exe` / `.old` swap with rollback, and an offline xUnit suite covering core modules.

### Changed
- **Unified Portable `data/` Layout**: Consolidated `envstack.json`, `window-state.json`, `cache/`, `logs/`, `mysql/`, `postgres/`, and `redis/` into `data/` next to `EnvStackUI.exe` with zero Windows Registry writes and zero `%AppData%` storage for application state.
- **Zero WebView2 Dependency**: Replaced the Tauri/React web frontend with native Avalonia UI 12 rendering for faster startup and reduced runtime footprint.

### Security
- Enforced Windows DPAPI (`CurrentUser`) secret protection helpers and automatic log redaction for Bearer tokens, credentials in URLs, and key-value secrets.
- Enforced strict zip-slip path traversal protection during archive extraction, path traversal validation on package uninstall, SQL identifier validation on database operations, and On-Demand UAC elevation (`UTF-16LE` Base64 PowerShell) exclusively for explicit user-triggered system actions.
