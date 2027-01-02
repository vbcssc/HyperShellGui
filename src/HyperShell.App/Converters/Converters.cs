using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using HyperShell.App.ViewModels;
using HyperShell.Contracts;

namespace HyperShell.App.Converters;

public sealed class StateBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var key = value is VmPowerState s ? s switch { VmPowerState.Running => "SuccessBrush", VmPowerState.Paused or VmPowerState.PausedCritical => "WarningBrush", VmPowerState.Saved or VmPowerState.SavedCritical => "AccentBrush", _ => "MutedBrush" } : "MutedBrush";
        return Application.Current.TryFindResource(key) as Brush ?? Brushes.Gray;
    }
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

public sealed class BytesConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is null) return "—"; long b = value is long l ? l : value is int i ? i : 0; if (b <= 0 && string.Equals(parameter as string, "zeroDash", StringComparison.Ordinal)) return "—"; return MainViewModel.FormatBytes(b);
    }
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

public sealed class ActivityBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    { var key = (value as string) switch { "SUCCESS" => "SuccessBrush", "ERROR" => "DangerBrush", "WARN" => "WarningBrush", _ => "AccentBrush" }; return Application.Current.TryFindResource(key) as Brush ?? Brushes.Gray; }
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

public sealed class BoolTextConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        bool b = value is bool x && x; var mode = parameter as string; if (mode == "onoff") return b ? "已启用" : "已停用"; if (mode == "connected") return b ? "已连接" : "未连接"; return b ? "是" : "否";
    }
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

public sealed class IsoTimeConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    { return DateTimeOffset.TryParse(value as string, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var t) ? t.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss") : (value as string ?? ""); }
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

public sealed class AllTrueConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture) => values.Length > 0 && values.All(v => v is bool b && b);
    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) => throw new NotSupportedException();
}

public sealed class NullToVisConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => string.IsNullOrWhiteSpace(value as string) ? Visibility.Collapsed : Visibility.Visible;
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

