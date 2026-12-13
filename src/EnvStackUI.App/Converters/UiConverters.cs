using System.Globalization;
using Avalonia.Data.Converters;
using Avalonia.Media;

namespace EnvStackUI.App.Converters;

/// <summary>
/// Kumpulan value converter ringan untuk binding XAML (perbandingan route, visibilitas teks, dan warna hex).
/// </summary>
public static class UiConverters
{
    public static readonly IValueConverter EqualsParam = new EqualsParamConverter();
    public static readonly IValueConverter NotEmptyToBool = new FuncValueConverter<string?, bool>(s => !string.IsNullOrWhiteSpace(s));
    public static readonly IValueConverter IntPositiveToBool = new FuncValueConverter<int, bool>(n => n > 0);
    public static readonly IValueConverter IntZeroToBool = new FuncValueConverter<int, bool>(n => n == 0);
    public static readonly IValueConverter HexToBrush = new FuncValueConverter<string?, IBrush>(hex =>
    {
        if (string.IsNullOrWhiteSpace(hex)) return new SolidColorBrush(Color.Parse("#8b949e"));
        try { return new SolidColorBrush(Color.Parse(hex)); }
        catch { return new SolidColorBrush(Color.Parse("#8b949e")); }
    });

    private sealed class EqualsParamConverter : IValueConverter
    {
        public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
            => string.Equals(value?.ToString(), parameter?.ToString(), StringComparison.OrdinalIgnoreCase);

        public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
            => throw new NotSupportedException();
    }
}
