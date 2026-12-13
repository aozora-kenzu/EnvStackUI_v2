using System.Runtime.InteropServices;
using System.Text.Json;
using EnvStackUI.Core.Config;
using EnvStackUI.Core.Monitoring;
using EnvStackUI.Core.Scanning;
using EnvStackUI.Core.Services;
using EnvStackUI.Core.Sites;

namespace EnvStackUI.Core.Cli;

/// <summary>
/// Menangani mode CLI (envstack status, sites, link, unlink, pin, logs, db) serta dispatch ke MCP Server stdio.
/// </summary>
public static class CliCommandHandler
{
    private const uint AttachParentProcess = 0xFFFFFFFF;
    private const int StdOutputHandle = -11;
    private const uint FileTypeUnknown = 0;

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AttachConsole(uint dwProcessId);

    [DllImport("kernel32.dll")]
    private static extern nint GetStdHandle(int nStdHandle);

    [DllImport("kernel32.dll")]
    private static extern uint GetFileType(nint hFile);

    private static void AttachParentConsoleIfNeeded()
    {
        try
        {
            var handle = GetStdHandle(StdOutputHandle);
            if (handle == 0 || handle == -1 || GetFileType(handle) == FileTypeUnknown)
            {
                AttachConsole(AttachParentProcess);
            }
        }
        catch
        {
            // Abaikan jika stdout sudah dialihkan ke pipe
        }
    }

    public static int? TryHandleCli(string[] args, TextWriter? stdout = null, TextWriter? stderr = null)
    {
        if (args.Length == 0 || args[0] == "--wait-pid")
        {
            return null;
        }

        if (args[0] is "mcp" or "--mcp")
        {
            return McpStdioServer.Run();
        }

        if (stdout is null)
        {
            AttachParentConsoleIfNeeded();
        }

        var outWriter = stdout ?? Console.Out;
        var errWriter = stderr ?? Console.Error;

        try
        {
            RunCommand(args, PortablePaths.Resolve(), outWriter);
            outWriter.Flush();
            return 0;
        }
        catch (Exception ex)
        {
            errWriter.WriteLine($"Error: {ex.Message}");
            errWriter.Flush();
            return 1;
        }
    }

    public static void RunCommand(string[] args, PortablePaths paths, TextWriter output)
    {
        switch (args[0].ToLowerInvariant())
        {
            case "help" or "--help" or "-h":
                PrintHelp(output);
                break;

            case "--version" or "-v" or "version":
                output.WriteLine($"envstack {PortablePaths.AppVersion}");
                break;

            case "status":
                HandleStatus(args, paths, output);
                break;

            case "sites":
                HandleSites(args, paths, output);
                break;

            case "link":
                HandleLink(args, paths, output);
                break;

            case "unlink":
                HandleUnlink(args, paths, output);
                break;

            case "pin":
                HandlePin(args, paths, output);
                break;

            case "logs":
                HandleLogs(args, paths, output);
                break;

            case "db":
                HandleDb(args, paths, output);
                break;

            default:
                throw new ArgumentException($"Unknown command '{args[0]}'. Run 'envstack --help' for usage.");
        }
    }

    private static void PrintHelp(TextWriter output)
    {
        output.WriteLine(
            $"EnvStackUI v{PortablePaths.AppVersion} — Portable CLI & MCP Server\n\n" +
            "USAGE:\n  envstack <COMMAND> [OPTIONS]\n\n" +
            "COMMANDS:\n" +
            "  status [--json]             Show service ports, listening state, and active versions\n" +
            "  sites [--json]              List local and linked virtual host sites\n" +
            "  link <path>                 Link an external project folder into virtual hosts\n" +
            "  unlink <path>               Unlink an external project folder\n" +
            "  pin <domain> <ver|default>  Pin a PHP version for a site (or reset to global default)\n" +
            "  logs [name] [--lines N]     List log files or print trailing lines of a log\n" +
            "  db list [mysql|postgres]    List user databases (default: mysql)\n" +
            "  db create <name> [engine]   Create a database in MySQL/MariaDB or PostgreSQL\n" +
            "  db delete <name> [engine]   Delete a user database in MySQL/MariaDB or PostgreSQL\n" +
            "  mcp                         Start built-in stdio MCP server for AI agents\n" +
            "  --version | -v              Print application version\n" +
            "  --help | -h                 Print this help message");
    }

    private static (int Http, int Https) ResolveWebPorts(AppConfig cfg, Inventory inv)
    {
        var hasApache = BinaryScanner.GetActiveBinary(inv, cfg, "apache") is not null;
        var hasNginx = BinaryScanner.GetActiveBinary(inv, cfg, "nginx") is not null;
        if (cfg.ActiveWebServer == "nginx") return (cfg.Ports.NginxHttp, cfg.Ports.NginxHttps);
        if (cfg.ActiveWebServer == "apache") return (cfg.Ports.ApacheHttp, cfg.Ports.ApacheHttps);
        return hasApache || !hasNginx
            ? (cfg.Ports.ApacheHttp, cfg.Ports.ApacheHttps)
            : (cfg.Ports.NginxHttp, cfg.Ports.NginxHttps);
    }

