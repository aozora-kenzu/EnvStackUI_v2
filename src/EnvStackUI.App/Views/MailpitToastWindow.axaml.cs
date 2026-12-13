using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using EnvStackUI.Core.Monitoring;

namespace EnvStackUI.App.Views;

/// <summary>
/// Jendela popup frameless di pojok kanan bawah saat Mailpit menerima email pengembangan lokal baru.
/// </summary>
public sealed partial class MailpitToastWindow : Window
{
    private readonly Action<string> _onOpenUrl;
    private readonly DispatcherTimer _hideTimer;
    private string _currentUrl = string.Empty;
    private bool _hovered;

    public MailpitToastWindow() : this(static _ => { })
    {
    }

    public MailpitToastWindow(Action<string> onOpenUrl)
    {
        InitializeComponent();
        _onOpenUrl = onOpenUrl;
        _hideTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };
        _hideTimer.Tick += (_, _) =>
        {
            _hideTimer.Stop();
            if (!_hovered) Hide();
        };
    }

    public void ShowNotification(MailpitNotification notif)
    {
        _currentUrl = notif.Url;
        SenderText.Text = string.IsNullOrWhiteSpace(notif.FromName)
            ? (string.IsNullOrWhiteSpace(notif.FromAddress) ? "Mailpit" : notif.FromAddress)
            : $"{notif.FromName} <{notif.FromAddress}>";
        SubjectText.Text = string.IsNullOrWhiteSpace(notif.Subject) ? "(No Subject)" : notif.Subject;
        SnippetText.Text = string.IsNullOrWhiteSpace(notif.Snippet) ? notif.Url : notif.Snippet;
        UnreadText.Text = notif.Unread.ToString();
        UnreadBadge.IsVisible = notif.Unread > 0;

        PositionBottomRight();
        Show();
        _hideTimer.Stop();
        _hideTimer.Start();
    }

    private void PositionBottomRight()
    {
        var screen = Screens?.Primary;
        if (screen is null) return;
        var area = screen.WorkingArea;
        var scale = screen.Scaling;
        var margin = (int)(14 * scale);
        var physW = (int)(Width * scale);
        var physH = (int)(Height * scale);
        Position = new PixelPoint(area.Right - physW - margin, area.Bottom - physH - margin);
    }

    private void OnToastClicked(object? sender, PointerPressedEventArgs e)
    {
        if (!string.IsNullOrWhiteSpace(_currentUrl))
        {
            _onOpenUrl(_currentUrl);
        }
        _hideTimer.Stop();
        Hide();
    }

    private void OnCloseClicked(object? sender, RoutedEventArgs e)
    {
        e.Handled = true;
        _hideTimer.Stop();
        Hide();
    }

    private void OnToastPointerEntered(object? sender, PointerEventArgs e)
    {
        _hovered = true;
        _hideTimer.Stop();
    }

    private void OnToastPointerExited(object? sender, PointerEventArgs e)
    {
        _hovered = false;
        _hideTimer.Start();
    }
}
