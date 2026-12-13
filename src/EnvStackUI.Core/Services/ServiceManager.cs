using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text;
using EnvStackUI.Core.Config;
using EnvStackUI.Core.Monitoring;
using EnvStackUI.Core.Scanning;
using EnvStackUI.Core.Sites;

namespace EnvStackUI.Core.Services;

/// <summary>
/// Mengelola siklus hidup seluruh service lokal (Apache, Nginx, PHP FastCGI + pinned workers,
/// MariaDB/MySQL, PostgreSQL, Redis, Mailpit) termasuk validasi config dan graceful shutdown.
/// </summary>
public sealed class ServiceManager : IDisposable
{
    public static readonly string[] AllServices =
    [
        "apache", "nginx", "php", "mysql", "postgres", "redis", "mailpit"
    ];

    private sealed class RunningProc
    {
        public Process? Process { get; set; }
        public int Pid { get; set; }
        public bool DesiredRunning { get; set; }
        public string? ExePath { get; set; }
        public int Port { get; set; }
        public CancellationTokenSource? SupervisorCts { get; set; }
    }

    private static readonly ConcurrentDictionary<string, object> LogFileLocks = new(StringComparer.OrdinalIgnoreCase);

    private readonly object _sync = new();
    private readonly Dictionary<string, RunningProc> _procs = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _errors = new(StringComparer.OrdinalIgnoreCase);
    private readonly LogService _logService;

    public event Action<string>? ServiceStatusChanged;

    public ServiceManager(LogService logService)
    {
        _logService = logService;
    }

    public static void CleanupOrphanPids(PortablePaths paths)
    {
        foreach (var (pidName, expectedExe) in new[] { ("httpd.pid", "httpd.exe"), ("nginx.pid", "nginx.exe") })
        {
            var pidFile = Path.Combine(paths.Tmp, pidName);
            if (!File.Exists(pidFile)) continue;
            try
            {
                if (int.TryParse(File.ReadAllText(pidFile).Trim(), out var pid))
                {
                    var img = ProcessUtilities.ImageNameForPid(pid);
                    if (img is not null && img.Equals(expectedExe, StringComparison.OrdinalIgnoreCase))
                    {
                        ProcessUtilities.KillProcessTree(pid);
                    }
                }
                File.Delete(pidFile);
            }
            catch
            {
                // Abaikan error cleanup PID lama
            }
        }
    }

    public static bool EnsureServiceSelectionInitialized(AppConfig config, Inventory inventory)
    {
        var changed = false;

        if (config.ActiveWebServer is not ("apache" or "nginx" or "none"))
        {
            var hasApache = BinaryScanner.GetActiveBinary(inventory, config, "apache") is not null;
            var hasNginx = BinaryScanner.GetActiveBinary(inventory, config, "nginx") is not null;
            config.ActiveWebServer = hasApache ? "apache" : hasNginx ? "nginx" : "apache";
            if (config.Ports.NginxHttp == 8080 && config.Ports.NginxHttps == 8443)
            {
                config.Ports.NginxHttp = config.Ports.ApacheHttp;
                config.Ports.NginxHttps = config.Ports.ApacheHttps;
            }
            changed = true;
        }

        if (config.EnabledServices is null)
        {
            var list = PortablePaths.OptionalServices
                .Where(id => BinaryScanner.GetActiveBinary(inventory, config, id) is not null)
                .ToList();
            if (list.Count == 0)
            {
                list = ["mysql", "mailpit"];
            }
            config.EnabledServices = list;
            changed = true;
        }

        return changed;
    }

    public static void AutoEnableInstalledService(AppConfig config, Inventory inventory, string kind)
    {
        EnsureServiceSelectionInitialized(config, inventory);
        if (PortablePaths.OptionalServices.Contains(kind, StringComparer.OrdinalIgnoreCase))
        {
            var current = config.EnabledServices ?? [];
            if (!current.Contains(kind, StringComparer.OrdinalIgnoreCase))
            {
                current.Add(kind.ToLowerInvariant());
            }
            config.EnabledServices = PortablePaths.NormalizeEnabledServices(current);
        }
        else if (kind.Equals("apache", StringComparison.OrdinalIgnoreCase) || kind.Equals("nginx", StringComparison.OrdinalIgnoreCase))
        {
            var currentHasBin = config.ActiveWebServer is "apache" or "nginx"
                                && BinaryScanner.GetActiveBinary(inventory, config, config.ActiveWebServer) is not null;
            if (config.ActiveWebServer == "none" || !currentHasBin)
            {
                config.ActiveWebServer = kind.ToLowerInvariant();
            }
        }
    }

    public static List<string> VisibleServiceIds(Inventory inventory, AppConfig config, HashSet<string> runningIds)
    {
        var web = config.ActiveWebServer is "apache" or "nginx" or "none" ? config.ActiveWebServer : "apache";
        var hasPhp = BinaryScanner.GetActiveBinary(inventory, config, "php") is not null;
        var needFcgi = runningIds.Contains("php")
                       || web == "nginx"
                       || (web == "apache" && hasPhp && !WebServerConfigGenerator.ApacheUsesModPhp(inventory, config));

        bool IsOptEnabled(string id) =>
            runningIds.Contains(id) ||
            (config.EnabledServices is null || config.EnabledServices.Contains(id, StringComparer.OrdinalIgnoreCase));

        var ids = new List<string>();
        if (web == "apache" || runningIds.Contains("apache")) ids.Add("apache");
        if (web == "nginx" || runningIds.Contains("nginx")) ids.Add("nginx");
        if (needFcgi) ids.Add("php");
        foreach (var opt in PortablePaths.OptionalServices)
        {
            if (IsOptEnabled(opt)) ids.Add(opt);
        }
        return ids;
    }