    private static void HandleStatus(string[] args, PortablePaths paths, TextWriter output)
    {
        var jsonMode = args.Contains("--json", StringComparer.OrdinalIgnoreCase);
        var cfg = ConfigStore.LoadConfig(paths);
        var (inv, _) = BinaryScanner.ScanInventory(paths, cfg);

        var rows = ServiceManager.AllServices.Select(id =>
        {
            var port = id switch
            {
                "apache" => cfg.Ports.ApacheHttp,
                "nginx" => cfg.Ports.NginxHttp,
                "php" => cfg.Ports.PhpCgi,
                "mysql" => cfg.Ports.Mysql,
                "postgres" => cfg.Ports.Postgres,
                "redis" => cfg.Ports.Redis,
                "mailpit" => cfg.Ports.MailpitHttp,
                _ => 0
            };
            var bin = BinaryScanner.GetActiveBinary(inv, cfg, id);
            var listening = port > 0 && !ProcessUtilities.IsPortFree(port);
            return new
            {
                service = id,
                installed = bin is not null,
                version = bin?.Version,
                port,
                listening
            };
        }).ToList();

        if (jsonMode)
        {
            var payload = new
            {
                version = PortablePaths.AppVersion,
                root = paths.Root,
                tld = cfg.Tld,
                services = rows
            };
            output.WriteLine(JsonSerializer.Serialize(payload, ConfigStore.JsonOptions));
        }
        else
        {
            output.WriteLine($"EnvStackUI v{PortablePaths.AppVersion} ({paths.Root})");
            foreach (var r in rows)
            {
                var state = r.listening ? "LISTENING" : r.installed ? "stopped" : "not installed";
                output.WriteLine($"  {r.service,-10} {state,-14} port={r.port,-5} version={r.version ?? "-"}");
            }
        }
    }

    private static void HandleSites(string[] args, PortablePaths paths, TextWriter output)
    {
        var jsonMode = args.Contains("--json", StringComparer.OrdinalIgnoreCase);
        var cfg = ConfigStore.LoadConfig(paths);
        var (inv, _) = BinaryScanner.ScanInventory(paths, cfg);
        var wwwRoot = paths.ActiveWwwRoot(cfg);
        var sites = SiteScanner.ScanSites(wwwRoot, cfg, inv, paths.EtcSsl, paths.Root, ResolveWebPorts(cfg, inv));

        if (jsonMode)
        {
            output.WriteLine(JsonSerializer.Serialize(sites, ConfigStore.JsonOptions));
        }
        else if (sites.Count == 0)
        {
            output.WriteLine($"No sites found in {wwwRoot}");
        }
        else
        {
            foreach (var s in sites)
            {
                var php = s.PhpVersionLabel ?? "global";
                output.WriteLine($"  {s.Domain}  [{s.Framework}]  PHP={php}  {s.Path}");
            }
        }
    }

    private static void HandleLink(string[] args, PortablePaths paths, TextWriter output)
    {
        if (args.Length < 2) throw new ArgumentException("Usage: envstack link <path>");
        var trimmed = args[1].Trim().TrimEnd('\\', '/');
        if (!Directory.Exists(trimmed)) throw new DirectoryNotFoundException($"Folder does not exist: {trimmed}");

        var cfg = ConfigStore.LoadConfig(paths);
        if (!cfg.LinkedSites.Any(p => p.Equals(trimmed, StringComparison.OrdinalIgnoreCase)))
        {
            cfg.LinkedSites.Add(trimmed);
            ConfigStore.SaveConfig(paths, cfg);
        }

        var (inv, _) = BinaryScanner.ScanInventory(paths, cfg);
        var sites = SiteScanner.ScanSites(paths.ActiveWwwRoot(cfg), cfg, inv, paths.EtcSsl, paths.Root, ResolveWebPorts(cfg, inv));
        VhostGenerator.GenerateVhostConfigs(paths, cfg, sites, !WebServerConfigGenerator.ApacheUsesModPhp(inv, cfg));
        output.WriteLine($"Linked site: {trimmed}");
    }

