using System.Collections.ObjectModel;
using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using EnvStackUI.Core.Config;
using EnvStackUI.Core.Scanning;
using EnvStackUI.Core.Services;

namespace EnvStackUI.App.ViewModels;

public sealed partial class MainWindowViewModel
{
    // ==================== CHOOSE SERVICES / STACK MODAL ====================
    [ObservableProperty] private bool _isStackModalOpen;
    [ObservableProperty] private string _draftWebServer = "apache";
    [ObservableProperty] private bool _isSavingStack;
    public ObservableCollection<OptionalServiceChoiceViewModel> StackOptionalChoices { get; } = [];

    public bool IsDraftWebApache => DraftWebServer == "apache";
    public bool IsDraftWebNginx => DraftWebServer == "nginx";
    public bool IsDraftWebNone => DraftWebServer == "none";

    partial void OnDraftWebServerChanged(string value)
    {
        OnPropertyChanged(nameof(IsDraftWebApache));
        OnPropertyChanged(nameof(IsDraftWebNginx));
        OnPropertyChanged(nameof(IsDraftWebNone));
    }

    // ==================== PHP EXTENSIONS MODAL ====================
    [ObservableProperty] private bool _isPhpExtModalOpen;
    [ObservableProperty] private string _phpExtIniPath = string.Empty;
    [ObservableProperty] private string _phpExtVersion = string.Empty;
    [ObservableProperty] private bool _phpExtXdebugAvailable;
    [ObservableProperty] private bool _phpExtXdebugEnabled;
    [ObservableProperty] private int _phpExtXdebugPort = 9003;
    [ObservableProperty] private string _phpExtSearch = string.Empty;
    public ObservableCollection<PhpExtensionRowViewModel> PhpExtensionsAll { get; } = [];
    public ObservableCollection<PhpExtensionRowViewModel> PhpExtensionsFiltered { get; } = [];

    partial void OnPhpExtSearchChanged(string value) => FilterPhpExtensions();

    // ==================== CREATE / DELETE DATABASE MODALS ====================
    [ObservableProperty] private bool _isCreateDbModalOpen;
    [ObservableProperty] private string _createDbEngine = "mysql";
    [ObservableProperty] private string _createDbName = string.Empty;
    [ObservableProperty] private bool _isDbBusy;
    [ObservableProperty] private string? _dbModalError;
    public ObservableCollection<string> ExistingDatabases { get; } = [];

    [ObservableProperty] private bool _isDeleteDbModalOpen;
    [ObservableProperty] private string _deleteDbEngine = "mysql";
    [ObservableProperty] private string? _selectedDeleteDbName;

    public string CreateDbTitle => CreateDbEngine == "postgres" ? "Create PostgreSQL Database" : "Create MariaDB / MySQL Database";
    public string DeleteDbTitle => DeleteDbEngine == "postgres" ? "Delete PostgreSQL Database" : "Delete MariaDB / MySQL Database";
    public bool CanConfirmDeleteDb => !IsDbBusy && !string.IsNullOrWhiteSpace(SelectedDeleteDbName);

    partial void OnCreateDbEngineChanged(string value) => OnPropertyChanged(nameof(CreateDbTitle));
    partial void OnDeleteDbEngineChanged(string value) => OnPropertyChanged(nameof(DeleteDbTitle));
    partial void OnIsDbBusyChanged(bool value) => OnPropertyChanged(nameof(CanConfirmDeleteDb));
    partial void OnSelectedDeleteDbNameChanged(string? value) => OnPropertyChanged(nameof(CanConfirmDeleteDb));

    // ==================== SERVICE ACTIONS ====================
    [RelayCommand]
    private async Task StartServiceAsync(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return;
        SetServiceBusy(id, true);
        try
        {
            await Task.Run(() => ServiceManager.StartService(id, Paths, Config, Inventory));
            RefreshAllUiState();
            ShowToast($"Started {id}.", "ok");
        }
        catch (Exception ex)
        {
            RefreshAllUiState();
            ShowToast(ex.Message, "err");
        }
        finally
        {
            SetServiceBusy(id, false);
        }
    }

