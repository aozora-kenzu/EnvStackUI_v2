using System.Collections.ObjectModel;
using System.Diagnostics;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using EnvStackUI.Core.Config;
using EnvStackUI.Core.Monitoring;
using EnvStackUI.Core.Packages;
using EnvStackUI.Core.Scanning;
using EnvStackUI.Core.Security;
using EnvStackUI.Core.Services;
using EnvStackUI.Core.Sites;
using EnvStackUI.Core.Updates;

namespace EnvStackUI.App.ViewModels;

/// <summary>
/// ViewModel utama yang mengoordinasikan seluruh state aplikasi, navigasi, log live,
/// toast in-app, serta sinkronisasi antar layanan Core.
/// </summary>
public sealed partial class MainWindowViewModel : ObservableObject, IDisposable
{
    public PortablePaths Paths { get; }
    public LogService LogService { get; }
    public ServiceManager ServiceManager { get; }
    public WildcardDnsManager DnsManager { get; }
    public PackageCatalogService PackageCatalog { get; }
    public PackageInstaller PackageInstaller { get; }
    public MailpitPoller MailpitPoller { get; }
    public GitHubUpdateService UpdateService { get; }

    private WwwWatcher? _wwwWatcher;
    private readonly Timer _logsRefreshTimer;
    private readonly object _stateLock = new();
    private readonly HashSet<string> _busyServices = new(StringComparer.OrdinalIgnoreCase);
    private bool _suppressSelectionHandlers;
    private bool _suppressLogSelectionLoad;
    private int _isRefreshingLogs;
    private int _logLoadVersion;
    private int _shutdownFlag;
    private int _disposedFlag;

    public AppConfig Config { get; private set; }
    public Inventory Inventory { get; private set; }

    // Callback interaksi OS/Window yang di-bind oleh MainWindow
    public Func<string, Task<string?>>? PickDirectoryAsync { get; set; }
    public Func<string, string[], Task<string?>>? PickFileAsync { get; set; }
    public Func<string, Task>? CopyToClipboardAsync { get; set; }
    public Action<MailpitNotification>? ShowMailpitToastAction { get; set; }
    public Action? RequestAppExitAction { get; set; }
    public Action<double>? ApplyFontSizeAction { get; set; }

    // Navigasi & Layout Shell
    [ObservableProperty] private string _currentRoute = "Overview";
    [ObservableProperty] private bool _sidebarCollapsed;
    [ObservableProperty] private bool _bottomLogsOpen;
    [ObservableProperty] private bool _isBusyAll;
    [ObservableProperty] private bool _isRescanning;

    // Ringkasan KPI & Status Bar
    [ObservableProperty] private int _runningServicesCount;
    [ObservableProperty] private int _totalServicesCount;
    [ObservableProperty] private bool _hasAnyRunningService;
    [ObservableProperty] private bool _hasAnyInstalledService;
    [ObservableProperty] private int _sitesCount;
    [ObservableProperty] private int _mailpitUnread;
    [ObservableProperty] private bool _mailpitRunning;
    [ObservableProperty] private string _activePhpSummary = "Not installed";
    [ObservableProperty] private string _activeNodeSummary = "Not installed";
    [ObservableProperty] private string _activeWebServerSummary = "Apache :80 / :443";
    [ObservableProperty] private string _tldDisplay = "*.test";
    [ObservableProperty] private bool _adminerInstalled;

    // Status Hosts / DNS / SSL
    [ObservableProperty] private HostsSyncStatus _hostsStatus = new();
    [ObservableProperty] private SslStatus _sslStatus = new();
    [ObservableProperty] private WildcardDnsStatus _dnsStatus = new();

    // Update banner
    [ObservableProperty] private UpdateCheckResult? _cachedUpdate;
    [ObservableProperty] private bool _updateBannerDismissed;