    public static List<string> ServicesToStartAll(Inventory inventory, AppConfig config)
    {
        var visible = VisibleServiceIds(inventory, config, []);
        var ids = new List<string>();

        if (visible.Contains("php") && BinaryScanner.GetActiveBinary(inventory, config, "php") is not null)
            ids.Add("php");

        foreach (var opt in PortablePaths.OptionalServices)
        {
            if (visible.Contains(opt) && BinaryScanner.GetActiveBinary(inventory, config, opt) is not null)
                ids.Add(opt);
        }

        foreach (var web in new[] { "apache", "nginx" })
        {
            if (visible.Contains(web) && BinaryScanner.GetActiveBinary(inventory, config, web) is not null)
                ids.Add(web);
        }
        return ids;
    }

    public static (int HttpPort, int HttpsPort) ResolveActiveWebPorts(AppConfig config, IReadOnlyList<ServiceStatus> statuses)
    {
        bool IsState(string id, string st) => statuses.Any(s => s.Id == id && s.State == st);
        bool IsInstalled(string id) => statuses.Any(s => s.Id == id && s.Installed);

        if (IsState("apache", "running")) return (config.Ports.ApacheHttp, config.Ports.ApacheHttps);
        if (IsState("nginx", "running")) return (config.Ports.NginxHttp, config.Ports.NginxHttps);
        if (config.ActiveWebServer == "nginx") return (config.Ports.NginxHttp, config.Ports.NginxHttps);
        if (config.ActiveWebServer == "apache") return (config.Ports.ApacheHttp, config.Ports.ApacheHttps);
        if (IsInstalled("apache")) return (config.Ports.ApacheHttp, config.Ports.ApacheHttps);
        if (IsInstalled("nginx")) return (config.Ports.NginxHttp, config.Ports.NginxHttps);
        return (config.Ports.ApacheHttp, config.Ports.ApacheHttps);
    }

    public List<ServiceStatus> GetAllStatuses(AppConfig config, Inventory inventory)
    {
        lock (_sync)
        {
            var list = new List<ServiceStatus>(AllServices.Length);
            foreach (var id in AllServices)
            {
                var active = BinaryScanner.GetActiveBinary(inventory, config, id);
                var (port, secondaryPort, label) = id switch
                {
                    "nginx" => (config.Ports.NginxHttp, (int?)config.Ports.NginxHttps, "Nginx"),
                    "apache" => (config.Ports.ApacheHttp, (int?)config.Ports.ApacheHttps, "Apache"),
                    "php" => (config.Ports.PhpCgi, (int?)null, "PHP FastCGI"),
                    "mysql" => (config.Ports.Mysql, (int?)null, "MariaDB / MySQL"),
                    "postgres" => (config.Ports.Postgres, (int?)null, "PostgreSQL"),
                    "redis" => (config.Ports.Redis, (int?)null, "Redis"),
                    "mailpit" => (config.Ports.MailpitHttp, (int?)config.Ports.MailpitSmtp, "Mailpit"),
                    _ => (0, (int?)null, id)
                };

                var state = "stopped";
                int? pid = null;

                if (_procs.TryGetValue(id, out var entry))
                {
                    var alive = IsEntryAlive(entry);
                    if (alive)
                    {
                        state = "running";
                        pid = entry.Pid;
                    }
                    else if (entry.DesiredRunning && id == "php")
                    {
                        state = "starting";
                    }
                    else
                    {
                        entry.DesiredRunning = false;
                    }
                }

                _errors.TryGetValue(id, out var lastError);
                if (state == "stopped" && lastError is not null)
                {
                    state = "error";
                }

                list.Add(new ServiceStatus
                {
                    Id = id,
                    Label = label,
                    State = state,
                    Port = port,
                    SecondaryPort = secondaryPort,
                    Pid = pid,
                    Version = active?.Version,
                    Source = active?.Source,
                    Installed = active is not null,
                    LastError = lastError
                });
            }
            return list;
        }
    }

    public List<ServiceStatus> GetVisibleStatuses(AppConfig config, Inventory inventory)
    {
        var all = GetAllStatuses(config, inventory);
        var runningIds = all
            .Where(s => s.State is "running" or "starting")
            .Select(s => s.Id)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var allowed = VisibleServiceIds(inventory, config, runningIds);
        return all.Where(s => allowed.Contains(s.Id, StringComparer.OrdinalIgnoreCase)).ToList();
    }