    [RelayCommand]
    private async Task StopServiceAsync(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return;
        SetServiceBusy(id, true);
        try
        {
            await Task.Run(() =>
            {
                ServiceManager.StopService(id, Paths);
                if (id == "apache") ServiceManager.CleanupWebServerPorts("apache", Config.Ports.ApacheHttp, Config.Ports.ApacheHttps, Paths);
                else if (id == "nginx") ServiceManager.CleanupWebServerPorts("nginx", Config.Ports.NginxHttp, Config.Ports.NginxHttps, Paths);
            });
            RefreshAllUiState();
            ShowToast($"Stopped {id}.", "info");
        }
        catch (Exception ex)
        {
            ShowToast(ex.Message, "err");
        }
        finally
        {
            SetServiceBusy(id, false);
        }
    }

    [RelayCommand]
    private async Task RestartServiceAsync(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return;
        SetServiceBusy(id, true);
        try
        {
            await Task.Run(() =>
            {
                try { ServiceManager.StopService(id, Paths); } catch { }
                Thread.Sleep(150);
                ServiceManager.StartService(id, Paths, Config, Inventory);
            });
            RefreshAllUiState();
            ShowToast($"Restarted {id}.", "ok");
        }
        catch (Exception ex)
        {
            RefreshAllUiState();
            ShowToast(ex.Message, "err");
        }
        finally
        {
            SetServiceBusy(id, false);
        }
    }

    [RelayCommand]
    public async Task StartAllServicesAsync()
    {
        if (IsBusyAll) return;
        IsBusyAll = true;
        try
        {
            var errors = await Task.Run(() => ServiceManager.StartAll(Paths, Config, Inventory));
            RefreshAllUiState();
            if (errors.Count > 0) ShowToast(string.Join(" | ", errors), "err");
            else ShowToast("All stack services started.", "ok");
        }
        finally
        {
            IsBusyAll = false;
        }
    }

    [RelayCommand]
    public async Task RestartAllServicesAsync()
    {
        if (IsBusyAll) return;
        IsBusyAll = true;
        try
        {
            var errors = await Task.Run(() => ServiceManager.RestartAll(Paths, Config, Inventory));
            RefreshAllUiState();
            if (errors.Count > 0) ShowToast(string.Join(" | ", errors), "err");
            else ShowToast("All stack services restarted.", "ok");
        }
        finally
        {
            IsBusyAll = false;
        }
    }

    [RelayCommand]
    public async Task StopAllServicesAsync()
    {
        if (IsBusyAll) return;
        IsBusyAll = true;
        try
        {
            await Task.Run(() => ServiceManager.StopAll(Paths, Config));
            RefreshAllUiState();
            ShowToast("All services stopped.", "info");
        }
        finally
        {
            IsBusyAll = false;
        }
    }