    // Live Logs (full page + bottom drawer)
    [ObservableProperty] private string _selectedLogName = "envstack.log";
    [ObservableProperty] private bool _showEmptyLogs;
    [ObservableProperty] private string _logFilter = string.Empty;
    [ObservableProperty] private bool _logAutoScroll = true;
    [ObservableProperty] private string _rawLogContent = string.Empty;
    [ObservableProperty] private string _filteredLogContent = string.Empty;
    [ObservableProperty] private int _logTotalLines;

    // Koleksi UI
    public ObservableCollection<ServiceRowViewModel> Services { get; } = [];
    public ObservableCollection<SiteRowViewModel> Sites { get; } = [];
    public ObservableCollection<RuntimeCardViewModel> Runtimes { get; } = [];
    public ObservableCollection<string> ExternalBinRoots { get; } = [];
    public ObservableCollection<LogTabItemViewModel> VisibleLogTabs { get; } = [];
    public ObservableCollection<ToastNotificationItem> Toasts { get; } = [];

    public string AppVersion => PortablePaths.AppVersion;
    public string RootDir => Paths.Root;
    public string ActiveWwwRoot => Paths.ActiveWwwRoot(Config);

    public string BreadcrumbGroup => CurrentRoute switch
    {
        "Overview" or "Services" or "Sites" => "WORKSPACE",
        "Runtimes" or "Packages" => "ENVIRONMENT",
        _ => "SYSTEM"
    };

    public string BreadcrumbCurrent => CurrentRoute switch
    {
        "Overview" => "Overview",
        "Services" => "Core Services",
        "Sites" => "Virtual Hosts & SSL",
        "Runtimes" => "Runtimes & PATH",
        "Packages" => "Package Manager",
        "Logs" => "Live Logs",
        "Settings" => "Settings",
        _ => CurrentRoute
    };

    public bool ShowUpdateBanner => CachedUpdate?.Status == "update_available" && !UpdateBannerDismissed;
    public bool HasUpdateAvailable => CachedUpdate?.Status == "update_available";
    public string UpdateBannerText => CachedUpdate?.LatestVersion is not null
        ? $"EnvStackUI v{CachedUpdate.LatestVersion} is available — click Update to install & restart."
        : string.Empty;

    public bool CanStartAll => !IsBusyAll && HasAnyInstalledService && !HasAnyRunningService;
    public bool CanRestartAll => !IsBusyAll && RunningServicesCount > 0;
    public bool CanStopAll => !IsBusyAll && RunningServicesCount > 0;
    public string ServicesKpiText => $"{RunningServicesCount} / {TotalServicesCount}";
    public string StackBadgeText => $"{ActiveWebServerSummary} · {RunningServicesCount}/{TotalServicesCount} up";

