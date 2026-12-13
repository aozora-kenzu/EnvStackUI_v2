using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using EnvStackUI.Core.Packages;
using EnvStackUI.Core.Scanning;

namespace EnvStackUI.App.ViewModels;

public sealed partial class ServiceRowViewModel : ObservableObject
{
    public string Id { get; init; } = string.Empty;
    public string Label { get; init; } = string.Empty;
    [ObservableProperty] private string _state = "stopped";
    [ObservableProperty] private int _port;
    [ObservableProperty] private int? _secondaryPort;
    [ObservableProperty] private int? _pid;
    [ObservableProperty] private string? _version;
    [ObservableProperty] private string? _source;
    [ObservableProperty] private bool _installed;
    [ObservableProperty] private string? _lastError;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private BinaryItem? _selectedBinary;

    public ObservableCollection<BinaryItem> AvailableBinaries { get; } = [];

    public bool IsRunning => State == "running";
    public bool IsStarting => State == "starting";
    public bool IsError => State == "error";
    public bool CanStart => Installed && !IsRunning && !IsBusy;
    public bool CanStop => (IsRunning || IsStarting) && !IsBusy;
    public bool CanRestart => IsRunning && !IsBusy;
    public bool HasMultipleOrAnyBinaries => AvailableBinaries.Count > 0;
    public bool IsPhp => Id == "php";
    public bool IsMysql => Id == "mysql";
    public bool IsPostgres => Id == "postgres";
    public bool IsDatabase => Id is "mysql" or "postgres";
    public bool IsMailpit => Id == "mailpit";
    public bool IsWebServer => Id is "apache" or "nginx";

    public string PortLabel => SecondaryPort.HasValue ? $":{Port} / :{SecondaryPort}" : $":{Port}";
    public string VersionDisplay => string.IsNullOrWhiteSpace(Version) ? "Not installed" : $"v{Version}";
    public string PidDisplay => Pid.HasValue ? $"PID {Pid}" : string.Empty;

    public string StateColorHex => State switch
    {
        "running" => "#3fb950",
        "starting" => "#d29922",
        "error" => "#f85149",
        _ => "#7d8590"
    };

    public string StateBadgeText => State switch
    {
        "running" => "RUNNING",
        "starting" => "STARTING",
        "error" => "ERROR",
        _ => "STOPPED"
    };

    partial void OnStateChanged(string value)
    {
        OnPropertyChanged(nameof(IsRunning));
        OnPropertyChanged(nameof(IsStarting));
        OnPropertyChanged(nameof(IsError));
        OnPropertyChanged(nameof(CanStart));
        OnPropertyChanged(nameof(CanStop));
        OnPropertyChanged(nameof(CanRestart));
        OnPropertyChanged(nameof(StateColorHex));
        OnPropertyChanged(nameof(StateBadgeText));
    }

    partial void OnIsBusyChanged(bool value)
    {
        OnPropertyChanged(nameof(CanStart));
        OnPropertyChanged(nameof(CanStop));
        OnPropertyChanged(nameof(CanRestart));
    }
}

public sealed class PhpPinOption
{
    public string? VersionId { get; init; }
    public string Label { get; init; } = string.Empty;
    public override string ToString() => Label;
}

public sealed partial class SiteRowViewModel : ObservableObject
{
    public string Name { get; init; } = string.Empty;
    public string Domain { get; init; } = string.Empty;
    public string FolderPath { get; init; } = string.Empty;
    public string DocRoot { get; init; } = string.Empty;
    public string Framework { get; init; } = "Static";
    public bool HasSsl { get; init; }
    public bool IsLinked { get; init; }
    public string HttpUrl { get; init; } = string.Empty;
    public string HttpsUrl { get; init; } = string.Empty;
    public string PreferredUrl { get; init; } = string.Empty;
    public int PhpCgiPort { get; init; } = 9000;
    public string? PinnedPhpVersionId { get; init; }
    public string? PinnedPhpLabel { get; init; }
    public string SuggestedDbName { get; init; } = "app";

    public ObservableCollection<PhpPinOption> PhpOptions { get; } = [];
    [ObservableProperty] private PhpPinOption? _selectedPhpOption;

    public string SslBadgeText => HasSsl ? "HTTPS" : "HTTP";
    public string SslColorHex => HasSsl ? "#3fb950" : "#8b949e";
    public string PhpPortHint => PinnedPhpVersionId is not null ? $":{PhpCgiPort}" : string.Empty;
}

