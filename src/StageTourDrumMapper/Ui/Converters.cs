using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;

namespace StageTourDrumMapper.Ui;

/// <summary>Fraction (0-1) → star GridLength. Parameter "rest" gives 1 - fraction.</summary>
public sealed class FractionToStarConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        double f = Math.Clamp(value is double d ? d : 0, 0, 1);
        if (parameter as string == "rest") f = 1 - f;
        return new GridLength(Math.Max(f, 0.0001), GridUnitType.Star);
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

public sealed class NonEmptyToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        string.IsNullOrEmpty(value as string) ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

public sealed class NullToVisibilityConverter : IValueConverter
{
    /// <summary>Visible when value is non-null; parameter "invert" flips it.</summary>
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        bool visible = value != null;
        if (parameter as string == "invert") visible = !visible;
        return visible ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

public sealed class BoolToMeterBrushConverter : IValueConverter
{
    static readonly Brush Pass = Frozen(Color.FromRgb(0x3D, 0xBE, 0x6B));
    static readonly Brush Fail = Frozen(Color.FromRgb(0x6B, 0x72, 0x80));

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value is true ? Pass : Fail;
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();

    internal static Brush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
}

public sealed class MonitorKindToBrushConverter : IValueConverter
{
    static readonly Brush Sent = BoolToMeterBrushConverter.Frozen(Color.FromRgb(0x23, 0x5C, 0x3A));
    static readonly Brush Below = BoolToMeterBrushConverter.Frozen(Color.FromRgb(0x5C, 0x4A, 0x1E));
    static readonly Brush Merged = BoolToMeterBrushConverter.Frozen(Color.FromRgb(0x2E, 0x3E, 0x5C));
    static readonly Brush Learn = BoolToMeterBrushConverter.Frozen(Color.FromRgb(0x1E, 0x55, 0x5C));
    static readonly Brush Other = BoolToMeterBrushConverter.Frozen(Color.FromRgb(0x33, 0x37, 0x3E));

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => (value as string) switch
    {
        "sent" => Sent, "below" => Below, "merged" => Merged, "learn" => Learn, _ => Other,
    };

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => throw new NotSupportedException();
}