    public MainWindowViewModel()
    {
        Paths = PortablePaths.Resolve();
        Paths.EnsureDirectories();
        GitHubUpdateService.CleanupOldUpdateFiles(Paths);
        ServiceManager.CleanupOrphanPids(Paths);
        try { LocalSslManager.EnsureRootCa(Paths.EtcSsl); } catch { }

        LogService = new LogService();
        ServiceManager = new ServiceManager(LogService);
        PackageCatalog = new PackageCatalogService();
        PackageCatalog.LoadCacheFromDisk(Paths);
        PackageInstaller = new PackageInstaller(PackageCatalog);
        MailpitPoller = new MailpitPoller();
        UpdateService = new GitHubUpdateService();

        Config = ConfigStore.LoadConfig(Paths);
        SidebarCollapsed = Config.SidebarCollapsed;
        try { AdminerManager.SyncAdminerThemeIfInstalled(Paths, Config); } catch { }

        var initialWww = Paths.ActiveWwwRoot(Config);
        var seeded = DefaultSiteSeeder.EnsureDefaultWebsite(initialWww, Config);
        var (inv, scanChanged) = BinaryScanner.ScanInventory(Paths, Config);
        Inventory = inv;
        var selChanged = ServiceManager.EnsureServiceSelectionInitialized(Config, Inventory);
        var rcChanged = SiteScanner.SyncEnvStackRcPinsToConfig(initialWww, Config, Inventory);
        if (seeded || scanChanged || selChanged || rcChanged)
        {
            ConfigStore.SaveConfig(Paths, Config);
        }

        DnsManager = new WildcardDnsManager(Config.Tld);
        if (Config.WildcardDnsEnabled || DnsManager.GetStatus(Config.WildcardDnsEnabled, Config.Tld).NrptInstalled)
        {
            try { DnsManager.Start(Config.Tld); } catch { }
        }

        LogService.AppendAppLog(Paths.Logs, "INFO", $"EnvStackUI v{PortablePaths.AppVersion} initialized at {Paths.Root}");

        InitPackageCategories();
        LoadSettingsDraftFromConfig();

        ServiceManager.ServiceStatusChanged += _ => Dispatcher.UIThread.Post(RefreshAllUiState);
        LogService.LogAppended += _ => Dispatcher.UIThread.Post(() =>
        {
            if (CurrentRoute == "Logs" || BottomLogsOpen)
            {
                RefreshLogsUi();
            }
        });
        PackageInstaller.ProgressChanged += OnPackageProgressChanged;
        UpdateService.ProgressChanged += OnUpdateProgressChanged;

        MailpitPoller.UnreadChanged += (unread, _) => Dispatcher.UIThread.Post(() => MailpitUnread = unread);
        MailpitPoller.NewMessageReceived += notif => Dispatcher.UIThread.Post(() => ShowMailpitToastAction?.Invoke(notif));
        MailpitPoller.Start(() =>
        {
            var running = ServiceManager.GetAllStatuses(Config, Inventory)
                .Any(s => s.Id == "mailpit" && s.State == "running");
            return (running, Config.Ports.MailpitHttp, Config.MailpitNotifications);
        });

        RestartWwwWatcher();
        RefreshAllUiState();
        RefreshLogsUi();

        _logsRefreshTimer = new Timer(_ =>
        {
            if (CurrentRoute == "Logs" || BottomLogsOpen)
            {
                Dispatcher.UIThread.Post(RefreshLogsUi);
            }
        }, null, 2500, 2500);
    }

    public void OnWindowReady()
    {
        ApplyCurrentFontScale();

        if (Config.AutoCheckUpdates)
        {
            _ = CheckUpdatesSilentlyAsync();
        }

        if (Config.StartOnLaunch)
        {
            _ = StartAllServicesAsync();
        }
    }

    public void ApplyCurrentFontScale()
    {
        var size = Config.FontScale switch
        {
            "compact" => 11.5,
            "comfortable" => 13.5,
            _ => 12.5
        };
        ApplyFontSizeAction?.Invoke(size);
    }

    private void RestartWwwWatcher()
    {
        _wwwWatcher?.Dispose();
        var wwwRoot = Paths.ActiveWwwRoot(Config);
        _wwwWatcher = new WwwWatcher(wwwRoot, () =>
        {
            if (Config.AutoVhost)
            {
                try { SyncVhostsInternal(); } catch { }
            }
            Dispatcher.UIThread.Post(RefreshAllUiState);
        });
    }

    private void SyncVhostsInternal()
    {
        var allStatuses = ServiceManager.GetAllStatuses(Config, Inventory);
        var webPorts = ServiceManager.ResolveActiveWebPorts(Config, allStatuses);
        var wwwRoot = Paths.ActiveWwwRoot(Config);
        var sites = SiteScanner.ScanSites(wwwRoot, Config, Inventory, Paths.EtcSsl, Paths.Root, webPorts);
        var apacheFcgi = !WebServerConfigGenerator.ApacheUsesModPhp(Inventory, Config);
        VhostGenerator.GenerateVhostConfigs(Paths, Config, sites, apacheFcgi);
    }

