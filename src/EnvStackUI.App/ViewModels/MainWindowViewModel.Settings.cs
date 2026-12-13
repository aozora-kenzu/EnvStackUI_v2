using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Text.Json;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using EnvStackUI.Core.Config;
using EnvStackUI.Core.Packages;
using EnvStackUI.Core.Scanning;
using EnvStackUI.Core.Services;
using EnvStackUI.Core.Updates;

namespace EnvStackUI.App.ViewModels;

public sealed partial class MainWindowViewModel
{
    // ==================== SETTINGS DRAFT ====================
    [ObservableProperty] private string _draftFontScale = "default";
    [ObservableProperty] private string _draftWwwRoot = string.Empty;
    [ObservableProperty] private string _draftTld = "test";
    [ObservableProperty] private bool _draftAutoVhost = true;
    [ObservableProperty] private bool _draftAutoSsl = true;
    [ObservableProperty] private bool _draftMinimizeToTray = true;
    [ObservableProperty] private bool _draftStartOnLaunch;
    [ObservableProperty] private bool _draftMailpitNotifications = true;
    [ObservableProperty] private string _draftWebHttpPort = "80";
    [ObservableProperty] private string _draftWebHttpsPort = "443";
    [ObservableProperty] private string _draftPhpCgiPort = "9000";
    [ObservableProperty] private string _draftMysqlPort = "3306";
    [ObservableProperty] private string _draftPostgresPort = "5432";
    [ObservableProperty] private string _draftRedisPort = "6379";
    [ObservableProperty] private string _draftMailpitHttpPort = "8025";
    [ObservableProperty] private string _draftMailpitSmtpPort = "1025";
    [ObservableProperty] private string _draftTerminalProfile = "wt";
    [ObservableProperty] private string _draftDbClientPath = string.Empty;
    [ObservableProperty] private string _draftGitHubRepo = PortablePaths.DefaultGitHubRepo;
    [ObservableProperty] private bool _draftAutoCheckUpdates = true;

    public string[] FontScaleOptions => ["compact", "default", "comfortable"];
    public string[] TerminalProfileOptions => ["wt", "powershell", "gitbash", "cmd"];

    public string McpConfigSnippet => JsonSerializer.Serialize(new
    {
        mcpServers = new
        {
            envstack = new
            {
                command = Path.Combine(Paths.Root, "EnvStackUI.exe"),
                args = new[] { "mcp" }
            }
        }
    }, ConfigStore.JsonOptions);

    // ==================== COMMAND PALETTE (Ctrl+K) ====================
    [ObservableProperty] private bool _isPaletteOpen;
    [ObservableProperty] private string _paletteQuery = string.Empty;
    [ObservableProperty] private PaletteCommandItem? _selectedPaletteItem;
    private List<PaletteCommandItem> _allPaletteItems = [];
    public ObservableCollection<PaletteCommandItem> FilteredPaletteItems { get; } = [];

    partial void OnPaletteQueryChanged(string value) => FilterPaletteItems();

    // ==================== CUSTOM CONFIRM MODAL (ZERO OS MESSAGEBOX) ====================
    [ObservableProperty] private bool _isConfirmModalOpen;
    [ObservableProperty] private string _confirmTitle = string.Empty;
    [ObservableProperty] private string _confirmMessage = string.Empty;
    [ObservableProperty] private string _confirmActionText = "Confirm";
    [ObservableProperty] private bool _confirmIsDanger;
    private Func<Task>? _confirmCallback;

    // ==================== ABOUT & SELF-UPDATER MODAL ====================
    [ObservableProperty] private bool _isAboutModalOpen;
    [ObservableProperty] private bool _isCheckingUpdate;
    [ObservableProperty] private bool _isDownloadingUpdate;
    [ObservableProperty] private string _updateStatusLine = "Not checked yet";
    [ObservableProperty] private double _updateProgressPercent;
    [ObservableProperty] private string _updateProgressDetail = string.Empty;
    [ObservableProperty] private string? _updateError;

