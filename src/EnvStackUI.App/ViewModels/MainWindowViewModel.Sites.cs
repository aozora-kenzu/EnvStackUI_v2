using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using EnvStackUI.Core.Config;
using EnvStackUI.Core.Security;
using EnvStackUI.Core.Sites;

namespace EnvStackUI.App.ViewModels;

public sealed partial class MainWindowViewModel
{
    [ObservableProperty] private bool _isSyncingHosts;
    [ObservableProperty] private bool _isBusyDns;
    [ObservableProperty] private bool _isTrustingCa;
    [ObservableProperty] private bool _isRegeneratingVhosts;

    // Vhost Inspector Modal
    [ObservableProperty] private bool _isVhostModalOpen;
    [ObservableProperty] private string _vhostModalDomain = string.Empty;
    [ObservableProperty] private string _vhostModalTab = "apache";
    [ObservableProperty] private string _vhostModalApacheConf = string.Empty;
    [ObservableProperty] private string _vhostModalNginxConf = string.Empty;

    public string VhostModalActiveConf => VhostModalTab == "nginx" ? VhostModalNginxConf : VhostModalApacheConf;
    public bool IsVhostTabApache => VhostModalTab == "apache";
    public bool IsVhostTabNginx => VhostModalTab == "nginx";

    partial void OnVhostModalTabChanged(string value)
    {
        OnPropertyChanged(nameof(VhostModalActiveConf));
        OnPropertyChanged(nameof(IsVhostTabApache));
        OnPropertyChanged(nameof(IsVhostTabNginx));
    }

    public bool IsLocalhostTld => PortablePaths.NormalizeTld(Config.Tld).Equals("localhost", StringComparison.OrdinalIgnoreCase);
    public bool WildcardHealthy => DnsStatus.MatchesTld && DnsStatus.ServerRunning;
    public bool WildcardMismatch => DnsStatus.NrptInstalled && !DnsStatus.MatchesTld;
    public bool ShowHostsSyncButton => !IsLocalhostTld && !WildcardHealthy && !WildcardMismatch && !HostsStatus.InSync;

    public string HostsStripText
    {
        get
        {
            var tld = PortablePaths.NormalizeTld(Config.Tld);
            if (IsLocalhostTld) return "*.localhost resolves automatically without hosts sync.";
            if (WildcardHealthy) return $"Wildcard DNS active (*.{tld} & subdomains -> 127.0.0.1)";
            if (WildcardMismatch) return $"NRPT rule targets *.{DnsStatus.NrptTld ?? "?"} instead of *.{tld}";
            if (HostsStatus.InSync) return $"Windows hosts file is in sync ({HostsStatus.ManagedDomains.Count} domains)";
            var pending = HostsStatus.PendingAdd.Count + HostsStatus.PendingRemove.Count;
            return $"{pending} domain change(s) pending Windows hosts sync";
        }
    }

    public string CaStripText
    {
        get
        {
            if (!SslStatus.CaTrusted)
                return "EnvStackUI Local Dev CA is not yet trusted by Windows";
            if (SslStatus.FirefoxNeedsTrust)
                return "Root CA trusted in Windows, but Firefox Enterprise Roots policy is not enabled yet";
            var scope = SslStatus.FirefoxInstalled ? "Windows + Firefox" : "Windows";
            return $"Local Dev CA trusted ({scope} · {SslStatus.CertCount} site cert(s) issued)";
        }
    }

    public string TrustCaButtonText => SslStatus.CaTrusted && SslStatus.FirefoxNeedsTrust
        ? "Enable Firefox Trust"
        : "Trust Root CA";

    [RelayCommand]
    private async Task RegenerateVhostsAsync()
    {
        if (IsRegeneratingVhosts) return;
        IsRegeneratingVhosts = true;
        try
        {
            await Task.Run(SyncVhostsInternal);
            RefreshAllUiState();
            ShowToast("Virtual host configs and SSL certificates regenerated.", "ok");
        }
        catch (Exception ex)
        {
            ShowToast(ex.Message, "err");
        }
        finally
        {
            IsRegeneratingVhosts = false;
        }
    }