    public void StartService(string id, PortablePaths paths, AppConfig config, Inventory inventory)
    {
        if (!AllServices.Contains(id, StringComparer.OrdinalIgnoreCase))
            throw new ArgumentException($"Unknown service: {id}");

        id = id.ToLowerInvariant();
        lock (_sync)
        {
            _errors.Remove(id);
            if (_procs.TryGetValue(id, out var existing) && IsEntryAlive(existing))
                return;
        }

        var bin = BinaryScanner.GetActiveBinary(inventory, config, id)
            ?? throw new InvalidOperationException($"No binary installed or selected for '{id}'.");

        try
        {
            switch (id)
            {
                case "nginx":
                    SyncPinnedPhpWorkers(paths, config, inventory);
                    StartNginx(bin, paths, config, inventory);
                    break;
                case "apache":
                    SyncPinnedPhpWorkers(paths, config, inventory);
                    StartApache(bin, paths, config, inventory);
                    break;
                case "php":
                    StartPhp(bin, paths, config);
                    SyncPinnedPhpWorkers(paths, config, inventory);
                    break;
                case "mysql":
                    StartMysql(bin, paths, config);
                    break;
                case "postgres":
                    StartPostgres(bin, paths, config);
                    break;
                case "redis":
                    StartRedis(bin, paths, config);
                    break;
                case "mailpit":
                    StartMailpit(bin, paths, config);
                    break;
            }

            _logService.AppendAppLog(paths.Logs, "INFO", $"Started service '{id}' ({bin.Version})");
            ServiceStatusChanged?.Invoke(id);
        }
        catch (Exception ex)
        {
            lock (_sync)
            {
                _errors[id] = ex.Message;
            }
            _logService.AppendAppLog(paths.Logs, "ERROR", $"Failed to start '{id}': {ex.Message}");
            ServiceStatusChanged?.Invoke(id);
            throw;
        }
    }

    public void StopService(string id, PortablePaths paths)
    {
        id = id.ToLowerInvariant();
        RunningProc? entry;
        lock (_sync)
        {
            _procs.TryGetValue(id, out entry);
            _procs.Remove(id);
        }

        var stoppedPort = 0;
        if (entry is not null)
        {
            stoppedPort = entry.Port;
            entry.DesiredRunning = false;
            try { entry.SupervisorCts?.Cancel(); } catch { }
            try { entry.SupervisorCts?.Dispose(); } catch { }

            var graceful = TryGracefulStop(id, entry, paths);
            if (!graceful)
            {
                // Hentikan seluruh tree proses terlebih dulu agar child worker (mis. Apache mpm_winnt) tidak tertinggal
                ProcessUtilities.KillProcessTree(entry.Pid);
                try
                {
                    if (entry.Process is not null && !entry.Process.HasExited)
                    {
                        entry.Process.Kill(entireProcessTree: true);
                        entry.Process.WaitForExit(1500);
                    }
                }
                catch { }
            }
            try { entry.Process?.Dispose(); } catch { }
        }

        if (id == "nginx")
        {
            CleanupPidFile(Path.Combine(paths.Tmp, "nginx.pid"));
            if (stoppedPort > 0) ProcessUtilities.KillListeningProcessIfImage(stoppedPort, "nginx.exe");
        }
        else if (id == "apache")
        {
            CleanupPidFile(Path.Combine(paths.Tmp, "httpd.pid"));
            if (stoppedPort > 0) ProcessUtilities.KillListeningProcessIfImage(stoppedPort, "httpd.exe");
        }

        if (stoppedPort > 0)
        {
            ProcessUtilities.WaitForPortFree(stoppedPort, 2500);
        }

        if (id == "php")
        {
            StopAllPinnedPhpWorkers();
        }

        lock (_sync)
        {
            _errors.Remove(id);
        }
        _logService.AppendAppLog(paths.Logs, "INFO", $"Stopped service '{id}'");
        ServiceStatusChanged?.Invoke(id);
    }

    public void CleanupWebServerPorts(string id, int httpPort, int httpsPort, PortablePaths paths)
    {
        var (pidName, expectedImg) = id switch
        {
            "nginx" => ("nginx.pid", "nginx.exe"),
            "apache" => ("httpd.pid", "httpd.exe"),
            _ => (string.Empty, string.Empty)
        };
        if (string.IsNullOrEmpty(pidName)) return;

        var pidFile = Path.Combine(paths.Tmp, pidName);
        if (File.Exists(pidFile))
        {
            try
            {
                if (int.TryParse(File.ReadAllText(pidFile).Trim(), out var pid))
                {
                    var img = ProcessUtilities.ImageNameForPid(pid);
                    if (img is not null && img.Equals(expectedImg, StringComparison.OrdinalIgnoreCase))
                    {
                        ProcessUtilities.KillProcessTree(pid);
                    }
                }
                File.Delete(pidFile);
            }
            catch { }
        }

        if (httpPort > 0)
        {
            ProcessUtilities.KillListeningProcessIfImage(httpPort, expectedImg);
            ProcessUtilities.WaitForPortFree(httpPort, 1500);
        }
        if (httpsPort > 0)
        {
            ProcessUtilities.KillListeningProcessIfImage(httpsPort, expectedImg);
            ProcessUtilities.WaitForPortFree(httpsPort, 1500);
        }
    }

    public List<string> StartAll(PortablePaths paths, AppConfig config, Inventory inventory)
    {
        var errors = new List<string>();
        foreach (var id in ServicesToStartAll(inventory, config))
        {
            try
            {
                StartService(id, paths, config, inventory);
            }
            catch (Exception ex)
            {
                errors.Add($"{id}: {ex.Message}");
            }
        }
        return errors;
    }