    public void RefreshAllUiState()
    {
        _suppressSelectionHandlers = true;
        try
        {
            var allStatuses = ServiceManager.GetAllStatuses(Config, Inventory);
            var visibleStatuses = ServiceManager.GetVisibleStatuses(Config, Inventory);
            var webPorts = ServiceManager.ResolveActiveWebPorts(Config, allStatuses);
            var wwwRoot = Paths.ActiveWwwRoot(Config);
            var sites = SiteScanner.ScanSites(wwwRoot, Config, Inventory, Paths.EtcSsl, Paths.Root, webPorts);

            HostsStatus = HostsFileManager.CheckSyncStatus(sites, Config.Tld);
            SslStatus = LocalSslManager.GetSslStatus(Paths.EtcSsl);
            DnsStatus = DnsManager.GetStatus(Config.WildcardDnsEnabled, Config.Tld);
            AdminerInstalled = File.Exists(Path.Combine(Paths.UsrAdminer, "index.php"));

            // Perbarui koleksi Services sambil mempertahankan indikator busy untuk service lain yang sedang diproses
            Services.Clear();
            foreach (var st in visibleStatuses)
            {
                var row = new ServiceRowViewModel
                {
                    Id = st.Id,
                    Label = st.Label,
                    State = st.State,
                    Port = st.Port,
                    SecondaryPort = st.SecondaryPort,
                    Pid = st.Pid,
                    Version = st.Version,
                    Source = st.Source,
                    Installed = st.Installed,
                    LastError = st.LastError,
                    IsBusy = _busyServices.Contains(st.Id)
                };

                if (Inventory.Binaries.TryGetValue(st.Id, out var bins))
                {
                    foreach (var b in bins) row.AvailableBinaries.Add(b);
                    Config.ActiveVersions.TryGetValue(st.Id, out var activeId);
                    row.SelectedBinary = bins.FirstOrDefault(b => b.Id.Equals(activeId, StringComparison.OrdinalIgnoreCase)) ?? bins.FirstOrDefault();
                }

                row.PropertyChanged += (_, args) =>
                {
                    if (!_suppressSelectionHandlers && args.PropertyName == nameof(ServiceRowViewModel.SelectedBinary) && row.SelectedBinary is not null)
                    {
                        SelectActiveVersion(row.Id, row.SelectedBinary.Id);
                    }
                };

                Services.Add(row);
            }

            RunningServicesCount = visibleStatuses.Count(s => s.State == "running");
            TotalServicesCount = visibleStatuses.Count;
            HasAnyRunningService = visibleStatuses.Any(s => s.State is "running" or "starting");
            HasAnyInstalledService = visibleStatuses.Any(s => s.Installed);
            MailpitRunning = allStatuses.Any(s => s.Id == "mailpit" && s.State == "running");

            var activeWeb = Config.ActiveWebServer switch
            {
                "nginx" => $"Nginx :{Config.Ports.NginxHttp}/:{Config.Ports.NginxHttps}",
                "none" => "Web Server: None",
                _ => $"Apache :{Config.Ports.ApacheHttp}/:{Config.Ports.ApacheHttps}"
            };
            ActiveWebServerSummary = activeWeb;
            TldDisplay = $"*.{PortablePaths.NormalizeTld(Config.Tld)}";

            var activePhp = BinaryScanner.GetActiveBinary(Inventory, Config, "php");
            var activeNode = BinaryScanner.GetActiveBinary(Inventory, Config, "node");
            ActivePhpSummary = activePhp is not null ? $"PHP {activePhp.Version}" : "PHP: None";
            ActiveNodeSummary = activeNode is not null ? $"Node {activeNode.Version}" : "Node: None";

            // Perbarui koleksi Sites
            var phpBins = Inventory.Binaries.TryGetValue("php", out var pList) ? pList : [];
            var globalPhpLabel = activePhp is not null ? $"Global ({activePhp.Version})" : "Global Default";

            Sites.Clear();
            foreach (var s in sites)
            {
                var preferredUrl = s.HasSsl && Config.AutoSsl ? s.HttpsUrl : s.HttpUrl;
                var suggestedDb = new string(s.Name.ToLowerInvariant().Select(c => char.IsAsciiLetterOrDigit(c) || c == '_' ? c : '_').ToArray()).TrimStart('0', '1', '2', '3', '4', '5', '6', '7', '8', '9');
                if (string.IsNullOrEmpty(suggestedDb)) suggestedDb = "app";

                var row = new SiteRowViewModel
                {
                    Name = s.Name,
                    Domain = s.Domain,
                    FolderPath = s.Path,
                    DocRoot = s.DocRoot,
                    Framework = s.Framework,
                    HasSsl = s.HasSsl,
                    IsLinked = s.IsLinked,
                    HttpUrl = s.HttpUrl,
                    HttpsUrl = s.HttpsUrl,
                    PreferredUrl = preferredUrl,
                    PhpCgiPort = s.PhpCgiPort,
                    PinnedPhpVersionId = s.PhpVersionId,
                    PinnedPhpLabel = s.PhpVersionLabel,
                    SuggestedDbName = suggestedDb
                };

                var globalOpt = new PhpPinOption { VersionId = null, Label = globalPhpLabel };
                row.PhpOptions.Add(globalOpt);
                foreach (var pb in phpBins)
                {
                    row.PhpOptions.Add(new PhpPinOption
                    {
                        VersionId = pb.Id,
                        Label = string.IsNullOrWhiteSpace(pb.Variant) ? $"PHP {pb.Version}" : $"PHP {pb.Version} ({pb.Variant})"
                    });
                }

                row.SelectedPhpOption = s.PhpVersionId is not null
                    ? row.PhpOptions.FirstOrDefault(o => string.Equals(o.VersionId, s.PhpVersionId, StringComparison.OrdinalIgnoreCase)) ?? globalOpt
                    : globalOpt;

                row.PropertyChanged += (_, args) =>
                {
                    if (!_suppressSelectionHandlers && args.PropertyName == nameof(SiteRowViewModel.SelectedPhpOption))
                    {
                        _ = SetSitePhpVersionAsync(row.Domain, row.SelectedPhpOption?.VersionId);
                    }
                };

                Sites.Add(row);
            }
            SitesCount = Sites.Count;

            // Perbarui Runtimes
            var managedPathSet = Config.UserPathEntries
                .Select(EnvStackUI.Core.Runtime.TerminalLauncher.NormPathKey)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            Runtimes.Clear();
            (string Kind, string Label)[] runtimeDefs =
            [
                ("php", "PHP CLI"),
                ("node", "Node.js / npm"),
                ("composer", "Composer"),
                ("git", "Git"),
                ("python", "Python"),
                ("go", "Go")
            ];
            foreach (var (kind, label) in runtimeDefs)
            {
                var card = new RuntimeCardViewModel { Kind = kind, Label = label };
                if (Inventory.Binaries.TryGetValue(kind, out var bins))
                {
                    foreach (var b in bins) card.AvailableBinaries.Add(b);
                    Config.ActiveVersions.TryGetValue(kind, out var activeId);
                    card.SelectedBinary = bins.FirstOrDefault(b => b.Id.Equals(activeId, StringComparison.OrdinalIgnoreCase)) ?? bins.FirstOrDefault();
                }

                if (card.SelectedBinary is not null)
                {
                    card.InUserPath = EnvStackUI.Core.Runtime.TerminalLauncher
                        .BinDirsForItem(card.SelectedBinary, kind)
                        .Any(d => managedPathSet.Contains(EnvStackUI.Core.Runtime.TerminalLauncher.NormPathKey(d)));
                }

                card.PropertyChanged += (_, args) =>
                {
                    if (!_suppressSelectionHandlers && args.PropertyName == nameof(RuntimeCardViewModel.SelectedBinary) && card.SelectedBinary is not null)
                    {
                        SelectActiveVersion(card.Kind, card.SelectedBinary.Id);
                    }
                };

                Runtimes.Add(card);
            }

            ExternalBinRoots.Clear();
            foreach (var r in Config.ExternalBinRoots) ExternalBinRoots.Add(r);

            RefreshPackageCategoryCounts();
            RefreshPackageInstalledFlags();
            NotifyComputedShellProperties();
        }
        finally
        {
            _suppressSelectionHandlers = false;
        }
    }

