using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using EnvStackUI.Core.Config;
using EnvStackUI.Core.Packages;
using EnvStackUI.Core.Runtime;
using EnvStackUI.Core.Scanning;
using EnvStackUI.Core.Services;

namespace EnvStackUI.App.ViewModels;

public sealed partial class MainWindowViewModel
{
    private readonly Dictionary<string, List<OnlineVersionItem>> _sessionCatalog = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _activeDownloads = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, DownloadProgress> _activeProgress = new(StringComparer.OrdinalIgnoreCase);

    // ==================== PACKAGES VIEW STATE ====================
    [ObservableProperty] private string _selectedPackageKind = "php";
    [ObservableProperty] private string _selectedPackageFilter = "all";
    [ObservableProperty] private string _packageSearchQuery = string.Empty;
    [ObservableProperty] private bool _isLoadingPackages;
    [ObservableProperty] private string? _packageFetchError;

    // Custom Archive Modal
    [ObservableProperty] private bool _isCustomArchiveModalOpen;
    [ObservableProperty] private bool _customArchiveIsLocalFile;
    [ObservableProperty] private string _customArchiveKind = "php";
    [ObservableProperty] private string _customArchiveVersion = string.Empty;
    [ObservableProperty] private string _customArchiveSource = string.Empty;
    [ObservableProperty] private bool _isInstallingCustom;
    [ObservableProperty] private string _customProgressText = string.Empty;

    // Runtimes & PATH state
    [ObservableProperty] private bool _isSyncingUserPath;

    public ObservableCollection<PackageCategoryTabViewModel> PackageCategories { get; } = [];
    public ObservableCollection<PackageFilterPillViewModel> PackageFilters { get; } = [];
    public ObservableCollection<PackageItemViewModel> FilteredPackages { get; } = [];
    public string[] CustomArchiveKinds => [.. PortablePaths.AllBinaryKinds, "adminer"];

    public string UserPathCountLabel => $"{Config.UserPathEntries.Count} managed path(s)";
    public bool HasManagedUserPath => Config.UserPathEntries.Count > 0;
    public string ActivePackageSourceHint => PackageCategories.FirstOrDefault(c => c.Id == SelectedPackageKind)?.SourceHint ?? string.Empty;

    private void InitPackageCategories()
    {
        (string Id, string Label, string Hint)[] defs =
        [
            ("php", "PHP", "windows.php.net"),
            ("node", "Node.js", "nodejs.org"),
            ("python", "Python", "astral-sh/python-build-standalone"),
            ("nginx", "Nginx", "nginx.org"),
            ("apache", "Apache", "apachelounge.com"),
            ("mysql", "MariaDB", "mariadb.org"),
            ("postgres", "PostgreSQL", "theseus-rs/postgresql-binaries"),
            ("redis", "Redis", "redis-windows/redis-windows"),
            ("go", "Go", "go.dev"),
            ("git", "Git", "git-for-windows/git"),
            ("mailpit", "Mailpit", "axllent/mailpit"),
            ("composer", "Composer", "getcomposer.org"),
            ("adminer", "Adminer", "vrana/adminer")
        ];

        PackageCategories.Clear();
        foreach (var (id, label, hint) in defs)
        {
            PackageCategories.Add(new PackageCategoryTabViewModel
            {
                Id = id,
                Label = label,
                SourceHint = hint,
                IsActive = id == SelectedPackageKind
            });
        }
        RebuildPackageFilterPills();
    }

    private void RebuildPackageFilterPills()
    {
        PackageFilters.Clear();
        string[] pills = SelectedPackageKind switch
        {
            "php" => ["all", "nts", "ts", "installed"],
            "node" => ["all", "lts", "current", "installed"],
            "python" => ["all", "stable", "prerelease", "installed"],
            "nginx" => ["all", "stable", "mainline", "installed"],
            "composer" => ["all", "stable", "lts", "installed"],
            _ => ["all", "installed"]
        };
        foreach (var p in pills)
        {
            PackageFilters.Add(new PackageFilterPillViewModel
            {
                Id = p,
                Label = p.ToUpperInvariant(),
                IsActive = p == SelectedPackageFilter
            });
        }
        if (!pills.Contains(SelectedPackageFilter)) SelectedPackageFilter = "all";
        SyncPackageFilterActiveStates();
    }

    private void SyncPackageFilterActiveStates()
    {
        foreach (var pill in PackageFilters)
            pill.IsActive = pill.Id.Equals(SelectedPackageFilter, StringComparison.OrdinalIgnoreCase);
    }