    public List<string> RestartAll(PortablePaths paths, AppConfig config, Inventory inventory)
    {
        var runningIds = GetAllStatuses(config, inventory)
            .Where(s => s.State is "running" or "starting")
            .Select(s => s.Id)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var activeStack = ServicesToStartAll(inventory, config);
        string[] order = ["php", "mysql", "postgres", "redis", "mailpit", "apache", "nginx"];
        var targets = order
            .Where(id => (runningIds.Contains(id) || activeStack.Contains(id, StringComparer.OrdinalIgnoreCase))
                         && BinaryScanner.GetActiveBinary(inventory, config, id) is not null)
            .ToList();

        StopAll(paths, config);
        Thread.Sleep(250);

        var errors = new List<string>();
        foreach (var id in targets)
        {
            try { StartService(id, paths, config, inventory); }
            catch (Exception ex) { errors.Add($"{id}: {ex.Message}"); }
        }
        return errors;
    }

    public void StopAll(PortablePaths paths, AppConfig? config = null)
    {
        foreach (var id in AllServices)
        {
            try { StopService(id, paths); } catch { }
        }
        StopAllPinnedPhpWorkers();
        if (config is not null)
        {
            CleanupWebServerPorts("apache", config.Ports.ApacheHttp, config.Ports.ApacheHttps, paths);
            CleanupWebServerPorts("nginx", config.Ports.NginxHttp, config.Ports.NginxHttps, paths);
        }
    }

    public void SyncPinnedPhpWorkers(PortablePaths paths, AppConfig config, Inventory inventory)
    {
        var pinnedPorts = SiteScanner.ResolvePinnedPhpPorts(config, inventory);
        var phpBins = inventory.Binaries.TryGetValue("php", out var list) ? list : [];

        var desiredByPort = new Dictionary<int, BinaryItem>();
        foreach (var (binId, port) in pinnedPorts)
        {
            var bin = phpBins.FirstOrDefault(b => b.Id.Equals(binId, StringComparison.OrdinalIgnoreCase));
            if (bin is not null) desiredByPort[port] = bin;
        }

        List<(string Key, int Port, string? ExePath)> existing;
        lock (_sync)
        {
            existing = _procs
                .Where(kv => kv.Key.StartsWith("php_pin:", StringComparison.Ordinal))
                .Select(kv => (kv.Key, kv.Value.Port, kv.Value.ExePath))
                .ToList();
        }

        foreach (var (key, port, exePath) in existing)
        {
            var keep = desiredByPort.TryGetValue(port, out var wantedBin) &&
                       string.Equals(exePath, Path.Combine(wantedBin.RootDir, "php-cgi.exe"), StringComparison.OrdinalIgnoreCase);
            if (!keep)
            {
                StopSinglePinnedWorker(key);
            }
        }

        foreach (var (port, bin) in desiredByPort)
        {
            var key = $"php_pin:{port}";
            lock (_sync)
            {
                if (_procs.TryGetValue(key, out var e) && IsEntryAlive(e)) continue;
            }

            if (!ProcessUtilities.IsPortFree(port))
            {
                throw ProcessUtilities.PortInUseError(port, $"Pinned PHP ({bin.Version})");
            }

            var phpCgi = Path.Combine(bin.RootDir, "php-cgi.exe");
            if (!File.Exists(phpCgi))
            {
                throw new FileNotFoundException($"php-cgi.exe not found for pinned PHP {bin.Version} in {bin.RootDir}");
            }

            var iniName = PhpIniManager.PinnedPhpIniFilename(bin);
            var iniPath = PhpIniManager.EnsurePhpIniForVersion(bin.RootDir, paths, config, iniName);
            var bindAddr = $"127.0.0.1:{port}";
            var proc = SpawnPhpCgi(phpCgi, bin.RootDir, bindAddr, iniPath, paths.Logs);
            var cts = new CancellationTokenSource();

            lock (_sync)
            {
                _procs[key] = new RunningProc
                {
                    Process = proc,
                    Pid = proc.Id,
                    DesiredRunning = true,
                    ExePath = phpCgi,
                    Port = port,
                    SupervisorCts = cts
                };
            }

            _logService.AppendAppLog(paths.Logs, "INFO", $"Started pinned PHP {bin.Version} FastCGI worker on {bindAddr}");
            StartPhpSupervisorLoop(key, phpCgi, bin.RootDir, bindAddr, iniPath, paths.Logs, cts.Token);
        }
    }

    private void StopAllPinnedPhpWorkers()
    {
        List<string> keys;
        lock (_sync)
        {
            keys = _procs.Keys.Where(k => k.StartsWith("php_pin:", StringComparison.Ordinal)).ToList();
        }
        foreach (var k in keys) StopSinglePinnedWorker(k);
    }

    private void StopSinglePinnedWorker(string key)
    {
        RunningProc? entry;
        lock (_sync)
        {
            _procs.TryGetValue(key, out entry);
            _procs.Remove(key);
        }
        if (entry is null) return;
        entry.DesiredRunning = false;
        try { entry.SupervisorCts?.Cancel(); } catch { }
        try { entry.SupervisorCts?.Dispose(); } catch { }
        ProcessUtilities.KillProcessTree(entry.Pid);
        try { entry.Process?.Dispose(); } catch { }
    }