    private void NotifyComputedShellProperties()
    {
        OnPropertyChanged(nameof(ActiveWwwRoot));
        OnPropertyChanged(nameof(CanStartAll));
        OnPropertyChanged(nameof(CanRestartAll));
        OnPropertyChanged(nameof(CanStopAll));
        OnPropertyChanged(nameof(ServicesKpiText));
        OnPropertyChanged(nameof(StackBadgeText));
        OnPropertyChanged(nameof(ShowUpdateBanner));
        OnPropertyChanged(nameof(HasUpdateAvailable));
        OnPropertyChanged(nameof(UpdateBannerText));
        OnPropertyChanged(nameof(UserPathCountLabel));
        OnPropertyChanged(nameof(HasManagedUserPath));
        OnPropertyChanged(nameof(HostsStripText));
        OnPropertyChanged(nameof(WildcardHealthy));
        OnPropertyChanged(nameof(WildcardMismatch));
        OnPropertyChanged(nameof(IsLocalhostTld));
        OnPropertyChanged(nameof(ShowHostsSyncButton));
        OnPropertyChanged(nameof(CaStripText));
        OnPropertyChanged(nameof(TrustCaButtonText));
    }

    partial void OnCurrentRouteChanged(string value)
    {
        OnPropertyChanged(nameof(BreadcrumbGroup));
        OnPropertyChanged(nameof(BreadcrumbCurrent));
        if (value == "Logs") RefreshLogsUi();
        if (value == "Packages") _ = EnsureSelectedPackageCategoryLoadedAsync();
        if (value == "Settings") LoadSettingsDraftFromConfig();
    }

