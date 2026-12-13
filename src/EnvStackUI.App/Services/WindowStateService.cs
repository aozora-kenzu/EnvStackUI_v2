using Avalonia;
using Avalonia.Controls;
using EnvStackUI.Core.Config;

namespace EnvStackUI.App.Services;

/// <summary>
/// Memulihkan dan menyimpan posisi, ukuran, serta state Maximized jendela ke data/window-state.json
/// dengan validasi koordinat terhadap monitor aktif agar jendela tidak pernah muncul di luar layar.
/// </summary>
public static class WindowStateService
{
    public static void ApplySavedState(Window window, PortablePaths paths)
    {
        var saved = ConfigStore.LoadWindowState(paths);
        if (saved is null)
        {
            window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            return;
        }

        var w = Math.Clamp(saved.Width, window.MinWidth, 3840);
        var h = Math.Clamp(saved.Height, window.MinHeight, 2160);
        window.Width = w;
        window.Height = h;

        if (saved.HasPosition && IsPositionVisibleOnAnyScreen(window, saved.X, saved.Y, (int)w, (int)h))
        {
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            window.Position = new PixelPoint(saved.X, saved.Y);
        }
        else
        {
            window.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }

        if (saved.IsMaximized)
        {
            window.WindowState = WindowState.Maximized;
        }
    }

    public static void SaveCurrentState(Window window, PortablePaths paths, PixelPoint? lastNormalPos, Size? lastNormalSize)
    {
        var isMax = window.WindowState == WindowState.Maximized;
        var pos = isMax && lastNormalPos.HasValue ? lastNormalPos.Value : window.Position;
        var size = isMax && lastNormalSize.HasValue ? lastNormalSize.Value : new Size(window.Width, window.Height);

        if (double.IsNaN(size.Width) || size.Width < window.MinWidth) size = new Size(1220, size.Height);
        if (double.IsNaN(size.Height) || size.Height < window.MinHeight) size = new Size(size.Width, 780);

        ConfigStore.SaveWindowState(paths, new WindowStateData
        {
            X = pos.X,
            Y = pos.Y,
            Width = Math.Round(size.Width),
            Height = Math.Round(size.Height),
            IsMaximized = isMax,
            HasPosition = true
        });
    }

    private static bool IsPositionVisibleOnAnyScreen(Window window, int x, int y, int width, int height)
    {
        try
        {
            var screens = window.Screens?.All;
            if (screens is null || screens.Count == 0) return false;

            var winRect = new PixelRect(x, y, Math.Max(200, width), Math.Max(120, height));
            foreach (var screen in screens)
            {
                var area = screen.WorkingArea;
                var intersect = area.Intersect(winRect);
                // Pastikan minimal area titlebar (120x40 px) terlihat di salah satu monitor aktif
                if (intersect.Width >= 120 && intersect.Height >= 40)
                {
                    return true;
                }
            }
            return false;
        }
        catch
        {
            return false;
        }
    }
}