    private void StartNginx(BinaryItem bin, PortablePaths paths, AppConfig config, Inventory inventory)
    {
        CleanupWebServerPorts("nginx", config.Ports.NginxHttp, config.AutoSsl ? config.Ports.NginxHttps : 0, paths);
        if (!ProcessUtilities.IsPortFree(config.Ports.NginxHttp))
            throw ProcessUtilities.PortInUseError(config.Ports.NginxHttp, "Nginx HTTP");
        if (config.AutoSsl && !ProcessUtilities.IsPortFree(config.Ports.NginxHttps))
            throw ProcessUtilities.PortInUseError(config.Ports.NginxHttps, "Nginx HTTPS");

        var wwwRoot = paths.ActiveWwwRoot(config);
        var sites = SiteScanner.ScanSites(wwwRoot, config, inventory, paths.EtcSsl, paths.Root, (config.Ports.NginxHttp, config.Ports.NginxHttps));
        VhostGenerator.GenerateVhostConfigs(paths, config, sites, !WebServerConfigGenerator.ApacheUsesModPhp(inventory, config));

        var confPath = WebServerConfigGenerator.WriteNginxMainConf(bin, paths, config);
        var nginxDir = bin.RootDir;

        var (testCode, _, testErr) = ProcessUtilities.RunProcess(
            bin.ExePath,
            ["-t", "-p", PortablePaths.SlashPath(nginxDir), "-c", PortablePaths.SlashPath(confPath)],
            nginxDir);
        if (testCode != 0)
        {
            throw new InvalidOperationException($"Nginx config syntax error: {testErr.Trim()}");
        }

        var errLogPath = Path.Combine(paths.Logs, "nginx-error.log");
        var proc = SpawnWithFileLogs(
            bin.ExePath,
            ["-p", PortablePaths.SlashPath(nginxDir), "-c", PortablePaths.SlashPath(confPath)],
            nginxDir,
            stdoutLogPath: null,
            stderrLogPath: errLogPath);

        VerifyStayAlive(proc, "Nginx", errLogPath, checks: 6);

        lock (_sync)
        {
            _procs["nginx"] = new RunningProc
            {
                Process = proc,
                Pid = proc.Id,
                DesiredRunning = true,
                ExePath = bin.ExePath,
                Port = config.Ports.NginxHttp
            };
        }
    }

    private void StartApache(BinaryItem bin, PortablePaths paths, AppConfig config, Inventory inventory)
    {
        CleanupWebServerPorts("apache", config.Ports.ApacheHttp, config.AutoSsl ? config.Ports.ApacheHttps : 0, paths);
        if (!ProcessUtilities.IsPortFree(config.Ports.ApacheHttp))
            throw ProcessUtilities.PortInUseError(config.Ports.ApacheHttp, "Apache HTTP");
        if (config.AutoSsl && !ProcessUtilities.IsPortFree(config.Ports.ApacheHttps))
            throw ProcessUtilities.PortInUseError(config.Ports.ApacheHttps, "Apache HTTPS");

        var wwwRoot = paths.ActiveWwwRoot(config);
        var sites = SiteScanner.ScanSites(wwwRoot, config, inventory, paths.EtcSsl, paths.Root, (config.Ports.ApacheHttp, config.Ports.ApacheHttps));
        VhostGenerator.GenerateVhostConfigs(paths, config, sites, !WebServerConfigGenerator.ApacheUsesModPhp(inventory, config));

        var confPath = WebServerConfigGenerator.WriteApacheMainConf(bin, paths, config, inventory);
        var apacheRoot = WebServerConfigGenerator.ResolveApacheSrvRoot(bin.RootDir);

        var (testCode, _, testErr) = ProcessUtilities.RunProcess(
            bin.ExePath,
            ["-t", "-f", PortablePaths.SlashPath(confPath)],
            apacheRoot);
        if (testCode != 0)
        {
            throw new InvalidOperationException($"Apache config syntax error: {testErr.Trim()}");
        }

        var errLogPath = Path.Combine(paths.Logs, "apache-error.log");
        var proc = SpawnWithFileLogs(
            bin.ExePath,
            ["-f", PortablePaths.SlashPath(confPath), "-DFOREGROUND"],
            apacheRoot,
            stdoutLogPath: null,
            stderrLogPath: errLogPath);

        VerifyStayAlive(proc, "Apache", errLogPath, checks: 7);

        lock (_sync)
        {
            _procs["apache"] = new RunningProc
            {
                Process = proc,
                Pid = proc.Id,
                DesiredRunning = true,
                ExePath = bin.ExePath,
                Port = config.Ports.ApacheHttp
            };
        }
    }

    private void StartPhp(BinaryItem bin, PortablePaths paths, AppConfig config)
    {
        if (!ProcessUtilities.IsPortFree(config.Ports.PhpCgi))
            throw ProcessUtilities.PortInUseError(config.Ports.PhpCgi, "PHP FastCGI");

        var phpCgi = Path.Combine(bin.RootDir, "php-cgi.exe");
        if (!File.Exists(phpCgi))
            throw new FileNotFoundException($"php-cgi.exe not found in {bin.RootDir}");

        var iniPath = PhpIniManager.EnsurePhpIni(bin.RootDir, paths, config);
        var bindAddr = $"127.0.0.1:{config.Ports.PhpCgi}";
        var proc = SpawnPhpCgi(phpCgi, bin.RootDir, bindAddr, iniPath, paths.Logs);
        var cts = new CancellationTokenSource();

        lock (_sync)
        {
            _procs["php"] = new RunningProc
            {
                Process = proc,
                Pid = proc.Id,
                DesiredRunning = true,
                ExePath = phpCgi,
                Port = config.Ports.PhpCgi,
                SupervisorCts = cts
            };
        }

        StartPhpSupervisorLoop("php", phpCgi, bin.RootDir, bindAddr, iniPath, paths.Logs, cts.Token);
    }

