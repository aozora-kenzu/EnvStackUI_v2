using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Platform;
using Avalonia.Threading;
using EnvStackUI.App.Services;
using EnvStackUI.App.ViewModels;
using EnvStackUI.App.Views;
using EnvStackUI.Core.Packages;

namespace EnvStackUI.App;

public sealed partial class App : Application
{
    private TrayIconService? _trayService;
    private MailpitToastWindow? _mailpitToastWindow;
    private int _quitStarted;

    public override void Initialize()
    {
        AvaloniaXamlLoader.Load(this);

        // Suplai font embedded IoskeleyMono ke generator tema Adminer
        AdminerManager.EmbeddedFontProvider = fileName =>
        {
            try
            {
                var uri = new Uri($"avares://EnvStackUI/Assets/Fonts/{fileName}");
                if (!AssetLoader.Exists(uri)) return null;
                using var stream = AssetLoader.Open(uri);
                using var ms = new MemoryStream();
                stream.CopyTo(ms);
                return ms.ToArray();
            }
            catch
            {
                return null;
            }
        };
    }

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;

            var vm = new MainWindowViewModel();
            var mainWindow = new MainWindow(vm);
            desktop.MainWindow = mainWindow;

            void ShowMainWindow()
            {
                Dispatcher.UIThread.Post(() =>
                {
                    if (!mainWindow.IsVisible)
                        mainWindow.Show();
                    if (mainWindow.WindowState == WindowState.Minimized)
                        mainWindow.WindowState = WindowState.Normal;
                    mainWindow.Topmost = true;
                    mainWindow.Activate();
                    mainWindow.Topmost = false;
                });
            }

            void QuitApp()
            {
                if (Interlocked.Exchange(ref _quitStarted, 1) != 0) return;

                Dispatcher.UIThread.Post(async () =>
                {
                    mainWindow.ForceExit();
                    mainWindow.Hide();
                    _mailpitToastWindow?.Close();
                    _trayService?.Dispose();
                    _trayService = null;

                    await Task.Run(() =>
                    {
                        vm.ShutdownAllServices();
                        vm.Dispose();
                    });

                    desktop.Shutdown();
                });
            }

            vm.RequestAppExitAction = QuitApp;
            vm.ShowMailpitToastAction = notif =>
            {
                _mailpitToastWindow ??= new MailpitToastWindow(url => vm.OpenExternalUrl(url));
                _mailpitToastWindow.ShowNotification(notif);
            };

            Program.SingleInstance?.StartListening(ShowMainWindow);

            _trayService = new TrayIconService();
            _trayService.Initialize(
                app: this,
                onShow: ShowMainWindow,
                onStartAll: () => Dispatcher.UIThread.Post(() => _ = vm.StartAllServicesAsync()),
                onRestartAll: () => Dispatcher.UIThread.Post(() => _ = vm.RestartAllServicesAsync()),
                onStopAll: () => Dispatcher.UIThread.Post(() => _ = vm.StopAllServicesAsync()),
                onOpenTerminal: () => Dispatcher.UIThread.Post(() => vm.OpenTerminal()),
                onOpenWww: () => Dispatcher.UIThread.Post(() => vm.OpenInExplorer(vm.ActiveWwwRoot)),
                onOpenAbout: () =>
                {
                    ShowMainWindow();
                    Dispatcher.UIThread.Post(vm.OpenAboutModal);
                },
                onQuit: QuitApp);

            desktop.Exit += (_, _) =>
            {
                _trayService?.Dispose();
                vm.ShutdownAllServices();
                vm.Dispose();
            };
        }

        base.OnFrameworkInitializationCompleted();
    }
}