    public bool CanInstallUpdate => !IsDownloadingUpdate
                                    && CachedUpdate?.Status == "update_available"
                                    && !string.IsNullOrWhiteSpace(CachedUpdate.AssetUrl)
                                    && !string.IsNullOrWhiteSpace(CachedUpdate.AssetName);

    // ==================== SETTINGS COMMANDS ====================
    public void LoadSettingsDraftFromConfig()
    {
        DraftFontScale = PortablePaths.NormalizeFontScale(Config.FontScale);
        DraftWwwRoot = Config.WwwRoot ?? string.Empty;
        DraftTld = Config.Tld;
        DraftAutoVhost = Config.AutoVhost;
        DraftAutoSsl = Config.AutoSsl;
        DraftMinimizeToTray = Config.MinimizeToTray;
        DraftStartOnLaunch = Config.StartOnLaunch;
        DraftMailpitNotifications = Config.MailpitNotifications;

        var activeWeb = Config.ActiveWebServer;
        DraftWebHttpPort = (activeWeb == "nginx" ? Config.Ports.NginxHttp : Config.Ports.ApacheHttp).ToString();
        DraftWebHttpsPort = (activeWeb == "nginx" ? Config.Ports.NginxHttps : Config.Ports.ApacheHttps).ToString();
        DraftPhpCgiPort = Config.Ports.PhpCgi.ToString();
        DraftMysqlPort = Config.Ports.Mysql.ToString();
        DraftPostgresPort = Config.Ports.Postgres.ToString();
        DraftRedisPort = Config.Ports.Redis.ToString();
        DraftMailpitHttpPort = Config.Ports.MailpitHttp.ToString();
        DraftMailpitSmtpPort = Config.Ports.MailpitSmtp.ToString();

        DraftTerminalProfile = Config.TerminalProfile;
        DraftDbClientPath = Config.DbClientPath ?? string.Empty;
        DraftGitHubRepo = Config.GitHubRepo;
        DraftAutoCheckUpdates = Config.AutoCheckUpdates;
        OnPropertyChanged(nameof(McpConfigSnippet));
    }

    [RelayCommand]
    private async Task BrowseWwwRootAsync()
    {
        if (PickDirectoryAsync is null) return;
        var dir = await PickDirectoryAsync("Select Document Root (www)");
        if (!string.IsNullOrWhiteSpace(dir)) DraftWwwRoot = dir;
    }

    [RelayCommand]
    private void ResetWwwRoot() => DraftWwwRoot = string.Empty;

    [RelayCommand]
    private async Task BrowseDbClientAsync()
    {
        if (PickFileAsync is null) return;
        var exe = await PickFileAsync("Select External DB Client", ["exe", "bat", "cmd"]);
        if (!string.IsNullOrWhiteSpace(exe)) DraftDbClientPath = exe;
    }