    private void StartPhpSupervisorLoop(
        string key,
        string phpCgi,
        string phpDir,
        string bindAddr,
        string iniPath,
        string logsDir,
        CancellationToken ct)
    {
        _ = Task.Run(async () =>
        {
            while (!ct.IsCancellationRequested)
            {
                try { await Task.Delay(800, ct); } catch { break; }

                var shouldRespawn = false;
                lock (_sync)
                {
                    if (!_procs.TryGetValue(key, out var entry) || !entry.DesiredRunning) break;
                    if (!IsEntryAlive(entry)) shouldRespawn = true;
                }

                if (!shouldRespawn) continue;

                try
                {
                    var newProc = SpawnPhpCgi(phpCgi, phpDir, bindAddr, iniPath, logsDir);
                    lock (_sync)
                    {
                        if (_procs.TryGetValue(key, out var entry) && entry.DesiredRunning)
                        {
                            try { entry.Process?.Dispose(); } catch { }
                            entry.Process = newProc;
                            entry.Pid = newProc.Id;
                        }
                        else
                        {
                            ProcessUtilities.KillProcessTree(newProc.Id);
                            newProc.Dispose();
                            break;
                        }
                    }
                }
                catch (Exception ex)
                {
                    if (key == "php")
                    {
                        lock (_sync) { _errors["php"] = $"Respawn failed: {ex.Message}"; }
                        ServiceStatusChanged?.Invoke("php");
                    }
                    break;
                }
            }
        }, ct);
    }

    private void StartMysql(BinaryItem bin, PortablePaths paths, AppConfig config)
    {
        if (!ProcessUtilities.IsPortFree(config.Ports.Mysql))
            throw ProcessUtilities.PortInUseError(config.Ports.Mysql, "Database");

        var baseDir = bin.RootDir;
        var myIni = WebServerConfigGenerator.WriteMysqlIni(baseDir, paths, config);
        EnsureMysqlDataDirInitialized(bin, baseDir, paths);

        var errLogPath = Path.Combine(paths.Logs, "mysql-error.log");
        var proc = SpawnWithFileLogs(
            bin.ExePath,
            [$"--defaults-file={PortablePaths.SlashPath(myIni)}", "--console"],
            baseDir,
            stdoutLogPath: null,
            stderrLogPath: errLogPath);

        VerifyStayAlive(proc, "MariaDB / MySQL", errLogPath, checks: 8);

        lock (_sync)
        {
            _procs["mysql"] = new RunningProc
            {
                Process = proc,
                Pid = proc.Id,
                DesiredRunning = true,
                ExePath = bin.ExePath,
                Port = config.Ports.Mysql
            };
        }
    }

    private static void EnsureMysqlDataDirInitialized(BinaryItem bin, string baseDir, PortablePaths paths)
    {
        if (Directory.Exists(Path.Combine(paths.DataMysql, "mysql"))) return;

        Directory.CreateDirectory(paths.DataMysql);
        var mariaInit = Path.Combine(baseDir, "bin", "mariadb-install-db.exe");
        var mysqlInit = Path.Combine(baseDir, "bin", "mysql_install_db.exe");

        (int ExitCode, string Stdout, string Stderr) res;
        if (File.Exists(mariaInit))
        {
            res = ProcessUtilities.RunProcess(mariaInit, [$"--datadir={PortablePaths.SlashPath(paths.DataMysql)}"], baseDir, 60000);
        }
        else if (File.Exists(mysqlInit))
        {
            res = ProcessUtilities.RunProcess(mysqlInit, [$"--datadir={PortablePaths.SlashPath(paths.DataMysql)}"], baseDir, 60000);
        }
        else
        {
            res = ProcessUtilities.RunProcess(
                bin.ExePath,
                ["--initialize-insecure", $"--basedir={PortablePaths.SlashPath(baseDir)}", $"--datadir={PortablePaths.SlashPath(paths.DataMysql)}"],
                baseDir,
                60000);
        }

        if (res.ExitCode != 0)
        {
            throw new InvalidOperationException($"Database initialization failed: {res.Stderr.Trim()} {res.Stdout.Trim()}".Trim());
        }
    }