    private void SetServiceBusy(string id, bool busy)
    {
        if (busy) _busyServices.Add(id);
        else _busyServices.Remove(id);

        var row = Services.FirstOrDefault(s => s.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
        if (row is not null) row.IsBusy = busy;
    }

    public void SelectActiveVersion(string kind, string versionId)
    {
        Config.ActiveVersions[kind] = versionId;
        ConfigStore.SaveConfig(Paths, Config);
        RefreshAllUiState();
        ShowToast($"Active {kind} version updated.", "ok");
    }

    // ==================== CHOOSE SERVICES / ACTIVE STACK ====================
    [RelayCommand]
    private void OpenStackModal()
    {
        DraftWebServer = string.IsNullOrWhiteSpace(Config.ActiveWebServer) ? "apache" : Config.ActiveWebServer;
        var enabledSet = new HashSet<string>(Config.EnabledServices ?? [], StringComparer.OrdinalIgnoreCase);

        StackOptionalChoices.Clear();
        (string Id, string Label)[] opts =
        [
            ("mysql", "MariaDB / MySQL"),
            ("postgres", "PostgreSQL"),
            ("redis", "Redis"),
            ("mailpit", "Mailpit")
        ];

        foreach (var (id, label) in opts)
        {
            var bin = BinaryScanner.GetActiveBinary(Inventory, Config, id);
            StackOptionalChoices.Add(new OptionalServiceChoiceViewModel
            {
                Id = id,
                Label = label,
                IsInstalled = bin is not null,
                VersionLabel = bin is not null ? $"v{bin.Version}" : "Not installed",
                IsChecked = enabledSet.Contains(id)
            });
        }

        IsStackModalOpen = true;
    }

    [RelayCommand]
    private void SelectDraftWebServer(string? server)
    {
        if (!string.IsNullOrWhiteSpace(server))
            DraftWebServer = PortablePaths.NormalizeWebServer(server);
    }

    [RelayCommand]
    private void CloseStackModal() => IsStackModalOpen = false;

    [RelayCommand]
    private async Task ApplyStackSelectionAsync()
    {
        if (IsSavingStack) return;
        IsSavingStack = true;
        try
        {
            var targetWeb = PortablePaths.NormalizeWebServer(DraftWebServer);
            var targetEnabled = PortablePaths.NormalizeEnabledServices(
                StackOptionalChoices.Where(c => c.IsChecked).Select(c => c.Id));

            var oldWeb = Config.ActiveWebServer;

            await Task.Run(() =>
            {
                var nextCfg = Config.Clone();
                nextCfg.ActiveWebServer = targetWeb;
                nextCfg.EnabledServices = targetEnabled;

                var targetVisible = ServiceManager.VisibleServiceIds(Inventory, nextCfg, []);
                var toStop = ServiceManager.GetAllStatuses(Config, Inventory)
                    .Where(s => s.State is "running" or "starting" && !targetVisible.Contains(s.Id, StringComparer.OrdinalIgnoreCase))
                    .Select(s => s.Id)
                    .ToList();

                foreach (var id in toStop)
                {
                    try { ServiceManager.StopService(id, Paths); } catch { }
                }

                if (targetWeb != "apache")
                {
                    try { ServiceManager.StopService("apache", Paths); } catch { }
                    ServiceManager.CleanupWebServerPorts("apache", Config.Ports.ApacheHttp, Config.Ports.ApacheHttps, Paths);
                }
                if (targetWeb != "nginx")
                {
                    try { ServiceManager.StopService("nginx", Paths); } catch { }
                    ServiceManager.CleanupWebServerPorts("nginx", Config.Ports.NginxHttp, Config.Ports.NginxHttps, Paths);
                }
            });

            Config.ActiveWebServer = targetWeb;
            Config.EnabledServices = targetEnabled;
            ConfigStore.SaveConfig(Paths, Config);

            if (Config.AutoVhost && oldWeb != targetWeb)
            {
                await Task.Run(SyncVhostsInternal);
            }

            IsStackModalOpen = false;
            RefreshAllUiState();
            ShowToast("Active service stack updated.", "ok");
        }
        catch (Exception ex)
        {
            ShowToast(ex.Message, "err");
        }
        finally
        {
            IsSavingStack = false;
        }
    }

    // ==================== EXTERNAL BINARY LINKING ====================
    [RelayCommand]
    private async Task AddExternalBinRootAsync()
    {
        if (PickDirectoryAsync is null) return;
        var dir = await PickDirectoryAsync("Select External Binary Folder");
        if (string.IsNullOrWhiteSpace(dir)) return;

        var trimmed = dir.Trim();
        if (!Config.ExternalBinRoots.Any(p => p.Equals(trimmed, StringComparison.OrdinalIgnoreCase)))
        {
            Config.ExternalBinRoots.Add(trimmed);
        }

        var (inv, _) = BinaryScanner.ScanInventory(Paths, Config);
        Inventory = inv;
        ConfigStore.SaveConfig(Paths, Config);
        RefreshAllUiState();
        ShowToast($"Linked binary root: {trimmed}", "ok");
    }

    [RelayCommand]
    private async Task LinkServiceBinaryFolderAsync(string? kind)
    {
        if (string.IsNullOrWhiteSpace(kind) || PickDirectoryAsync is null) return;
        var dir = await PickDirectoryAsync($"Select {kind} Binary Folder");
        if (string.IsNullOrWhiteSpace(dir)) return;

        var trimmed = dir.Trim();
        var already = Config.ExternalBinRoots.Any(p => p.Equals(trimmed, StringComparison.OrdinalIgnoreCase));
        if (!already) Config.ExternalBinRoots.Add(trimmed);

        var (inv, _) = BinaryScanner.ScanInventory(Paths, Config);
        var normTarget = trimmed.TrimEnd('\\', '/').ToLowerInvariant();
        BinaryItem? matched = null;
        if (inv.Binaries.TryGetValue(kind, out var list))
        {
            matched = list.FirstOrDefault(item =>
            {
                var normRoot = item.RootDir.TrimEnd('\\', '/').ToLowerInvariant();
                return normRoot == normTarget || normRoot.StartsWith(normTarget + "\\", StringComparison.Ordinal);
            });
        }

        if (matched is not null)
        {
            ServiceManager.AutoEnableInstalledService(Config, inv, kind);
            Config.ActiveVersions[kind] = matched.Id;
            Inventory = inv;
            ConfigStore.SaveConfig(Paths, Config);
            RefreshAllUiState();
            ShowToast($"Linked {kind} binary from {trimmed}", "ok");
        }
        else
        {
            if (!already) Config.ExternalBinRoots.RemoveAll(p => p.Equals(trimmed, StringComparison.OrdinalIgnoreCase));
            ShowToast($"No '{kind}' binary found in {trimmed}", "err");
        }
    }

    [RelayCommand]
    private void RemoveExternalBinRoot(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        Config.ExternalBinRoots.RemoveAll(p => p.Equals(path, StringComparison.OrdinalIgnoreCase));
        var (inv, _) = BinaryScanner.ScanInventory(Paths, Config);
        Inventory = inv;
        ConfigStore.SaveConfig(Paths, Config);
        RefreshAllUiState();
        ShowToast($"Removed external root: {path}", "info");
    }

    // ==================== ADMINER & EXTERNAL DB CLIENT ====================
    [RelayCommand]
    private async Task OpenAdminerAsync()
    {
        try
        {
            await PackageInstaller.EnsureAdminerAsync(Paths, Config);
            RefreshAllUiState();

            var statuses = ServiceManager.GetAllStatuses(Config, Inventory);
            var nginxRunning = statuses.Any(s => s.Id == "nginx" && s.State == "running");
            var apacheRunning = statuses.Any(s => s.Id == "apache" && s.State == "running");

            var port = nginxRunning && !apacheRunning ? Config.Ports.NginxHttp
                : !apacheRunning && Config.ActiveWebServer == "nginx" ? Config.Ports.NginxHttp
                : Config.Ports.ApacheHttp;

            var url = port == 80 ? "http://localhost/__adminer/" : $"http://localhost:{port}/__adminer/";
            OpenExternalUrl(url);
        }
        catch (Exception ex)
        {
            ShowToast(ex.Message, "err");
        }
    }

    [RelayCommand]
    private void LaunchDbClient()
    {
        var target = !string.IsNullOrWhiteSpace(Config.DbClientPath)
            ? Config.DbClientPath
            : Inventory.DetectedDbClients.FirstOrDefault()?.ExePath;

        if (string.IsNullOrWhiteSpace(target) || !File.Exists(target))
        {
            ShowToast("No external database client (HeidiSQL/DBeaver/TablePlus) detected. Set path in Settings.", "warn");
            return;
        }

        try
        {
            using var _ = Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            ShowToast($"Failed to launch DB client: {ex.Message}", "err");
        }
    }

    // ==================== PHP EXTENSIONS MODAL ====================
    [RelayCommand]
    private void OpenPhpExtensionsModal()
    {
        try
        {
            var payload = PhpExtensionManager.ListExtensions(Paths, Config, Inventory);
            ApplyPhpExtensionsPayload(payload);
            PhpExtSearch = string.Empty;
            IsPhpExtModalOpen = true;
        }
        catch (Exception ex)
        {
            ShowToast(ex.Message, "err");
        }
    }

    [RelayCommand]
    private void ClosePhpExtensionsModal() => IsPhpExtModalOpen = false;

    [RelayCommand]
    private void TogglePhpExtension(PhpExtensionRowViewModel? row)
    {
        if (row is null) return;
        try
        {
            var payload = PhpExtensionManager.SetExtensionEnabled(Paths, Config, Inventory, row.Name, !row.Enabled);
            ApplyPhpExtensionsPayload(payload);
            ShowToast($"PHP extension '{row.Name}' {(row.Enabled ? "disabled" : "enabled")}. Restart PHP/Apache to apply.", "ok");
        }
        catch (Exception ex)
        {
            ShowToast(ex.Message, "err");
        }
    }

    [RelayCommand]
    private void ToggleXdebug()
    {
        try
        {
            var next = !PhpExtXdebugEnabled;
            var payload = PhpExtensionManager.SetExtensionEnabled(Paths, Config, Inventory, "xdebug", next);
            ApplyPhpExtensionsPayload(payload);
            ShowToast($"Xdebug {(next ? "enabled (port 9003)" : "disabled")}. Restart PHP/Apache to apply.", "ok");
        }
        catch (Exception ex)
        {
            ShowToast(ex.Message, "err");
        }
    }

    private void ApplyPhpExtensionsPayload(PhpExtensionsPayload payload)
    {
        PhpExtIniPath = payload.IniPath;
        PhpExtVersion = payload.PhpVersion;
        PhpExtXdebugAvailable = payload.XdebugAvailable;
        PhpExtXdebugEnabled = payload.XdebugEnabled;
        PhpExtXdebugPort = payload.XdebugPort;

        PhpExtensionsAll.Clear();
        foreach (var ext in payload.Extensions)
        {
            PhpExtensionsAll.Add(new PhpExtensionRowViewModel
            {
                Name = ext.Name,
                DllName = ext.DllName,
                IsZend = ext.IsZend,
                Enabled = ext.Enabled
            });
        }
        FilterPhpExtensions();
    }

    private void FilterPhpExtensions()
    {
        var q = PhpExtSearch.Trim();
        PhpExtensionsFiltered.Clear();
        foreach (var item in PhpExtensionsAll)
        {
            if (string.IsNullOrEmpty(q) ||
                item.Name.Contains(q, StringComparison.OrdinalIgnoreCase) ||
                item.DllName.Contains(q, StringComparison.OrdinalIgnoreCase))
            {
                PhpExtensionsFiltered.Add(item);
            }
        }
    }

    // ==================== CREATE & DELETE DATABASE MODALS ====================
    [RelayCommand]
    private async Task OpenCreateDbModalAsync(string? engineOrSuggested)
    {
        if (engineOrSuggested is "mysql" or "postgres")
        {
            CreateDbEngine = engineOrSuggested;
            CreateDbName = string.Empty;
        }
        else
        {
            CreateDbEngine = "mysql";
            CreateDbName = engineOrSuggested ?? string.Empty;
        }

        DbModalError = null;
        IsCreateDbModalOpen = true;
        await LoadDatabasesForModalAsync(CreateDbEngine);
    }

    [RelayCommand]
    private void CloseCreateDbModal() => IsCreateDbModalOpen = false;

    [RelayCommand]
    private async Task SubmitCreateDatabaseAsync()
    {
        if (IsDbBusy) return;
        IsDbBusy = true;
        DbModalError = null;
        try
        {
            var list = await Task.Run(() => DatabaseManager.CreateDatabase(CreateDbEngine, CreateDbName, Config, Inventory));
            ExistingDatabases.Clear();
            foreach (var db in list) ExistingDatabases.Add(db);
            ShowToast($"Database '{CreateDbName.Trim()}' created ({CreateDbEngine}).", "ok");
            CreateDbName = string.Empty;
        }
        catch (Exception ex)
        {
            DbModalError = ex.Message;
        }
        finally
        {
            IsDbBusy = false;
        }
    }

    [RelayCommand]
    private async Task OpenDeleteDbModalAsync(string? engine)
    {
        DeleteDbEngine = engine is "postgres" ? "postgres" : "mysql";
        SelectedDeleteDbName = null;
        DbModalError = null;
        IsDeleteDbModalOpen = true;
        await LoadDatabasesForModalAsync(DeleteDbEngine);
    }

    [RelayCommand]
    private void CloseDeleteDbModal() => IsDeleteDbModalOpen = false;

    [RelayCommand]
    private void SelectDeleteDatabase(string? name) => SelectedDeleteDbName = name;

    [RelayCommand]
    private async Task SubmitDeleteDatabaseAsync()
    {
        if (IsDbBusy || string.IsNullOrWhiteSpace(SelectedDeleteDbName)) return;
        IsDbBusy = true;
        DbModalError = null;
        try
        {
            var target = SelectedDeleteDbName;
            var list = await Task.Run(() => DatabaseManager.DeleteDatabase(DeleteDbEngine, target, Config, Inventory));
            ExistingDatabases.Clear();
            foreach (var db in list) ExistingDatabases.Add(db);
            SelectedDeleteDbName = null;
            ShowToast($"Database '{target}' deleted ({DeleteDbEngine}).", "info");
        }
        catch (Exception ex)
        {
            DbModalError = ex.Message;
        }
        finally
        {
            IsDbBusy = false;
        }
    }

    private async Task LoadDatabasesForModalAsync(string engine)
    {
        IsDbBusy = true;
        ExistingDatabases.Clear();
        try
        {
            var list = await Task.Run(() => DatabaseManager.ListDatabases(engine, Config, Inventory));
            foreach (var db in list) ExistingDatabases.Add(db);
        }
        catch (Exception ex)
        {
            DbModalError = ex.Message;
        }
        finally
        {
            IsDbBusy = false;
        }
    }
}
