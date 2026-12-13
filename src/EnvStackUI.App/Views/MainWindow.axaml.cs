using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using EnvStackUI.App.Services;
using EnvStackUI.App.ViewModels;

namespace EnvStackUI.App.Views;

/// <summary>
/// Jendela utama frameless EnvStackUI dengan custom titlebar, shortcut keyboard,
/// dialog pemilih folder/berkas Avalonia StorageProvider, dan persistensi posisi jendela.
/// </summary>
public sealed partial class MainWindow : Window
{
    private readonly MainWindowViewModel _vm = null!;
    private bool _forceExit;
    private PixelPoint? _lastNormalPosition;
    private Size? _lastNormalSize;

    /// <summary>Konstruktor tanpa parameter untuk XAML designer/runtime loader Avalonia.</summary>
    public MainWindow()
    {
        InitializeComponent();
    }

    public MainWindow(MainWindowViewModel vm)
    {
        InitializeComponent();
        _vm = vm;
        DataContext = vm;

        WindowStateService.ApplySavedState(this, vm.Paths);
        UpdateSidebarWidth();

        vm.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(MainWindowViewModel.SidebarCollapsed))
                UpdateSidebarWidth();
            else if (args.PropertyName == nameof(MainWindowViewModel.IsPaletteOpen) && vm.IsPaletteOpen)
                ModalOverlays.FocusPaletteSearch();
        };

        vm.ApplyFontSizeAction = size => FontSize = size;

        vm.CopyToClipboardAsync = async text =>
        {
            if (Clipboard is not null)
                await Clipboard.SetTextAsync(text);
        };

        vm.PickDirectoryAsync = async title =>
        {
            var result = await StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
            {
                Title = title,
                AllowMultiple = false
            });
            return result.FirstOrDefault()?.TryGetLocalPath();
        };

        vm.PickFileAsync = async (title, extensions) =>
        {
            var patterns = extensions.Select(ext => $"*.{ext.TrimStart('.')}").ToArray();
            var result = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
            {
                Title = title,
                AllowMultiple = false,
                FileTypeFilter =
                [
                    new FilePickerFileType(title) { Patterns = patterns },
                    FilePickerFileTypes.All
                ]
            });
            return result.FirstOrDefault()?.TryGetLocalPath();
        };

        Opened += (_, _) => _vm.OnWindowReady();
        PositionChanged += (_, _) => TrackNormalBounds();
        SizeChanged += (_, _) => TrackNormalBounds();
        Closing += OnWindowClosing;
        KeyDown += OnWindowKeyDown;
    }

    public void ForceExit()
    {
        _forceExit = true;
        WindowStateService.SaveCurrentState(this, _vm.Paths, _lastNormalPosition, _lastNormalSize);
    }

    private void TrackNormalBounds()
    {
        if (WindowState == WindowState.Normal)
        {
            _lastNormalPosition = Position;
            if (!double.IsNaN(Width) && !double.IsNaN(Height))
            {
                _lastNormalSize = new Size(Width, Height);
            }
        }
    }

    private void UpdateSidebarWidth()
    {
        if (SidebarPanel is not null)
        {
            SidebarPanel.Width = _vm.SidebarCollapsed ? 54 : 228;
        }
    }

    private void OnWindowClosing(object? sender, WindowClosingEventArgs e)
    {
        WindowStateService.SaveCurrentState(this, _vm.Paths, _lastNormalPosition, _lastNormalSize);

        if (!_forceExit && _vm.Config.MinimizeToTray)
        {
            e.Cancel = true;
            Hide();
            return;
        }

        if (!_forceExit)
        {
            e.Cancel = true;
            Hide();
            _vm.RequestAppExitAction?.Invoke();
        }
    }

    private void OnTitleBarPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        if (e.ClickCount == 2)
        {
            ToggleMaximizeRestore();
            return;
        }
        BeginMoveDrag(e);
    }

    private void OnMinimizeClick(object? sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void OnMaximizeRestoreClick(object? sender, RoutedEventArgs e) => ToggleMaximizeRestore();

    private void ToggleMaximizeRestore()
    {
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e) => Close();

    private void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            if (_vm.CloseTopmostModalIfAny())
            {
                e.Handled = true;
            }
            return;
        }

        if (e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            switch (e.Key)
            {
                case Key.K:
                    if (_vm.IsPaletteOpen) _vm.CloseCommandPaletteCommand.Execute(null);
                    else _vm.OpenCommandPalette();
                    e.Handled = true;
                    break;
                case Key.B:
                    _vm.ToggleSidebarCommand.Execute(null);
                    e.Handled = true;
                    break;
                case Key.J:
                    _vm.ToggleBottomLogsCommand.Execute(null);
                    e.Handled = true;
                    break;
            }
        }
        else if (e.Key == Key.Enter && _vm.IsPaletteOpen)
        {
            _vm.RunPaletteCommandCommand.Execute(null);
            e.Handled = true;
        }
    }
}