    private void StartPostgres(BinaryItem bin, PortablePaths paths, AppConfig config)
    {
        if (!ProcessUtilities.IsPortFree(config.Ports.Postgres))
            throw ProcessUtilities.PortInUseError(config.Ports.Postgres, "PostgreSQL");

        var binDir = Path.GetDirectoryName(bin.ExePath) ?? bin.BinDir;
        Directory.CreateDirectory(paths.DataPostgres);

        if (!File.Exists(Path.Combine(paths.DataPostgres, "PG_VERSION")))
        {
            var initDb = Path.Combine(binDir, "initdb.exe");
            if (!File.Exists(initDb))
                throw new FileNotFoundException($"initdb.exe not found in {binDir}");

            var (code, stdout, stderr) = ProcessUtilities.RunProcess(
                initDb,
                ["-D", PortablePaths.SlashPath(paths.DataPostgres), "-U", "postgres", "--auth=trust", "-E", "UTF8"],
                binDir,
                60000);
            if (code != 0)
                throw new InvalidOperationException($"PostgreSQL initdb failed: {stderr.Trim()} {stdout.Trim()}".Trim());
        }

        var logPath = Path.Combine(paths.Logs, "postgres-error.log");
        var proc = SpawnWithFileLogs(
            bin.ExePath,
            ["-D", PortablePaths.SlashPath(paths.DataPostgres), "-p", config.Ports.Postgres.ToString(), "-h", "127.0.0.1"],
            binDir,
            stdoutLogPath: logPath,
            stderrLogPath: logPath);

        VerifyStayAlive(proc, "PostgreSQL", logPath, checks: 8);

        lock (_sync)
        {
            _procs["postgres"] = new RunningProc
            {
                Process = proc,
                Pid = proc.Id,
                DesiredRunning = true,
                ExePath = bin.ExePath,
                Port = config.Ports.Postgres
            };
        }
    }

    private void StartRedis(BinaryItem bin, PortablePaths paths, AppConfig config)
    {
        if (!ProcessUtilities.IsPortFree(config.Ports.Redis))
            throw ProcessUtilities.PortInUseError(config.Ports.Redis, "Redis");

        var confPath = WebServerConfigGenerator.WriteRedisConf(paths, config);
        var logPath = Path.Combine(paths.Logs, "redis.log");
        var workDir = Path.GetDirectoryName(bin.ExePath) ?? bin.RootDir;

        var proc = SpawnWithFileLogs(
            bin.ExePath,
            [PortablePaths.SlashPath(confPath)],
            workDir,
            stdoutLogPath: logPath,
            stderrLogPath: logPath);

        VerifyStayAlive(proc, "Redis", logPath, checks: 6);

        lock (_sync)
        {
            _procs["redis"] = new RunningProc
            {
                Process = proc,
                Pid = proc.Id,
                DesiredRunning = true,
                ExePath = bin.ExePath,
                Port = config.Ports.Redis
            };
        }
    }

    private void StartMailpit(BinaryItem bin, PortablePaths paths, AppConfig config)
    {
        if (!ProcessUtilities.IsPortFree(config.Ports.MailpitHttp))
            throw ProcessUtilities.PortInUseError(config.Ports.MailpitHttp, "Mailpit UI");
        if (!ProcessUtilities.IsPortFree(config.Ports.MailpitSmtp))
            throw ProcessUtilities.PortInUseError(config.Ports.MailpitSmtp, "Mailpit SMTP");

        var logPath = Path.Combine(paths.Logs, "mailpit.log");
        var proc = SpawnWithFileLogs(
            bin.ExePath,
            ["--smtp", $"127.0.0.1:{config.Ports.MailpitSmtp}", "--listen", $"127.0.0.1:{config.Ports.MailpitHttp}"],
            bin.RootDir,
            stdoutLogPath: logPath,
            stderrLogPath: logPath);

        VerifyStayAlive(proc, "Mailpit", logPath, checks: 6);

        lock (_sync)
        {
            _procs["mailpit"] = new RunningProc
            {
                Process = proc,
                Pid = proc.Id,
                DesiredRunning = true,
                ExePath = bin.ExePath,
                Port = config.Ports.MailpitHttp
            };
        }
    }