    [RelayCommand]
    private async Task SaveSettingsAsync()
    {
        var oldWww = Paths.ActiveWwwRoot(Config);
        var oldTld = Config.Tld;
        var oldAutoVhost = Config.AutoVhost;
        var oldAutoSsl = Config.AutoSsl;
        var oldApacheHttp = Config.Ports.ApacheHttp;
        var oldApacheHttps = Config.Ports.ApacheHttps;
        var oldNginxHttp = Config.Ports.NginxHttp;
        var oldNginxHttps = Config.Ports.NginxHttps;
        var oldPhpCgi = Config.Ports.PhpCgi;

        Config.FontScale = PortablePaths.NormalizeFontScale(DraftFontScale);
        Config.WwwRoot = string.IsNullOrWhiteSpace(DraftWwwRoot) ? null : DraftWwwRoot.Trim();
        Config.Tld = PortablePaths.NormalizeTld(DraftTld);
        Config.AutoVhost = DraftAutoVhost;
        Config.AutoSsl = DraftAutoSsl;
        Config.MinimizeToTray = DraftMinimizeToTray;
        Config.StartOnLaunch = DraftStartOnLaunch;
        Config.MailpitNotifications = DraftMailpitNotifications;

        if (TryParsePort(DraftWebHttpPort, out var webHttp))
        {
            Config.Ports.ApacheHttp = webHttp;
            Config.Ports.NginxHttp = webHttp;
        }
        if (TryParsePort(DraftWebHttpsPort, out var webHttps))
        {
            Config.Ports.ApacheHttps = webHttps;
            Config.Ports.NginxHttps = webHttps;
        }
        if (TryParsePort(DraftPhpCgiPort, out var phpPort)) Config.Ports.PhpCgi = phpPort;
        if (TryParsePort(DraftMysqlPort, out var mysqlPort)) Config.Ports.Mysql = mysqlPort;
        if (TryParsePort(DraftPostgresPort, out var pgPort)) Config.Ports.Postgres = pgPort;
        if (TryParsePort(DraftRedisPort, out var redisPort)) Config.Ports.Redis = redisPort;
        if (TryParsePort(DraftMailpitHttpPort, out var mpHttp)) Config.Ports.MailpitHttp = mpHttp;
        if (TryParsePort(DraftMailpitSmtpPort, out var mpSmtp)) Config.Ports.MailpitSmtp = mpSmtp;

        Config.TerminalProfile = string.IsNullOrWhiteSpace(DraftTerminalProfile) ? "wt" : DraftTerminalProfile;
        Config.DbClientPath = string.IsNullOrWhiteSpace(DraftDbClientPath) ? null : DraftDbClientPath.Trim();
        Config.GitHubRepo = string.IsNullOrWhiteSpace(DraftGitHubRepo) ? PortablePaths.DefaultGitHubRepo : DraftGitHubRepo.Trim();
        Config.AutoCheckUpdates = DraftAutoCheckUpdates;

        var (inv, _) = BinaryScanner.ScanInventory(Paths, Config);
        Inventory = inv;
        ServiceManager.EnsureServiceSelectionInitialized(Config, Inventory);
        ConfigStore.SaveConfig(Paths, Config);

        DnsManager.SetTld(Config.Tld);
        try { AdminerManager.SyncAdminerThemeIfInstalled(Paths, Config); } catch { }
        ApplyCurrentFontScale();

        var wwwChanged = !string.Equals(oldWww, Paths.ActiveWwwRoot(Config), StringComparison.OrdinalIgnoreCase);
        if (wwwChanged)
        {
            RestartWwwWatcher();
        }

        var vhostInputsChanged = wwwChanged
            || !string.Equals(oldTld, Config.Tld, StringComparison.OrdinalIgnoreCase)
            || oldAutoVhost != Config.AutoVhost
            || oldAutoSsl != Config.AutoSsl
            || oldApacheHttp != Config.Ports.ApacheHttp
            || oldApacheHttps != Config.Ports.ApacheHttps
            || oldNginxHttp != Config.Ports.NginxHttp
            || oldNginxHttps != Config.Ports.NginxHttps
            || oldPhpCgi != Config.Ports.PhpCgi;

        if (vhostInputsChanged)
        {
            try { await Task.Run(SyncVhostsInternal); } catch { }
        }

        RefreshAllUiState();
        ShowToast("Settings saved.", "ok");
    }

    private static bool TryParsePort(string raw, out int port)
        => int.TryParse(raw.Trim(), out port) && port >= 1 && port <= 65535;

    [RelayCommand]
    private async Task CopyMcpSnippetAsync()
    {
        if (CopyToClipboardAsync is null) return;
        await CopyToClipboardAsync(McpConfigSnippet);
        ShowToast("MCP server JSON copied to clipboard.", "info");
    }

