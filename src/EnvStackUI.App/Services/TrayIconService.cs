using Avalonia;
using Avalonia.Controls;
using Avalonia.Platform;

namespace EnvStackUI.App.Services;

/// <summary>
/// Mengelola System Tray icon &amp; menu konteks (Show, Start/Restart/Stop All, Terminal, www Root, About, Quit)
/// serta mendaftarkannya secara resmi ke Avalonia Application via TrayIcon.SetIcons.
/// </summary>
public sealed class TrayIconService : IDisposable
{
    private Application? _app;
    private TrayIcon? _trayIcon;

    public void Initialize(
        Application app,
        Action onShow,
        Action onStartAll,
        Action onRestartAll,
        Action onStopAll,
        Action onOpenTerminal,
        Action onOpenWww,
        Action onOpenAbout,
        Action onQuit)
    {
        _app = app;
        var icon = LoadTrayWindowIcon();

        var menu = new NativeMenu();

        var showItem = new NativeMenuItem("Show EnvStackUI");
        showItem.Click += (_, _) => onShow();
        menu.Add(showItem);

        menu.Add(new NativeMenuItemSeparator());

        var startItem = new NativeMenuItem("Start All Services");
        startItem.Click += (_, _) => onStartAll();
        menu.Add(startItem);

        var restartItem = new NativeMenuItem("Restart All Services");
        restartItem.Click += (_, _) => onRestartAll();
        menu.Add(restartItem);

        var stopItem = new NativeMenuItem("Stop All Services");
        stopItem.Click += (_, _) => onStopAll();
        menu.Add(stopItem);

        menu.Add(new NativeMenuItemSeparator());

        var termItem = new NativeMenuItem("Open Terminal");
        termItem.Click += (_, _) => onOpenTerminal();
        menu.Add(termItem);

        var wwwItem = new NativeMenuItem("Open www Root");
        wwwItem.Click += (_, _) => onOpenWww();
        menu.Add(wwwItem);

        menu.Add(new NativeMenuItemSeparator());

        var aboutItem = new NativeMenuItem("About / Check Updates");
        aboutItem.Click += (_, _) => onOpenAbout();
        menu.Add(aboutItem);

        var quitItem = new NativeMenuItem("Quit EnvStackUI");
        quitItem.Click += (_, _) => onQuit();
        menu.Add(quitItem);

        _trayIcon = new TrayIcon
        {
            ToolTipText = "EnvStackUI — Portable Local Web Stack",
            Icon = icon,
            Menu = menu,
            IsVisible = true
        };
        _trayIcon.Clicked += (_, _) => onShow();

        // Daftarkan TrayIcon ke Application agar Avalonia memanggil Shell_NotifyIconW di Windows System Tray
        TrayIcon.SetIcons(app, [_trayIcon]);
    }

    private static WindowIcon? LoadTrayWindowIcon()
    {
        string[] assetUris =
        [
            "avares://EnvStackUI/Assets/icon.ico",
            "avares://EnvStackUI/Assets/appicon.png"
        ];

        foreach (var uriText in assetUris)
        {
            try
            {
                var uri = new Uri(uriText);
                if (!AssetLoader.Exists(uri)) continue;
                using var stream = AssetLoader.Open(uri);
                using var ms = new MemoryStream();
                stream.CopyTo(ms);
                ms.Position = 0;
                return new WindowIcon(ms);
            }
            catch
            {
                // Coba fallback aset berikutnya
            }
        }

        return null;
    }

    public void Dispose()
    {
        if (_app is not null)
        {
            try { TrayIcon.SetIcons(_app, new TrayIcons()); } catch { }
            _app = null;
        }

        if (_trayIcon is not null)
        {
            _trayIcon.IsVisible = false;
            _trayIcon.Dispose();
            _trayIcon = null;
        }
    }
}