    [RelayCommand]
    public async Task SyncHostsAsync()
    {
        if (IsSyncingHosts) return;
        IsSyncingHosts = true;
        try
        {
            var allStatuses = ServiceManager.GetAllStatuses(Config, Inventory);
            var webPorts = Core.Services.ServiceManager.ResolveActiveWebPorts(Config, allStatuses);
            var sites = SiteScanner.ScanSites(Paths.ActiveWwwRoot(Config), Config, Inventory, Paths.EtcSsl, Paths.Root, webPorts);
            HostsStatus = await Task.Run(() => HostsFileManager.SyncHostsFile(Paths, sites, Config.Tld));
            NotifyComputedShellProperties();
            ShowToast("Windows hosts file synced.", "ok");
        }
        catch (Exception ex)
        {
            ShowToast(ex.Message, "err");
        }
        finally
        {
            IsSyncingHosts = false;
        }
    }

    [RelayCommand]
    public async Task TrustRootCaAsync()
    {
        if (IsTrustingCa) return;
        IsTrustingCa = true;
        try
        {
            SslStatus = await Task.Run(() => LocalSslManager.TrustRootCa(Paths.EtcSsl));
            NotifyComputedShellProperties();
            ShowToast(
                SslStatus.FirefoxInstalled
                    ? "Local Dev CA trusted in Windows & Firefox policy enabled. Restart open browsers to apply."
                    : "EnvStackUI Local Dev CA trusted in Windows Root Store. Restart open browsers to apply.",
                "ok");
        }
        catch (Exception ex)
        {
            ShowToast(ex.Message, "err");
        }
        finally
        {
            IsTrustingCa = false;
        }
    }

    [RelayCommand]
    private void RequestRegenerateRootCa()
    {
        OpenConfirmModal(
            "Regenerate Local Dev CA",
            "This replaces the Root CA and clears all generated site certificates. You will need to trust the new CA afterwards.",
            "Regenerate CA",
            isDanger: true,
            async () =>
            {
                await Task.Run(() =>
                {
                    LocalSslManager.RegenerateRootCa(Paths.EtcSsl);
                    SyncVhostsInternal();
                });
                RefreshAllUiState();
                ShowToast("Local Dev CA regenerated. Click 'Trust Root CA' in Sites.", "warn");
            });
    }

    [RelayCommand]
    private async Task EnableWildcardDnsAsync()
    {
        if (IsBusyDns) return;
        IsBusyDns = true;
        try
        {
            var tld = PortablePaths.NormalizeTld(Config.Tld);
            DnsManager.Start(tld);
            try
            {
                await Task.Run(() => WildcardDnsManager.InstallNrptRule(tld));
            }
            catch
            {
                DnsManager.Stop();
                throw;
            }

            Config.WildcardDnsEnabled = true;
            ConfigStore.SaveConfig(Paths, Config);
            RefreshAllUiState();
            ShowToast($"Wildcard DNS enabled for *.{tld}.", "ok");
        }
        catch (Exception ex)
        {
            ShowToast(ex.Message, "err");
        }
        finally
        {
            IsBusyDns = false;
        }
    }

    [RelayCommand]
    private async Task DisableWildcardDnsAsync()
    {
        if (IsBusyDns) return;
        IsBusyDns = true;
        try
        {
            await Task.Run(WildcardDnsManager.RemoveNrptRule);
            DnsManager.Stop();
            Config.WildcardDnsEnabled = false;
            ConfigStore.SaveConfig(Paths, Config);
            RefreshAllUiState();
            ShowToast("Wildcard DNS disabled.", "info");
        }
        catch (Exception ex)
        {
            ShowToast(ex.Message, "err");
        }
        finally
        {
            IsBusyDns = false;
        }
    }

    [RelayCommand]
    private async Task LinkExternalSiteAsync()
    {
        if (PickDirectoryAsync is null) return;
        var dir = await PickDirectoryAsync("Link External Project Folder");
        if (string.IsNullOrWhiteSpace(dir)) return;

        var trimmed = dir.Trim().TrimEnd('\\', '/');
        if (!Directory.Exists(trimmed))
        {
            ShowToast($"Folder does not exist: {trimmed}", "err");
            return;
        }

        if (!Config.LinkedSites.Any(p => p.Equals(trimmed, StringComparison.OrdinalIgnoreCase)))
        {
            Config.LinkedSites.Add(trimmed);
            ConfigStore.SaveConfig(Paths, Config);
        }

        if (Config.AutoVhost)
        {
            await Task.Run(SyncVhostsInternal);
        }
        RefreshAllUiState();
        ShowToast($"Linked project: {trimmed}", "ok");
    }