    private static void HandleUnlink(string[] args, PortablePaths paths, TextWriter output)
    {
        if (args.Length < 2) throw new ArgumentException("Usage: envstack unlink <path>");
        var target = args[1];
        var cfg = ConfigStore.LoadConfig(paths);
        cfg.LinkedSites.RemoveAll(p => p.Equals(target, StringComparison.OrdinalIgnoreCase));
        ConfigStore.SaveConfig(paths, cfg);

        var (inv, _) = BinaryScanner.ScanInventory(paths, cfg);
        var sites = SiteScanner.ScanSites(paths.ActiveWwwRoot(cfg), cfg, inv, paths.EtcSsl, paths.Root, ResolveWebPorts(cfg, inv));
        VhostGenerator.GenerateVhostConfigs(paths, cfg, sites, !WebServerConfigGenerator.ApacheUsesModPhp(inv, cfg));
        output.WriteLine($"Unlinked site: {target}");
    }

    private static void HandlePin(string[] args, PortablePaths paths, TextWriter output)
    {
        if (args.Length < 3) throw new ArgumentException("Usage: envstack pin <domain> <version|default>");
        var domain = args[1].Trim().ToLowerInvariant();
        var ver = args[2].Trim();

        var cfg = ConfigStore.LoadConfig(paths);
        var (inv, _) = BinaryScanner.ScanInventory(paths, cfg);
        var phpBins = inv.Binaries.TryGetValue("php", out var list) ? list : [];

        var unpin = ver.Equals("default", StringComparison.OrdinalIgnoreCase) || ver.Equals("global", StringComparison.OrdinalIgnoreCase);
        BinaryItem? selected = null;
        if (unpin)
        {
            cfg.SitePhpVersions.Remove(domain);
        }
        else
        {
            selected = SiteScanner.FindPhpBinaryForPin(ver, phpBins)
                ?? throw new InvalidOperationException($"No installed PHP matching '{ver}'.");
            cfg.SitePhpVersions[domain] = selected.Id;
        }

        ConfigStore.SaveConfig(paths, cfg);
        var sites = SiteScanner.ScanSites(paths.ActiveWwwRoot(cfg), cfg, inv, paths.EtcSsl, paths.Root, ResolveWebPorts(cfg, inv));
        var site = sites.FirstOrDefault(s => s.Domain.Equals(domain, StringComparison.OrdinalIgnoreCase));
        if (site is not null)
        {
            SiteScanner.WriteEnvStackRcPhp(site.Path, selected?.Version);
        }
        VhostGenerator.GenerateVhostConfigs(paths, cfg, sites, !WebServerConfigGenerator.ApacheUsesModPhp(inv, cfg));
        output.WriteLine(selected is not null ? $"Pinned {domain} to PHP {selected.Version}" : $"Reset {domain} to global PHP default");
    }

    private static void HandleLogs(string[] args, PortablePaths paths, TextWriter output)
    {
        string? target = null;
        var lines = 100;
        for (var i = 1; i < args.Length; i++)
        {
            if (args[i] == "--lines" && i + 1 < args.Length && int.TryParse(args[i + 1], out var n))
            {
                lines = n;
                i++;
            }
            else if (target is null)
            {
                target = args[i];
            }
            else if (int.TryParse(args[i], out var posLines))
            {
                lines = posLines;
            }
        }

        if (target is not null)
        {
            var tail = LogService.ReadLogTail(paths.Logs, target, lines);
            output.WriteLine(tail.Content);
        }
        else
        {
            foreach (var log in LogService.ListLogs(paths.Logs))
            {
                output.WriteLine($"  {log.Name,-20} {log.SizeBytes,8} B  exists={log.Exists}");
            }
        }
    }

    private static void HandleDb(string[] args, PortablePaths paths, TextWriter output)
    {
        if (args.Length < 2) throw new ArgumentException("Usage: envstack db <list|create|delete> ...");
        var sub = args[1].ToLowerInvariant();
        var cfg = ConfigStore.LoadConfig(paths);
        var (inv, _) = BinaryScanner.ScanInventory(paths, cfg);

        switch (sub)
        {
            case "list":
            {
                var engine = args.Length >= 3 ? args[2] : "mysql";
                foreach (var db in DatabaseManager.ListDatabases(engine, cfg, inv))
                    output.WriteLine(db);
                break;
            }
            case "create":
            {
                if (args.Length < 3) throw new ArgumentException("Usage: envstack db create <name> [mysql|postgres]");
                var name = args[2];
                var engine = args.Length >= 4 ? args[3] : "mysql";
                DatabaseManager.CreateDatabase(engine, name, cfg, inv);
                output.WriteLine($"Created database '{name}' ({engine})");
                break;
            }
            case "delete":
            {
                if (args.Length < 3) throw new ArgumentException("Usage: envstack db delete <name> [mysql|postgres]");
                var name = args[2];
                var engine = args.Length >= 4 ? args[3] : "mysql";
                DatabaseManager.DeleteDatabase(engine, name, cfg, inv);
                output.WriteLine($"Deleted database '{name}' ({engine})");
                break;
            }
            default:
                throw new ArgumentException("Usage: envstack db <list|create|delete> ...");
        }
    }
}