    // ==================== COMMAND PALETTE ====================
    [RelayCommand]
    public void OpenCommandPalette()
    {
        _allPaletteItems =
        [
            new PaletteCommandItem { Id = "nav-overview", Category = "Navigation", Label = "Go to Overview", IconName = "dashboard", Execute = () => CurrentRoute = "Overview" },
            new PaletteCommandItem { Id = "nav-services", Category = "Navigation", Label = "Go to Core Services", IconName = "server", Execute = () => CurrentRoute = "Services" },
            new PaletteCommandItem { Id = "nav-sites", Category = "Navigation", Label = "Go to Virtual Hosts & SSL", IconName = "globe", Execute = () => CurrentRoute = "Sites" },
            new PaletteCommandItem { Id = "nav-runtimes", Category = "Navigation", Label = "Go to Runtimes & PATH", IconName = "cpu", Execute = () => CurrentRoute = "Runtimes" },
            new PaletteCommandItem { Id = "nav-packages", Category = "Navigation", Label = "Go to Package Manager", IconName = "package", Execute = () => CurrentRoute = "Packages" },
            new PaletteCommandItem { Id = "nav-logs", Category = "Navigation", Label = "Go to Live Logs", IconName = "logs", Execute = () => CurrentRoute = "Logs" },
            new PaletteCommandItem { Id = "nav-settings", Category = "Navigation", Label = "Go to Settings", IconName = "settings", Execute = () => CurrentRoute = "Settings" },
            new PaletteCommandItem { Id = "act-start-all", Category = "Services", Label = "Start All Services", IconName = "play", Execute = () => _ = StartAllServicesAsync() },
            new PaletteCommandItem { Id = "act-restart-all", Category = "Services", Label = "Restart All Services", IconName = "restart", Execute = () => _ = RestartAllServicesAsync() },
            new PaletteCommandItem { Id = "act-stop-all", Category = "Services", Label = "Stop All Services", IconName = "stop", Execute = () => _ = StopAllServicesAsync() },
            new PaletteCommandItem { Id = "act-stack", Category = "Services", Label = "Choose Active Services Stack", IconName = "layers", Execute = OpenStackModal },
            new PaletteCommandItem { Id = "act-phpext", Category = "Services", Label = "Manage PHP Extensions & Xdebug", IconName = "puzzle", Execute = OpenPhpExtensionsModal },
            new PaletteCommandItem { Id = "act-terminal", Category = "Tools", Label = "Open Portable Terminal", IconName = "terminal", Execute = () => OpenTerminal() },
            new PaletteCommandItem { Id = "act-adminer", Category = "Tools", Label = "Open Adminer Database UI", IconName = "database", Execute = () => _ = OpenAdminerAsync() },
            new PaletteCommandItem { Id = "act-mailpit", Category = "Tools", Label = "Open Mailpit Web UI", IconName = "mail", Execute = OpenMailpitUi },
            new PaletteCommandItem { Id = "act-hosts", Category = "Sites", Label = "Sync Windows hosts File", IconName = "globe", Execute = () => _ = SyncHostsAsync() },
            new PaletteCommandItem { Id = "act-ca", Category = "Sites", Label = "Trust Local Dev Root CA", IconName = "shield-check", Execute = () => _ = TrustRootCaAsync() },
            new PaletteCommandItem { Id = "act-rescan", Category = "System", Label = "Rescan Binaries & Sites", IconName = "refresh", Execute = () => _ = RescanAllAsync() },
            new PaletteCommandItem { Id = "act-drawer", Category = "System", Label = "Toggle Bottom Live Logs Drawer (Ctrl+J)", IconName = "logs", Execute = ToggleBottomLogs },
            new PaletteCommandItem { Id = "act-about", Category = "System", Label = "About EnvStackUI & Check Updates", IconName = "info", Execute = OpenAboutModal }
        ];

        foreach (var site in Sites)
        {
            var url = site.PreferredUrl;
            _allPaletteItems.Add(new PaletteCommandItem
            {
                Id = $"site-{site.Domain}",
                Category = "Sites",
                Label = site.Domain,
                Hint = site.Framework,
                IconName = "globe",
                Execute = () => OpenExternalUrl(url)
            });
        }

        PaletteQuery = string.Empty;
        FilterPaletteItems();
        IsPaletteOpen = true;
    }