    partial void OnIsBusyAllChanged(bool value) => NotifyComputedShellProperties();
    partial void OnCachedUpdateChanged(UpdateCheckResult? value) => NotifyComputedShellProperties();
    partial void OnUpdateBannerDismissedChanged(bool value) => NotifyComputedShellProperties();
    partial void OnShowEmptyLogsChanged(bool value) => RefreshLogsUi();
    partial void OnLogFilterChanged(string value) => ApplyLogFilter();
    partial void OnSelectedLogNameChanged(string value)
    {
        if (!_suppressLogSelectionLoad) LoadSelectedLogTail();
    }

    [RelayCommand]
    private void Navigate(string route)
    {
        if (!string.IsNullOrWhiteSpace(route))
        {
            CurrentRoute = route;
        }
    }

    [RelayCommand]
    private void ToggleSidebar()
    {
        SidebarCollapsed = !SidebarCollapsed;
        Config.SidebarCollapsed = SidebarCollapsed;
        ConfigStore.SaveConfig(Paths, Config);
    }

    [RelayCommand]
    private void ToggleBottomLogs()
    {
        BottomLogsOpen = !BottomLogsOpen;
        if (BottomLogsOpen) RefreshLogsUi();
    }

    [RelayCommand]
    private void DismissUpdateBanner() => UpdateBannerDismissed = true;

    public void ShowToast(string message, string kind = "ok")
    {
        Dispatcher.UIThread.Post(() =>
        {
            var item = new ToastNotificationItem { Message = message, Kind = kind };
            Toasts.Add(item);
            while (Toasts.Count > 4) Toasts.RemoveAt(0);

            _ = Task.Run(async () =>
            {
                await Task.Delay(3800);
                Dispatcher.UIThread.Post(() => Toasts.Remove(item));
            });
        });
    }

