using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using WinBurnLab.Models;
using WinBurnLab.ViewModels;

namespace WinBurnLab.Converters;

public sealed class BoolToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        bool flag = value is true;
        if (parameter is string s && s.Equals("Invert", StringComparison.OrdinalIgnoreCase))
        {
            flag = !flag;
        }
        return flag ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        bool visible = value is Visibility.Visible;
        if (parameter is string s && s.Equals("Invert", StringComparison.OrdinalIgnoreCase))
        {
            visible = !visible;
        }
        return visible;
    }
}

public sealed class InverseBoolConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is not true;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is not true;
}

public sealed class StatusToneToBrushConverter : IValueConverter
{
    private static readonly SolidColorBrush IdleBrush = CreateFrozen(0x8B, 0x94, 0x9E);
    private static readonly SolidColorBrush RunningBrush = CreateFrozen(0x38, 0xBD, 0xF8);
    private static readonly SolidColorBrush SuccessBrush = CreateFrozen(0x22, 0xC5, 0x5E);
    private static readonly SolidColorBrush WarningBrush = CreateFrozen(0xF5, 0x9E, 0x0B);
    private static readonly SolidColorBrush DangerBrush = CreateFrozen(0xEF, 0x44, 0x44);

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is StatusTone tone
            ? tone switch
            {
                StatusTone.Running => RunningBrush,
                StatusTone.Success => SuccessBrush,
                StatusTone.Warning => WarningBrush,
                StatusTone.Danger => DangerBrush,
                _ => IdleBrush
            }
            : IdleBrush;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Binding.DoNothing;

    private static SolidColorBrush CreateFrozen(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }
}

public sealed class StatusToneToBackgroundBrushConverter : IValueConverter
{
    private static readonly SolidColorBrush IdleBg = CreateFrozen(0x28, 0x8B, 0x94, 0x9E);
    private static readonly SolidColorBrush RunningBg = CreateFrozen(0x28, 0x38, 0xBD, 0xF8);
    private static readonly SolidColorBrush SuccessBg = CreateFrozen(0x28, 0x22, 0xC5, 0x5E);
    private static readonly SolidColorBrush WarningBg = CreateFrozen(0x2E, 0xF5, 0x9E, 0x0B);
    private static readonly SolidColorBrush DangerBg = CreateFrozen(0x2E, 0xEF, 0x44, 0x44);

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is StatusTone tone
            ? tone switch
            {
                StatusTone.Running => RunningBg,
                StatusTone.Success => SuccessBg,
                StatusTone.Warning => WarningBg,
                StatusTone.Danger => DangerBg,
                _ => IdleBg
            }
            : IdleBg;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Binding.DoNothing;

    private static SolidColorBrush CreateFrozen(byte a, byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }
}

public sealed class RamErrorCountToBrushConverter : IValueConverter
{
    private static readonly SolidColorBrush OkBrush = CreateFrozen(0x22, 0xC5, 0x5E);
    private static readonly SolidColorBrush ErrorBrush = CreateFrozen(0xEF, 0x44, 0x44);

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is long count && count > 0 ? ErrorBrush : OkBrush;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Binding.DoNothing;

    private static SolidColorBrush CreateFrozen(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }
}

public sealed class TempAvailabilityToBrushConverter : IValueConverter
{
    private static readonly SolidColorBrush AvailableBrush = CreateFrozen(0xF0, 0xF6, 0xFC);
    private static readonly SolidColorBrush UnavailableBrush = CreateFrozen(0x6E, 0x76, 0x81);

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is true ? AvailableBrush : UnavailableBrush;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Binding.DoNothing;

    private static SolidColorBrush CreateFrozen(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }
}

