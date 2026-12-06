using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;

namespace Mobdea.App.Converters;

public sealed class BoolToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var flag = value is true;
        if (string.Equals(parameter as string, "invert", StringComparison.OrdinalIgnoreCase)) flag = !flag;
        return flag ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is Visibility.Visible;
}

public sealed class InverseBoolConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value is not true;
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => value is not true;
}

public sealed class NullToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var visible = value is not null && !(value is string s && string.IsNullOrWhiteSpace(s));
        if (string.Equals(parameter as string, "invert", StringComparison.OrdinalIgnoreCase)) visible = !visible;
        return visible ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Binding.DoNothing;
}

public sealed class EnumToBoolConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is null || parameter is null) return false;
        return string.Equals(value.ToString(), parameter.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is true && parameter is not null)
        {
            var target = Nullable.GetUnderlyingType(targetType) ?? targetType;
            if (target.IsEnum)
            {
                return Enum.Parse(target, parameter.ToString()!, ignoreCase: true);
            }
        }
        return Binding.DoNothing;
    }
}

public sealed class BytesConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is null) return "—";
        var bytes = System.Convert.ToInt64(value, CultureInfo.InvariantCulture);
        if (bytes <= 0) return "—";
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double size = bytes;
        var unit = 0;
        while (size >= 1024 && unit < units.Length - 1)
        {
            size /= 1024;
            unit++;
        }
        return $"{size:0.#} {units[unit]}";
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Binding.DoNothing;
}

public sealed class DurationConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is null) return "00:00";
        var seconds = System.Convert.ToDouble(value, CultureInfo.InvariantCulture);
        if (double.IsNaN(seconds) || double.IsInfinity(seconds) || seconds < 0) seconds = 0;
        var span = TimeSpan.FromSeconds(seconds);
        return span.TotalHours >= 1
            ? span.ToString(@"h\:mm\:ss")
            : span.ToString(@"mm\:ss");
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Binding.DoNothing;
}

public sealed class PercentConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is null) return "0%";
        var fraction = System.Convert.ToDouble(value, CultureInfo.InvariantCulture);
        return $"{fraction * 100:0}%";
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Binding.DoNothing;
}

public sealed class StatusBrushConverter : IValueConverter
{
    private static readonly SolidColorBrush Success = new(Color.FromRgb(0x3D, 0xDC, 0x97));
    private static readonly SolidColorBrush Warning = new(Color.FromRgb(0xFF, 0xB0, 0x20));
    private static readonly SolidColorBrush Danger = new(Color.FromRgb(0xFF, 0x5C, 0x7A));
    private static readonly SolidColorBrush Muted = new(Color.FromRgb(0x69, 0x75, 0x8C));
    private static readonly SolidColorBrush Cyan = new(Color.FromRgb(0x00, 0xF5, 0xD4));

    static StatusBrushConverter()
    {
        Success.Freeze();
        Warning.Freeze();
        Danger.Freeze();
        Muted.Freeze();
        Cyan.Freeze();
    }

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var text = value?.ToString() ?? "";
        if (text.Contains("Ok", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("Healthy", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("Installed", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("Success", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("Ready", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("UpToDate", StringComparison.OrdinalIgnoreCase))
            return Success;
        if (text.Contains("Warning", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("Attention", StringComparison.OrdinalIgnoreCase))
            return Warning;
        if (text.Contains("Error", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("Broken", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("Failed", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("Missing", StringComparison.OrdinalIgnoreCase))
            return Danger;
        if (text.Contains("Info", StringComparison.OrdinalIgnoreCase)) return Cyan;
        return Muted;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Binding.DoNothing;
}

public sealed class BoolToBrushConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value is true
            ? new SolidColorBrush(Color.FromRgb(0x3D, 0xDC, 0x97))
            : new SolidColorBrush(Color.FromRgb(0x69, 0x75, 0x8C));
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Binding.DoNothing;
}

public sealed class CountToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var count = value is int i ? i : 0;
        var invert = string.Equals(parameter as string, "invert", StringComparison.OrdinalIgnoreCase);
        return (count > 0) != invert ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Binding.DoNothing;
}

public sealed class EqualityToBoolConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        string.Equals(value?.ToString(), parameter?.ToString(), StringComparison.OrdinalIgnoreCase);

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        Binding.DoNothing;
}