    [RelayCommand]
    private void DismissToast(ToastNotificationItem? item)
    {
        if (item is not null) Toasts.Remove(item);
    }

    [RelayCommand]
    private async Task RescanAllAsync()
    {
        if (IsRescanning) return;
        IsRescanning = true;
        try
        {
            var (inv, changed) = await Task.Run(() =>
            {
                var res = BinaryScanner.ScanInventory(Paths, Config);
                var sel = ServiceManager.EnsureServiceSelectionInitialized(Config, res.Inventory);
                if (res.ConfigChanged || sel) ConfigStore.SaveConfig(Paths, Config);
                return (res.Inventory, res.ConfigChanged || sel);
            });
            Inventory = inv;
            RefreshAllUiState();
            var totalBins = Inventory.Binaries.Values.Sum(l => l.Count);
            ShowToast($"Rescan complete: {totalBins} binaries, {SitesCount} sites.", "ok");
        }
        finally
        {
            IsRescanning = false;
        }
    }

    [RelayCommand]
    private void OpenWwwFolder() => OpenInExplorer(Paths.ActiveWwwRoot(Config));

    [RelayCommand]
    private void OpenLogsFolder() => OpenInExplorer(Paths.Logs);

    [RelayCommand]
    private void OpenBinFolder() => OpenInExplorer(Paths.Bin);

    [RelayCommand]
    private void OpenMailpitUi() => OpenExternalUrl($"http://127.0.0.1:{Config.Ports.MailpitHttp}");

    [RelayCommand]
    private void OpenFolder(string? path)
    {
        if (!string.IsNullOrWhiteSpace(path)) OpenInExplorer(path);
    }

    [RelayCommand]
    private void OpenUrl(string? url)
    {
        if (!string.IsNullOrWhiteSpace(url)) OpenExternalUrl(url);
    }

    public void OpenInExplorer(string path)
    {
        try
        {
            if (!Directory.Exists(path) && !File.Exists(path))
            {
                ShowToast($"Path does not exist: {path}", "err");
                return;
            }
            using var _ = Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            ShowToast(ex.Message, "err");
        }
    }

    public void OpenExternalUrl(string url)
    {
        try
        {
            using var _ = Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            ShowToast($"Failed to open URL: {ex.Message}", "err");
        }
    }

    // ==================== LIVE LOGS ====================
    public void RefreshLogsUi()
    {
        _ = RefreshLogsUiAsync();
    }