    private void FilterPaletteItems()
    {
        var q = PaletteQuery.Trim();
        FilteredPaletteItems.Clear();
        foreach (var cmd in _allPaletteItems)
        {
            if (string.IsNullOrEmpty(q) ||
                cmd.Label.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                cmd.Category.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                (cmd.Hint?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false))
            {
                FilteredPaletteItems.Add(cmd);
            }
        }
        SelectedPaletteItem = FilteredPaletteItems.FirstOrDefault();
    }

    [RelayCommand]
    private void CloseCommandPalette() => IsPaletteOpen = false;

    [RelayCommand]
    private void RunPaletteCommand(PaletteCommandItem? item)
    {
        var target = item ?? SelectedPaletteItem;
        if (target is null) return;
        IsPaletteOpen = false;
        target.Execute();
    }

    // ==================== CONFIRM MODAL ====================
    public void OpenConfirmModal(string title, string message, string actionText, bool isDanger, Func<Task> onConfirm)
    {
        ConfirmTitle = title;
        ConfirmMessage = message;
        ConfirmActionText = actionText;
        ConfirmIsDanger = isDanger;
        _confirmCallback = onConfirm;
        IsConfirmModalOpen = true;
    }

    [RelayCommand]
    private void CancelConfirmModal()
    {
        IsConfirmModalOpen = false;
        _confirmCallback = null;
    }

    [RelayCommand]
    private async Task AcceptConfirmModalAsync()
    {
        var cb = _confirmCallback;
        IsConfirmModalOpen = false;
        _confirmCallback = null;
        if (cb is not null) await cb();
    }

    // ==================== ABOUT & SELF-UPDATER ====================
    [RelayCommand]
    public void OpenAboutModal()
    {
        UpdateError = null;
        UpdateProgressDetail = string.Empty;
        IsAboutModalOpen = true;
        if (CachedUpdate is not null) RefreshUpdateStatusLine(CachedUpdate);
        if (Config.AutoCheckUpdates && !IsCheckingUpdate)
        {
            _ = CheckForUpdatesAsync();
        }
    }

    [RelayCommand]
    private void CloseAboutModal() => IsAboutModalOpen = false;

    private async Task CheckUpdatesSilentlyAsync()
    {
        var res = await UpdateService.CheckForUpdatesAsync(Config.GitHubRepo);
        Dispatcher.UIThread.Post(() =>
        {
            CachedUpdate = res;
            RefreshUpdateStatusLine(res);
            OnPropertyChanged(nameof(CanInstallUpdate));
        });
    }

    [RelayCommand]
    private async Task CheckForUpdatesAsync()
    {
        if (IsCheckingUpdate) return;
        IsCheckingUpdate = true;
        UpdateStatusLine = "Checking GitHub Releases...";
        UpdateError = null;
        try
        {
            var res = await UpdateService.CheckForUpdatesAsync(Config.GitHubRepo);
            CachedUpdate = res;
            RefreshUpdateStatusLine(res);
            OnPropertyChanged(nameof(CanInstallUpdate));
        }
        finally
        {
            IsCheckingUpdate = false;
        }
    }

    private void RefreshUpdateStatusLine(UpdateCheckResult res)
    {
        var ts = DateTime.Now.ToString("HH:mm:ss");
        UpdateStatusLine = res.Status switch
        {
            "up_to_date" => $"Up to date (v{res.CurrentVersion}) · checked {ts}",
            "update_available" => $"Update available: v{res.LatestVersion} · checked {ts}",
            "no_releases" => $"No releases published yet · checked {ts}",
            _ => $"Update check error: {res.Error ?? "Unknown"} · {ts}"
        };
    }