    private void RefreshPackageCategoryCounts()
    {
        foreach (var cat in PackageCategories)
        {
            cat.InstalledCount = cat.Id == "adminer"
                ? (AdminerInstalled ? 1 : 0)
                : (Inventory.Binaries.TryGetValue(cat.Id, out var bins) ? bins.Count(b => b.Source == "portable") : 0);
        }
    }

    private bool IsPortablePackageInstalled(OnlineVersionItem item)
    {
        if (item.Kind == "adminer") return AdminerInstalled;
        var target = PackageInstaller.SanitizeFolderName(item.TargetFolder).ToLowerInvariant();
        if (!Inventory.Binaries.TryGetValue(item.Kind, out var bins)) return false;

        return bins.Any(b =>
        {
            if (b.Source != "portable") return false;
            var norm = b.RootDir.TrimEnd('\\', '/').ToLowerInvariant();
            return b.Name.Equals(target, StringComparison.OrdinalIgnoreCase)
                   || norm.EndsWith("\\" + target, StringComparison.Ordinal)
                   || norm.EndsWith("/" + target, StringComparison.Ordinal);
        });
    }

    private void RefreshPackageInstalledFlags()
    {
        foreach (var vm in FilteredPackages)
        {
            vm.IsInstalled = IsPortablePackageInstalled(vm.Item);
        }
    }

    partial void OnPackageSearchQueryChanged(string value) => RebuildFilteredPackagesList();
    partial void OnSelectedPackageFilterChanged(string value)
    {
        SyncPackageFilterActiveStates();
        RebuildFilteredPackagesList();
    }

    [RelayCommand]
    private async Task SelectPackageCategoryAsync(string? kind)
    {
        if (string.IsNullOrWhiteSpace(kind)) return;
        SelectedPackageKind = kind;
        SelectedPackageFilter = "all";
        PackageSearchQuery = string.Empty;

        foreach (var cat in PackageCategories)
            cat.IsActive = cat.Id.Equals(kind, StringComparison.OrdinalIgnoreCase);

        OnPropertyChanged(nameof(ActivePackageSourceHint));
        RebuildPackageFilterPills();
        await EnsureSelectedPackageCategoryLoadedAsync(forceRefresh: false);
    }

    [RelayCommand]
    private void SelectPackageFilter(string? filter)
    {
        if (!string.IsNullOrWhiteSpace(filter))
            SelectedPackageFilter = filter;
    }

    [RelayCommand]
    private async Task RefreshPackageCategoryAsync()
    {
        await EnsureSelectedPackageCategoryLoadedAsync(forceRefresh: true);
    }

    private async Task EnsureSelectedPackageCategoryLoadedAsync(bool forceRefresh = false)
    {
        var kind = SelectedPackageKind;
        if (!forceRefresh && _sessionCatalog.ContainsKey(kind))
        {
            PackageFetchError = null;
            RebuildFilteredPackagesList();
            return;
        }

        IsLoadingPackages = true;
        PackageFetchError = null;
        try
        {
            var items = await PackageCatalog.GetVersionsAsync(Paths, kind, forceRefresh);
            _sessionCatalog[kind] = items;
            if (SelectedPackageKind == kind)
            {
                RebuildFilteredPackagesList();
            }
        }
        catch (Exception ex)
        {
            PackageFetchError = ex.Message;
            FilteredPackages.Clear();
        }
        finally
        {
            IsLoadingPackages = false;
        }
    }

