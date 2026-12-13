## [2.0.1] - 2026-12-14

Security hardening, reliability fixes, and performance improvements

### Security
- **Fail-Closed Self-Updater SHA-256 Verification**: Refused updates when a release omits a `.sha256` checksum asset or when downloading/parsing/matching the checksum fails, and always deleted partial downloaded files on error.

### Fixed
- **Process Capture Deadlock Prevention**: Drained stdout and stderr concurrently in `ProcessUtilities.RunCapture`, `ProcessUtilities.RunProcess`, and `ElevatedPowerShellRunner` while strictly enforcing process timeouts.
- **Database, Cache & Mail Startup Verification**: Added `VerifyStayAlive` post-spawn checks to MariaDB/MySQL, PostgreSQL, Redis, and Mailpit so immediate startup crashes are surfaced with error log tails instead of reporting false running states.
- **Non-Blocking Idempotent Shutdown & Shared Log Appends**: Moved graceful service shutdown off the UI thread during exit with idempotent guards against double shutdown/dispose, and switched service/app log appenders to per-file locks with `FileShare.ReadWrite | FileShare.Delete`.
- **Windows Terminal Portable PATH Injection**: Prepended active portable runtimes and project-pinned PHP directly inside the PowerShell startup command for `wt.exe` so `PATH` persists even when Windows Terminal is already running.
- **Explicit Loopback Host for MariaDB/MySQL Clients**: Added `-h 127.0.0.1` to `mariadb`/`mysql` database commands, `mariadb-admin`/`mysqladmin` graceful shutdown, and `redis-cli` shutdown to avoid IPv6 `localhost` resolution issues.
- **Local Adminer `.php` Import & Resilient `hosts` Reads**: Fixed Custom Archive local file import for `adminer` `.php` files, allowed `.php` selection in the file picker, and guarded Windows `hosts` file reads with shared read access and exception handling.
- **Instant User PATH Propagation & Automatic Vhost Sync**: Broadcasted `WM_SETTINGCHANGE` (`Environment`) after User `PATH` updates and automatically regenerated virtual host configs when ports, TLD, `www` root, or SSL settings change in Settings.
- **Concurrent Service Busy State & Handle Cleanup**: Preserved per-service `IsBusy` indicators across UI refreshes, bounded `MailpitPoller` tracked message IDs to prevent unbounded memory growth, and disposed `Process` handles returned by launcher calls.

### Changed
- **Trailing-Chunk Async Log Reader**: Optimized `LogService.ReadLogTail` to seek only the last 512 KB of large log files and moved live log refresh I/O off the UI thread.
- **README Documentation Sync**: Removed duplicate metadata text above badges and corrected CLI `db create`/`db delete` argument order and exposed MCP tool names.