public sealed partial class RuntimeCardViewModel : ObservableObject
{
    public string Kind { get; init; } = string.Empty;
    public string Label { get; init; } = string.Empty;
    [ObservableProperty] private BinaryItem? _selectedBinary;
    [ObservableProperty] private bool _inUserPath;
    [ObservableProperty] private bool _isTogglingPath;

    public ObservableCollection<BinaryItem> AvailableBinaries { get; } = [];

    public bool HasBinaries => AvailableBinaries.Count > 0;
    public string ActiveVersionBadge => SelectedBinary is null ? "Not installed" : $"{SelectedBinary.Version} ({SelectedBinary.Source})";
    public string ActiveBinDir => SelectedBinary?.BinDir ?? "Install via Packages or link external folder";
    public string PathButtonText => InUserPath ? "In PATH" : "Add PATH";

    partial void OnSelectedBinaryChanged(BinaryItem? value)
    {
        OnPropertyChanged(nameof(ActiveVersionBadge));
        OnPropertyChanged(nameof(ActiveBinDir));
    }

    partial void OnInUserPathChanged(bool value)
    {
        OnPropertyChanged(nameof(PathButtonText));
    }
}

public sealed partial class PackageCategoryTabViewModel : ObservableObject
{
    public string Id { get; init; } = string.Empty;
    public string Label { get; init; } = string.Empty;
    public string SourceHint { get; init; } = string.Empty;
    [ObservableProperty] private int _installedCount;
    [ObservableProperty] private bool _isActive;
}

public sealed partial class PackageFilterPillViewModel : ObservableObject
{
    public string Id { get; init; } = string.Empty;
    public string Label { get; init; } = string.Empty;
    [ObservableProperty] private bool _isActive;
}

public sealed partial class PackageItemViewModel : ObservableObject
{
    public OnlineVersionItem Item { get; init; } = new();
    [ObservableProperty] private bool _isInstalled;
    [ObservableProperty] private bool _isInstalling;
    [ObservableProperty] private bool _isExtracting;
    [ObservableProperty] private bool _isIndeterminateProgress;
    [ObservableProperty] private double _progressPercent;
    [ObservableProperty] private string _progressText = string.Empty;
    [ObservableProperty] private bool _isUninstalling;

    public string VariantDisplay => Item.Variant ?? string.Empty;
    public string SizeDisplay => Item.SizeLabel ?? "-";
    public bool ShowProgress => IsInstalling || IsExtracting;

    partial void OnIsInstallingChanged(bool value) => OnPropertyChanged(nameof(ShowProgress));
    partial void OnIsExtractingChanged(bool value) => OnPropertyChanged(nameof(ShowProgress));
}

public sealed partial class LogTabItemViewModel : ObservableObject
{
    public string Name { get; init; } = string.Empty;
    public long SizeBytes { get; init; }
    public bool Exists { get; init; }
    [ObservableProperty] private bool _isSelected;

    public string SizeLabel => SizeBytes > 0 ? $"{SizeBytes / 1024.0:F1}k" : "0k";
}

public sealed class ToastNotificationItem
{
    public Guid Id { get; } = Guid.NewGuid();
    public string Message { get; init; } = string.Empty;
    public string Kind { get; init; } = "ok"; // ok | err | info | warn

    public string AccentColorHex => Kind switch
    {
        "ok" => "#3fb950",
        "err" => "#f85149",
        "warn" => "#d29922",
        _ => "#58a6ff"
    };

    public string IconName => Kind switch
    {
        "ok" => "check-circle",
        "err" => "alert-circle",
        "warn" => "shield-alert",
        _ => "info"
    };
}

public sealed class PaletteCommandItem
{
    public string Id { get; init; } = string.Empty;
    public string Category { get; init; } = string.Empty;
    public string Label { get; init; } = string.Empty;
    public string? Hint { get; init; }
    public string IconName { get; init; } = "command";
    public Action Execute { get; init; } = static () => { };
}

public sealed partial class PhpExtensionRowViewModel : ObservableObject
{
    public string Name { get; init; } = string.Empty;
    public string DllName { get; init; } = string.Empty;
    public bool IsZend { get; init; }
    [ObservableProperty] private bool _enabled;

    public string TypeBadge => IsZend ? "ZEND" : "EXT";
}

public sealed partial class OptionalServiceChoiceViewModel : ObservableObject
{
    public string Id { get; init; } = string.Empty;
    public string Label { get; init; } = string.Empty;
    [ObservableProperty] private string _versionLabel = "Not installed";
    [ObservableProperty] private bool _isInstalled;
    [ObservableProperty] private bool _isChecked;
}