    private void OnUpdateProgressChanged(UpdateProgress p)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (p.Stage == "verifying")
            {
                UpdateProgressPercent = 100;
                UpdateProgressDetail = "Verifying SHA-256 checksum & PE header...";
            }
            else if (p.Stage == "installing")
            {
                UpdateProgressPercent = 100;
                UpdateProgressDetail = "Swapping executable & restarting...";
            }
            else
            {
                UpdateProgressPercent = p.Total is > 0 ? Math.Min(100, p.Downloaded * 100.0 / p.Total.Value) : 0;
                var dl = PackageCatalogService.FormatBytes(p.Downloaded);
                var tot = p.Total.HasValue ? $" / {PackageCatalogService.FormatBytes(p.Total.Value)}" : string.Empty;
                var spd = p.SpeedBps > 0 ? $" · {PackageCatalogService.FormatBytes(p.SpeedBps)}/s" : string.Empty;
                UpdateProgressDetail = $"Downloading {dl}{tot}{spd}";
            }
        });
    }

    [RelayCommand]
    private async Task InstallAndRestartUpdateAsync()
    {
        if (!CanInstallUpdate || CachedUpdate?.AssetUrl is null || CachedUpdate.AssetName is null) return;

#if DEBUG
        UpdateError = "Self-update is only available in portable Release builds.";
        return;
#else
        IsDownloadingUpdate = true;
        UpdateError = null;
        OnPropertyChanged(nameof(CanInstallUpdate));

        try
        {
            var stagedExe = await UpdateService.DownloadAndStageUpdateAsync(
                Paths, CachedUpdate.AssetUrl, CachedUpdate.AssetName, CachedUpdate.ChecksumUrl);

            OnUpdateProgressChanged(new UpdateProgress { Stage = "installing", Downloaded = 100, Total = 100 });

            await Task.Run(ShutdownAllServices);

            var currentExe = Environment.ProcessPath
                ?? throw new InvalidOperationException("Failed to determine current executable path.");
            var oldExe = GitHubUpdateService.SwapExecutableFiles(currentExe, stagedExe);

            try
            {
                var psi = new ProcessStartInfo(currentExe) { UseShellExecute = false };
                psi.ArgumentList.Add("--wait-pid");
                psi.ArgumentList.Add(Environment.ProcessId.ToString());
                using var _ = Process.Start(psi);
            }
            catch (Exception spawnEx)
            {
                GitHubUpdateService.RollbackExecutableSwap(currentExe, oldExe);
                throw new InvalidOperationException($"Failed to launch updated binary (rolled back): {spawnEx.Message}", spawnEx);
            }

            await Task.Delay(120);
            RequestAppExitAction?.Invoke();
        }
        catch (Exception ex)
        {
            UpdateError = ex.Message;
            IsDownloadingUpdate = false;
            OnPropertyChanged(nameof(CanInstallUpdate));
        }
#endif
    }

    public bool CloseTopmostModalIfAny()
    {
        if (IsConfirmModalOpen) { CancelConfirmModal(); return true; }
        if (IsPaletteOpen) { IsPaletteOpen = false; return true; }
        if (IsStackModalOpen) { IsStackModalOpen = false; return true; }
        if (IsPhpExtModalOpen) { IsPhpExtModalOpen = false; return true; }
        if (IsCreateDbModalOpen) { IsCreateDbModalOpen = false; return true; }
        if (IsDeleteDbModalOpen) { IsDeleteDbModalOpen = false; return true; }
        if (IsVhostModalOpen) { IsVhostModalOpen = false; return true; }
        if (IsCustomArchiveModalOpen) { IsCustomArchiveModalOpen = false; return true; }
        if (IsAboutModalOpen) { IsAboutModalOpen = false; return true; }
        return false;
    }
}
