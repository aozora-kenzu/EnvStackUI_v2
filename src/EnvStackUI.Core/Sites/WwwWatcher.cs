namespace EnvStackUI.Core.Sites;

/// <summary>
/// Memantau perubahan folder proyek pada direktori www/ secara real-time dengan debounce.
/// </summary>
public sealed class WwwWatcher : IDisposable
{
    private readonly FileSystemWatcher? _watcher;
    private readonly Action _onChanged;
    private Timer? _debounceTimer;
    private readonly object _sync = new();
    private bool _disposed;

    public WwwWatcher(string wwwRoot, Action onChanged)
    {
        _onChanged = onChanged;
        try
        {
            Directory.CreateDirectory(wwwRoot);
            _watcher = new FileSystemWatcher(wwwRoot)
            {
                IncludeSubdirectories = false,
                NotifyFilter = NotifyFilters.DirectoryName | NotifyFilters.FileName | NotifyFilters.LastWrite,
                EnableRaisingEvents = true
            };
            _watcher.Created += OnFsEvent;
            _watcher.Deleted += OnFsEvent;
            _watcher.Renamed += OnFsEvent;
        }
        catch
        {
            _watcher = null;
        }
    }

    private void OnFsEvent(object sender, FileSystemEventArgs e)
    {
        lock (_sync)
        {
            if (_disposed) return;
            _debounceTimer?.Dispose();
            _debounceTimer = new Timer(_ =>
            {
                try { _onChanged(); } catch { }
            }, null, 300, Timeout.Infinite);
        }
    }

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed) return;
            _disposed = true;
            _debounceTimer?.Dispose();
            _debounceTimer = null;
        }

        if (_watcher is not null)
        {
            _watcher.EnableRaisingEvents = false;
            _watcher.Dispose();
        }
    }
}