    [RelayCommand]
    private async Task UnlinkSiteAsync(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        Config.LinkedSites.RemoveAll(p => p.Equals(path, StringComparison.OrdinalIgnoreCase));
        ConfigStore.SaveConfig(Paths, Config);
        await Task.Run(SyncVhostsInternal);
        RefreshAllUiState();
        ShowToast($"Unlinked project: {path}", "info");
    }

    public async Task SetSitePhpVersionAsync(string domain, string? phpVersionId)
    {
        try
        {
            var domainKey = domain.Trim().ToLowerInvariant();
            var phpBins = Inventory.Binaries.TryGetValue("php", out var list) ? list : [];
            Config.ActiveVersions.TryGetValue("php", out var globalPhp);

            var resolved = string.IsNullOrWhiteSpace(phpVersionId)
                ? null
                : SiteScanner.FindPhpBinaryForPin(phpVersionId, phpBins);

            if (resolved is not null && !resolved.Id.Equals(globalPhp, StringComparison.OrdinalIgnoreCase))
            {
                Config.SitePhpVersions[domainKey] = resolved.Id;
            }
            else
            {
                Config.SitePhpVersions.Remove(domainKey);
            }

            ConfigStore.SaveConfig(Paths, Config);

            var allStatuses = ServiceManager.GetAllStatuses(Config, Inventory);
            var webPorts = Core.Services.ServiceManager.ResolveActiveWebPorts(Config, allStatuses);
            var sites = SiteScanner.ScanSites(Paths.ActiveWwwRoot(Config), Config, Inventory, Paths.EtcSsl, Paths.Root, webPorts);
            var match = sites.FirstOrDefault(s => s.Domain.Equals(domainKey, StringComparison.OrdinalIgnoreCase));
            if (match is not null)
            {
                var rcVer = resolved is not null && !resolved.Id.Equals(globalPhp, StringComparison.OrdinalIgnoreCase)
                    ? resolved.Version
                    : null;
                SiteScanner.WriteEnvStackRcPhp(match.Path, rcVer);
            }

            await Task.Run(() =>
            {
                SyncVhostsInternal();
                var runningWeb = ServiceManager.GetAllStatuses(Config, Inventory)
                    .Any(s => s.Id is "apache" or "nginx" or "php" && s.State == "running");
                if (runningWeb)
                {
                    ServiceManager.SyncPinnedPhpWorkers(Paths, Config, Inventory);
                }
            });

            RefreshAllUiState();
            ShowToast($"Updated PHP version for {domain}.", "ok");
        }
        catch (Exception ex)
        {
            ShowToast(ex.Message, "err");
        }
    }

    [RelayCommand]
    private void InspectSiteVhosts(string? domain)
    {
        if (string.IsNullOrWhiteSpace(domain)) return;
        var vhosts = VhostGenerator.ReadSiteVhosts(Paths, domain);
        VhostModalDomain = vhosts.Domain;
        VhostModalApacheConf = string.IsNullOrWhiteSpace(vhosts.ApacheConf) ? "(No Apache config generated yet — click Regenerate Vhosts)" : vhosts.ApacheConf;
        VhostModalNginxConf = string.IsNullOrWhiteSpace(vhosts.NginxConf) ? "(No Nginx config generated yet — click Regenerate Vhosts)" : vhosts.NginxConf;
        VhostModalTab = Config.ActiveWebServer == "nginx" ? "nginx" : "apache";
        OnPropertyChanged(nameof(VhostModalActiveConf));
        IsVhostModalOpen = true;
    }

    [RelayCommand]
    private void SelectVhostTab(string? tab)
    {
        if (tab is "apache" or "nginx") VhostModalTab = tab;
    }

    [RelayCommand]
    private void CloseVhostModal() => IsVhostModalOpen = false;
}