    private static Process SpawnPhpCgi(string phpCgi, string phpDir, string bindAddr, string iniPath, string logsDir)
    {
        var logPath = Path.Combine(logsDir, "php-cgi.log");
        var psi = new ProcessStartInfo
        {
            FileName = phpCgi,
            WorkingDirectory = phpDir,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        psi.ArgumentList.Add("-b");
        psi.ArgumentList.Add(bindAddr);
        psi.ArgumentList.Add("-c");
        psi.ArgumentList.Add(iniPath);
        psi.Environment["PHP_FCGI_MAX_REQUESTS"] = "0";
        psi.Environment["PHP_FCGI_CHILDREN"] = "0";

        return StartWithLogPump(psi, stdoutLogPath: null, stderrLogPath: logPath);
    }

    private static Process SpawnWithFileLogs(
        string exePath,
        IEnumerable<string> args,
        string workingDir,
        string? stdoutLogPath,
        string? stderrLogPath)
    {
        var psi = new ProcessStartInfo
        {
            FileName = exePath,
            WorkingDirectory = workingDir,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        return StartWithLogPump(psi, stdoutLogPath, stderrLogPath);
    }

    private static Process StartWithLogPump(ProcessStartInfo psi, string? stdoutLogPath, string? stderrLogPath)
    {
        if (stdoutLogPath is not null) Directory.CreateDirectory(Path.GetDirectoryName(stdoutLogPath)!);
        if (stderrLogPath is not null) Directory.CreateDirectory(Path.GetDirectoryName(stderrLogPath)!);

        var proc = Process.Start(psi)
            ?? throw new InvalidOperationException($"Failed to spawn {psi.FileName}");

        static void AppendLine(string? target, string? line)
        {
            if (target is null || line is null) return;
            var fileLock = LogFileLocks.GetOrAdd(Path.GetFullPath(target), static _ => new object());
            lock (fileLock)
            {
                try
                {
                    var payload = Encoding.UTF8.GetBytes(SecretProtector.RedactSecrets(line) + Environment.NewLine);
                    using var fs = new FileStream(target, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
                    fs.Write(payload, 0, payload.Length);
                }
                catch { }
            }
        }

        proc.OutputDataReceived += (_, e) => AppendLine(stdoutLogPath, e.Data);
        proc.ErrorDataReceived += (_, e) => AppendLine(stderrLogPath, e.Data);
        proc.BeginOutputReadLine();
        proc.BeginErrorReadLine();
        return proc;
    }

    private static void VerifyStayAlive(Process proc, string label, string errLogPath, int checks)
    {
        for (var i = 0; i < checks; i++)
        {
            Thread.Sleep(50);
            if (proc.HasExited)
            {
                var exitCode = proc.ExitCode;
                try { proc.Dispose(); } catch { }

                var tail = string.Empty;
                if (File.Exists(errLogPath))
                {
                    try
                    {
                        var logDir = Path.GetDirectoryName(errLogPath) ?? string.Empty;
                        var logName = Path.GetFileName(errLogPath);
                        var payload = LogService.ReadLogTail(logDir, logName, maxLines: 12);
                        var lines = payload.Content
                            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
                            .Select(l => l.Trim())
                            .Where(l => !string.IsNullOrWhiteSpace(l))
                            .TakeLast(3);
                        tail = string.Join(" | ", lines);
                    }
                    catch { }
                }

                var msg = string.IsNullOrEmpty(tail)
                    ? $"{label} exited immediately (exit code {exitCode})."
                    : $"{label} exited immediately (exit code {exitCode}): {tail}";
                throw new InvalidOperationException(msg);
            }
        }
    }

    private static bool TryGracefulStop(string id, RunningProc entry, PortablePaths paths)
    {
        if (entry.ExePath is null) return false;
        var binDir = Path.GetDirectoryName(entry.ExePath);
        if (string.IsNullOrEmpty(binDir)) return false;

        try
        {
            if (id == "mysql")
            {
                var admin = new[] { "mariadb-admin.exe", "mysqladmin.exe" }
                    .Select(n => Path.Combine(binDir, n))
                    .FirstOrDefault(File.Exists);
                if (admin is not null)
                {
                    ProcessUtilities.RunProcess(admin, ["-h", "127.0.0.1", "-u", "root", "-P", entry.Port.ToString(), "--protocol=TCP", "shutdown"], binDir, 3000);
                    return entry.Process?.WaitForExit(2000) ?? false;
                }
            }
            else if (id == "postgres")
            {
                var pgCtl = Path.Combine(binDir, "pg_ctl.exe");
                if (File.Exists(pgCtl))
                {
                    ProcessUtilities.RunProcess(pgCtl, ["-D", PortablePaths.SlashPath(paths.DataPostgres), "-m", "fast", "stop"], binDir, 5000);
                    return entry.Process?.WaitForExit(2000) ?? false;
                }
            }
            else if (id == "redis")
            {
                var cli = new[] { "redis-cli.exe", "valkey-cli.exe" }
                    .Select(n => Path.Combine(binDir, n))
                    .FirstOrDefault(File.Exists);
                if (cli is not null)
                {
                    ProcessUtilities.RunProcess(cli, ["-h", "127.0.0.1", "-p", entry.Port.ToString(), "shutdown"], binDir, 3000);
                    return entry.Process?.WaitForExit(1500) ?? false;
                }
            }
            else if (id == "nginx")
            {
                var confPath = Path.Combine(paths.EtcNginx, "nginx.conf");
                if (File.Exists(confPath))
                {
                    ProcessUtilities.RunProcess(
                        entry.ExePath,
                        ["-p", PortablePaths.SlashPath(binDir), "-c", PortablePaths.SlashPath(confPath), "-s", "stop"],
                        binDir,
                        3000);
                    return entry.Process?.WaitForExit(1000) ?? false;
                }
            }
        }
        catch
        {
            return false;
        }
        return false;
    }

    private static bool IsEntryAlive(RunningProc entry)
    {
        if (entry.Process is not null)
        {
            try { return !entry.Process.HasExited; } catch { return false; }
        }
        return entry.DesiredRunning && ProcessUtilities.IsPidAlive(entry.Pid);
    }

    private static void CleanupPidFile(string pidFile)
    {
        if (!File.Exists(pidFile)) return;
        try
        {
            if (int.TryParse(File.ReadAllText(pidFile).Trim(), out var pid))
            {
                ProcessUtilities.KillProcessTree(pid);
            }
            File.Delete(pidFile);
        }
        catch { }
    }

    public void Dispose()
    {
        lock (_sync)
        {
            foreach (var entry in _procs.Values)
            {
                entry.DesiredRunning = false;
                try { entry.SupervisorCts?.Cancel(); } catch { }
                try { entry.SupervisorCts?.Dispose(); } catch { }
                ProcessUtilities.KillProcessTree(entry.Pid);
                try { entry.Process?.Dispose(); } catch { }
            }
            _procs.Clear();
        }
    }
}