public sealed class SsdHealthStatusToBrushConverter : IValueConverter
{
    private static readonly SolidColorBrush HealthyBrush = CreateFrozen(0x22, 0xC5, 0x5E);
    private static readonly SolidColorBrush WarningBrush = CreateFrozen(0xF5, 0x9E, 0x0B);
    private static readonly SolidColorBrush CriticalBrush = CreateFrozen(0xEF, 0x44, 0x44);
    private static readonly SolidColorBrush UnknownBrush = CreateFrozen(0x8B, 0x94, 0x9E);

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is SsdHealthStatus status
            ? status switch
            {
                SsdHealthStatus.Healthy => HealthyBrush,
                SsdHealthStatus.Warning => WarningBrush,
                SsdHealthStatus.Critical => CriticalBrush,
                _ => UnknownBrush
            }
            : UnknownBrush;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Binding.DoNothing;

    private static SolidColorBrush CreateFrozen(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }
}

public sealed class SsdHealthStatusToBackgroundBrushConverter : IValueConverter
{
    private static readonly SolidColorBrush HealthyBg = CreateFrozen(0x1F, 0x22, 0xC5, 0x5E);
    private static readonly SolidColorBrush WarningBg = CreateFrozen(0x24, 0xF5, 0x9E, 0x0B);
    private static readonly SolidColorBrush CriticalBg = CreateFrozen(0x24, 0xEF, 0x44, 0x44);
    private static readonly SolidColorBrush UnknownBg = CreateFrozen(0x1F, 0x8B, 0x94, 0x9E);

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is SsdHealthStatus status
            ? status switch
            {
                SsdHealthStatus.Healthy => HealthyBg,
                SsdHealthStatus.Warning => WarningBg,
                SsdHealthStatus.Critical => CriticalBg,
                _ => UnknownBg
            }
            : UnknownBg;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Binding.DoNothing;

    private static SolidColorBrush CreateFrozen(byte a, byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }
}

public sealed class SsdErrorCountToBrushConverter : IValueConverter
{
    private static readonly SolidColorBrush OkBrush = CreateFrozen(0x22, 0xC5, 0x5E);
    private static readonly SolidColorBrush ErrorBrush = CreateFrozen(0xEF, 0x44, 0x44);
    private static readonly SolidColorBrush UnknownBrush = CreateFrozen(0x8B, 0x94, 0x9E);

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is long count
            ? (count > 0 ? ErrorBrush : OkBrush)
            : UnknownBrush;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Binding.DoNothing;

    private static SolidColorBrush CreateFrozen(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }
}

public sealed class StorageMediaKindToBrushConverter : IValueConverter
{
    private static readonly SolidColorBrush SsdBrush = CreateFrozen(0x14, 0xB8, 0xA6);
    private static readonly SolidColorBrush HddBrush = CreateFrozen(0x60, 0xA5, 0xFA);
    private static readonly SolidColorBrush UnknownBrush = CreateFrozen(0x8B, 0x94, 0x9E);

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is StorageMediaKind kind
            ? kind switch
            {
                StorageMediaKind.Ssd => SsdBrush,
                StorageMediaKind.Hdd => HddBrush,
                _ => UnknownBrush
            }
            : UnknownBrush;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Binding.DoNothing;

    private static SolidColorBrush CreateFrozen(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromRgb(r, g, b));
        brush.Freeze();
        return brush;
    }
}

public sealed class StorageMediaKindToBackgroundBrushConverter : IValueConverter
{
    private static readonly SolidColorBrush SsdBg = CreateFrozen(0x1F, 0x14, 0xB8, 0xA6);
    private static readonly SolidColorBrush HddBg = CreateFrozen(0x1F, 0x60, 0xA5, 0xFA);
    private static readonly SolidColorBrush UnknownBg = CreateFrozen(0x1F, 0x8B, 0x94, 0x9E);

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is StorageMediaKind kind
            ? kind switch
            {
                StorageMediaKind.Ssd => SsdBg,
                StorageMediaKind.Hdd => HddBg,
                _ => UnknownBg
            }
            : UnknownBg;

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Binding.DoNothing;

    private static SolidColorBrush CreateFrozen(byte a, byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }
}