    private async Task RefreshLogsUiAsync()
    {
        if (Interlocked.CompareExchange(ref _isRefreshingLogs, 1, 0) != 0) return;
        try
        {
            var logsDir = Paths.Logs;
            var showEmpty = ShowEmptyLogs;
            var currentSelected = SelectedLogName;
            var allLogs = await Task.Run(() => LogService.ListLogs(logsDir));
            var visible = showEmpty
                ? allLogs
                : allLogs.Where(l => l.Exists && l.SizeBytes > 0).ToList();

            var targetSelected = currentSelected;
            if (visible.Count == 0)
            {
                targetSelected = string.Empty;
            }
            else if (!visible.Any(l => l.Name.Equals(targetSelected, StringComparison.OrdinalIgnoreCase)))
            {
                targetSelected = visible[0].Name;
            }

            LogTailPayload? tail = string.IsNullOrWhiteSpace(targetSelected)
                ? null
                : await Task.Run(() => LogService.ReadLogTail(logsDir, targetSelected, 400));

            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                VisibleLogTabs.Clear();
                foreach (var l in visible)
                {
                    VisibleLogTabs.Add(new LogTabItemViewModel
                    {
                        Name = l.Name,
                        SizeBytes = l.SizeBytes,
                        Exists = l.Exists,
                        IsSelected = l.Name.Equals(targetSelected, StringComparison.OrdinalIgnoreCase)
                    });
                }

                if (!string.Equals(SelectedLogName, targetSelected, StringComparison.OrdinalIgnoreCase))
                {
                    _suppressLogSelectionLoad = true;
                    try { SelectedLogName = targetSelected; }
                    finally { _suppressLogSelectionLoad = false; }
                }

                if (tail is null)
                {
                    RawLogContent = string.Empty;
                    FilteredLogContent = string.Empty;
                    LogTotalLines = 0;
                    return;
                }

                RawLogContent = tail.Content;
                LogTotalLines = tail.TotalLines;
                ApplyLogFilter();
            });
        }
        catch
        {
            // Abaikan error I/O pembacaan log sementara
        }
        finally
        {
            Interlocked.Exchange(ref _isRefreshingLogs, 0);
        }
    }

    private void LoadSelectedLogTail()
    {
        var name = SelectedLogName;
        if (string.IsNullOrWhiteSpace(name))
        {
            RawLogContent = string.Empty;
            FilteredLogContent = string.Empty;
            LogTotalLines = 0;
            return;
        }

        var loadVer = Interlocked.Increment(ref _logLoadVersion);
        var logsDir = Paths.Logs;
        _ = Task.Run(() => LogService.ReadLogTail(logsDir, name, 400)).ContinueWith(t =>
        {
            if (!t.IsCompletedSuccessfully || loadVer != Volatile.Read(ref _logLoadVersion)) return;
            var tail = t.Result;
            Dispatcher.UIThread.Post(() =>
            {
                if (loadVer != Volatile.Read(ref _logLoadVersion)) return;
                RawLogContent = tail.Content;
                LogTotalLines = tail.TotalLines;
                ApplyLogFilter();
            });
        }, TaskScheduler.Default);
    }

    private void ApplyLogFilter()
    {
        if (string.IsNullOrEmpty(RawLogContent))
        {
            FilteredLogContent = string.Empty;
            return;
        }

        var q = LogFilter.Trim();
        if (string.IsNullOrEmpty(q))
        {
            FilteredLogContent = RawLogContent;
            return;
        }

        var matched = RawLogContent
            .Split('\n')
            .Where(l => l.Contains(q, StringComparison.OrdinalIgnoreCase));
        FilteredLogContent = string.Join("\n", matched);
    }

    [RelayCommand]
    private void SelectLogTab(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return;
        SelectedLogName = name;
        foreach (var tab in VisibleLogTabs)
            tab.IsSelected = tab.Name.Equals(name, StringComparison.OrdinalIgnoreCase);
    }

    [RelayCommand]
    private async Task RefreshLogsManualAsync()
    {
        await RefreshLogsUiAsync();
        if (!string.IsNullOrEmpty(SelectedLogName))
        {
            ShowToast($"Refreshed {SelectedLogName} ({LogTotalLines} lines).", "info");
        }
    }

    [RelayCommand]
    private void ClearSelectedLog()
    {
        if (string.IsNullOrWhiteSpace(SelectedLogName)) return;
        try
        {
            var name = SelectedLogName;
            LogService.ClearLog(Paths.Logs, name);
            RefreshLogsUi();
            ShowToast($"Cleared {name}.", "info");
        }
        catch (Exception ex)
        {
            ShowToast(ex.Message, "err");
        }
    }

    public void ShutdownAllServices()
    {
        if (Interlocked.Exchange(ref _shutdownFlag, 1) != 0) return;
        try { DnsManager.Stop(); } catch { }
        try { ServiceManager.StopAll(Paths, Config); } catch { }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposedFlag, 1) != 0) return;
        _logsRefreshTimer.Dispose();
        _wwwWatcher?.Dispose();
        MailpitPoller.Dispose();
        DnsManager.Dispose();
        ServiceManager.Dispose();
    }
}