    private void RebuildFilteredPackagesList()
    {
        FilteredPackages.Clear();
        if (!_sessionCatalog.TryGetValue(SelectedPackageKind, out var items)) return;

        var q = PackageSearchQuery.Trim();
        foreach (var item in items)
        {
            var installed = IsPortablePackageInstalled(item);
            if (SelectedPackageFilter == "installed" && !installed) continue;
            if (SelectedPackageFilter is not ("all" or "installed") &&
                !item.Tags.Contains(SelectedPackageFilter, StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            if (!string.IsNullOrEmpty(q) &&
                !item.Name.Contains(q, StringComparison.OrdinalIgnoreCase) &&
                !item.Version.Contains(q, StringComparison.OrdinalIgnoreCase) &&
                !(item.Variant?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false))
            {
                continue;
            }

            bool isActive;
            DownloadProgress? latestProg;
            lock (_stateLock)
            {
                isActive = _activeDownloads.Contains(item.Id);
                _activeProgress.TryGetValue(item.Id, out latestProg);
            }

            var rowVm = new PackageItemViewModel
            {
                Item = item,
                IsInstalled = installed,
                IsInstalling = isActive
            };
            if (isActive && latestProg is not null)
            {
                ApplyProgressToItem(rowVm, latestProg);
            }
            FilteredPackages.Add(rowVm);
        }
    }

    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task InstallPackageAsync(PackageItemViewModel? vm)
    {
        if (vm is null) return;
        var item = vm.Item;
        lock (_stateLock)
        {
            if (!_activeDownloads.Add(item.Id)) return;
            _activeProgress[item.Id] = new DownloadProgress
            {
                PackageId = item.Id,
                Stage = "downloading",
                Downloaded = 0
            };
        }

        vm.IsInstalling = true;
        vm.IsExtracting = false;
        vm.IsIndeterminateProgress = true;
        vm.ProgressPercent = 0;
        vm.ProgressText = "Starting download...";
        LogService.AppendAppLog(Paths.Logs, "INFO", $"Installing package {item.Name} from {item.Url}");

        try
        {
            await PackageInstaller.InstallOnlinePackageAsync(Paths, Config, item);
            var (inv, _) = BinaryScanner.ScanInventory(Paths, Config);
            Inventory = inv;
            ServiceManager.AutoEnableInstalledService(Config, Inventory, item.Kind);
            ConfigStore.SaveConfig(Paths, Config);
            LogService.AppendAppLog(Paths.Logs, "INFO", $"Successfully installed {item.Name} ({item.TargetFolder}).");
            ShowToast($"Installed {item.Name}.", "ok");
        }
        catch (Exception ex)
        {
            LogService.AppendAppLog(Paths.Logs, "ERROR", $"Package install failed for {item.Name}: {ex.Message}");
            ShowToast($"Install failed: {ex.Message}", "err");
        }
        finally
        {
            lock (_stateLock)
            {
                _activeDownloads.Remove(item.Id);
                _activeProgress.Remove(item.Id);
            }

            // Reset baik objek vm asal maupun kartu aktif saat ini (jika user sempat ganti kategori/filter)
            ResetPackageItemProgress(vm);
            var currentVm = FilteredPackages.FirstOrDefault(x => x.Item.Id == item.Id);
            if (currentVm is not null && !ReferenceEquals(currentVm, vm))
            {
                ResetPackageItemProgress(currentVm);
            }

            RefreshAllUiState();
        }
    }

    private static void ResetPackageItemProgress(PackageItemViewModel vm)
    {
        vm.IsInstalling = false;
        vm.IsExtracting = false;
        vm.IsIndeterminateProgress = false;
        vm.ProgressPercent = 0;
        vm.ProgressText = string.Empty;
    }

    private static void ApplyProgressToItem(PackageItemViewModel vm, DownloadProgress p)
    {
        if (p.Stage is "done" or "error")
        {
            ResetPackageItemProgress(vm);
            return;
        }

        if (p.Stage == "extracting")
        {
            vm.IsInstalling = true;
            vm.IsExtracting = true;
            if (p.Total is > 0)
            {
                vm.IsIndeterminateProgress = false;
                var pct = Math.Min(100, p.Downloaded * 100.0 / p.Total.Value);
                vm.ProgressPercent = pct;
                vm.ProgressText = $"Extracting files... {p.Downloaded} / {p.Total.Value} ({pct:F0}%)";
            }
            else
            {
                vm.IsIndeterminateProgress = true;
                vm.ProgressPercent = 0;
                vm.ProgressText = "Extracting archive...";
            }
        }
        else if (p.Stage == "downloading")
        {
            vm.IsInstalling = true;
            vm.IsExtracting = false;
            if (p.Total is > 0)
            {
                vm.IsIndeterminateProgress = false;
                vm.ProgressPercent = Math.Min(100, p.Downloaded * 100.0 / p.Total.Value);
            }
            else
            {
                vm.IsIndeterminateProgress = true;
                vm.ProgressPercent = 0;
            }
            vm.ProgressText = FormatProgressLine(p);
        }
    }

    [RelayCommand]
    private void RequestUninstallPackage(PackageItemViewModel? vm)
    {
        if (vm is null) return;
        var item = vm.Item;
        OpenConfirmModal(
            $"Uninstall {item.Name}",
            $"Remove portable folder '{item.TargetFolder}' from bin/{item.Kind}? Your data/ and www/ files are untouched.",
            "Uninstall",
            isDanger: true,
            async () =>
            {
                await UninstallPackageCoreAsync(vm);
            });
    }

    private async Task UninstallPackageCoreAsync(PackageItemViewModel vm)
    {
        var item = vm.Item;
        vm.IsUninstalling = true;
        try
        {
            if (!item.Kind.Equals("adminer", StringComparison.OrdinalIgnoreCase))
            {
                var runningMatch = ServiceManager.GetAllStatuses(Config, Inventory).FirstOrDefault(svc =>
                {
                    if (svc.State is not ("running" or "starting")) return false;
                    if (!svc.Id.Equals(item.Kind, StringComparison.OrdinalIgnoreCase)) return false;
                    var bin = BinaryScanner.GetActiveBinary(Inventory, Config, svc.Id);
                    return bin is not null && bin.Source == "portable" &&
                           bin.RootDir.Contains(item.TargetFolder, StringComparison.OrdinalIgnoreCase);
                });

                if (runningMatch is not null)
                {
                    ShowToast($"Stop '{runningMatch.Label}' service before uninstalling this package.", "err");
                    return;
                }
            }

            await Task.Run(() => PackageInstaller.UninstallPackage(Paths, item.Kind, item.TargetFolder));
            var (inv, _) = BinaryScanner.ScanInventory(Paths, Config);
            Inventory = inv;
            ConfigStore.SaveConfig(Paths, Config);
            RefreshAllUiState();
            ShowToast($"Uninstalled {item.Name}.", "info");
        }
        catch (Exception ex)
        {
            ShowToast(ex.Message, "err");
        }
        finally
        {
            vm.IsUninstalling = false;
        }
    }

    private void OnPackageProgressChanged(DownloadProgress p)
    {
        Dispatcher.UIThread.Post(() =>
        {
            if (p.PackageId == "custom")
            {
                CustomProgressText = p.Stage is "done" or "error" ? string.Empty : FormatProgressLine(p);
                return;
            }

            var vm = FilteredPackages.FirstOrDefault(x => x.Item.Id == p.PackageId);

            if (p.Stage is "done" or "error")
            {
                if (vm is not null) ResetPackageItemProgress(vm);
                return;
            }

            // Abaikan event progres lama dari antrean Dispatcher jika instalasi sudah selesai/gagal
            lock (_stateLock)
            {
                if (!_activeDownloads.Contains(p.PackageId)) return;
                _activeProgress[p.PackageId] = p;
            }

            if (vm is null) return;
            ApplyProgressToItem(vm, p);
        });
    }

    private static string FormatProgressLine(DownloadProgress p)
    {
        if (p.Stage == "extracting")
        {
            if (p.Total is > 0)
            {
                var pct = Math.Min(100, p.Downloaded * 100.0 / p.Total.Value);
                return $"Extracting files... {p.Downloaded} / {p.Total.Value} ({pct:F0}%)";
            }
            return "Extracting archive...";
        }
        var dl = PackageCatalogService.FormatBytes(p.Downloaded);
        var tot = p.Total.HasValue ? $" / {PackageCatalogService.FormatBytes(p.Total.Value)}" : string.Empty;
        var spd = p.SpeedBps > 0 ? $" · {PackageCatalogService.FormatBytes(p.SpeedBps)}/s" : string.Empty;
        var eta = p.EtaSeconds is > 0 ? $" · ~{p.EtaSeconds}s" : string.Empty;
        return $"{dl}{tot}{spd}{eta}";
    }

    // ==================== CUSTOM ARCHIVE MODAL ====================
    [RelayCommand]
    private void OpenCustomArchiveModal()
    {
        CustomArchiveKind = SelectedPackageKind;
        CustomArchiveIsLocalFile = false;
        CustomArchiveVersion = string.Empty;
        CustomArchiveSource = string.Empty;
        CustomProgressText = string.Empty;
        IsCustomArchiveModalOpen = true;
    }

    [RelayCommand]
    private void CloseCustomArchiveModal() => IsCustomArchiveModalOpen = false;

    [RelayCommand]
    private void SetCustomArchiveMode(string? mode)
    {
        CustomArchiveIsLocalFile = mode == "file";
        CustomArchiveSource = string.Empty;
    }

    [RelayCommand]
    private async Task BrowseCustomArchiveFileAsync()
    {
        if (PickFileAsync is null) return;
        var file = await PickFileAsync("Select Archive File", ["zip", "gz", "tgz", "7z", "phar", "exe", "php"]);
        if (!string.IsNullOrWhiteSpace(file)) CustomArchiveSource = file;
    }

    [RelayCommand]
    private async Task SubmitCustomArchiveAsync()
    {
        if (IsInstallingCustom || string.IsNullOrWhiteSpace(CustomArchiveSource)) return;
        IsInstallingCustom = true;
        CustomProgressText = "Preparing...";
        try
        {
            await PackageInstaller.InstallCustomArchiveAsync(
                Paths, Config, CustomArchiveKind, CustomArchiveVersion, CustomArchiveSource, CustomArchiveIsLocalFile);

            var (inv, _) = BinaryScanner.ScanInventory(Paths, Config);
            Inventory = inv;
            ServiceManager.AutoEnableInstalledService(Config, Inventory, CustomArchiveKind);
            ConfigStore.SaveConfig(Paths, Config);
            RefreshAllUiState();
            IsCustomArchiveModalOpen = false;
            ShowToast("Custom package installed.", "ok");
        }
        catch (Exception ex)
        {
            ShowToast(ex.Message, "err");
        }
        finally
        {
            IsInstallingCustom = false;
            CustomProgressText = string.Empty;
        }
    }

    // ==================== PORTABLE TERMINAL & USER PATH ====================
    [RelayCommand]
    public void OpenTerminal(string? profile = null)
    {
        try
        {
            var prof = string.IsNullOrWhiteSpace(profile) ? Config.TerminalProfile : profile;
            TerminalLauncher.OpenTerminal(prof, Paths.ActiveWwwRoot(Config), Paths, Config, Inventory);
            ShowToast($"Opened {prof} terminal.", "info");
        }
        catch (Exception ex)
        {
            ShowToast(ex.Message, "err");
        }
    }

    [RelayCommand]
    private void OpenSiteTerminal(string? sitePath)
    {
        if (string.IsNullOrWhiteSpace(sitePath)) return;
        try
        {
            TerminalLauncher.OpenTerminal(Config.TerminalProfile, sitePath, Paths, Config, Inventory);
            ShowToast("Opened portable terminal in project folder.", "info");
        }
        catch (Exception ex)
        {
            ShowToast(ex.Message, "err");
        }
    }

    [RelayCommand]
    private async Task SyncUserPathAsync()
    {
        if (IsSyncingUserPath) return;
        IsSyncingUserPath = true;
        try
        {
            var added = await Task.Run(() => UserPathManager.SyncUserPath(Config, Inventory));
            ConfigStore.SaveConfig(Paths, Config);
            RefreshAllUiState();
            ShowToast($"Synced {added.Count} active runtime path(s) to User PATH.", "ok");
        }
        catch (Exception ex)
        {
            ShowToast(ex.Message, "err");
        }
        finally
        {
            IsSyncingUserPath = false;
        }
    }

    [RelayCommand]
    private async Task ClearUserPathAsync()
    {
        if (IsSyncingUserPath) return;
        IsSyncingUserPath = true;
        try
        {
            await Task.Run(() => UserPathManager.ClearUserPath(Config));
            ConfigStore.SaveConfig(Paths, Config);
            RefreshAllUiState();
            ShowToast("Cleared EnvStackUI entries from User PATH.", "info");
        }
        catch (Exception ex)
        {
            ShowToast(ex.Message, "err");
        }
        finally
        {
            IsSyncingUserPath = false;
        }
    }

    [RelayCommand]
    private async Task ToggleRuntimeUserPathAsync(RuntimeCardViewModel? card)
    {
        if (card is null || card.SelectedBinary is null || card.IsTogglingPath) return;
        card.IsTogglingPath = true;
        try
        {
            var enable = !card.InUserPath;
            await Task.Run(() => UserPathManager.ToggleRuntimeUserPath(Config, Inventory, card.Kind, enable));
            ConfigStore.SaveConfig(Paths, Config);
            RefreshAllUiState();
            ShowToast(enable
                ? $"Added {card.Label} to User PATH."
                : $"Removed {card.Label} from User PATH.", enable ? "ok" : "info");
        }
        catch (Exception ex)
        {
            ShowToast(ex.Message, "err");
        }
        finally
        {
            card.IsTogglingPath = false;
        }
    }
}
