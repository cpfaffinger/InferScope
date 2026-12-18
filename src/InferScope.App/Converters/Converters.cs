using System.Collections;
using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using InferScope.Core.Models;

namespace InferScope.App.Converters;

/// <summary>bool → Visibility; ConverterParameter "invert" flips the logic.</summary>
public sealed class BoolToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var flag = value is true;
        if (parameter is string p && p.Equals("invert", StringComparison.OrdinalIgnoreCase))
        {
            flag = !flag;
        }

        return flag ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => value is Visibility.Visible;
}

/// <summary>Visible when the value is non-null / non-empty string / non-empty collection / non-zero number.</summary>
public sealed class HasValueToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var has = value switch
        {
            null => false,
            string s => !string.IsNullOrWhiteSpace(s),
            ICollection c => c.Count > 0,
            int i => i != 0,
            double d => d != 0,
            bool b => b,
            _ => true,
        };
        if (parameter is string p && p.Equals("invert", StringComparison.OrdinalIgnoreCase))
        {
            has = !has;
        }

        return has ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}

public sealed class InvertBoolConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value is not true;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => value is not true;
}

/// <summary>Maps a <see cref="ResultStatus"/> (or bool pass/fail) to a theme-friendly brush.</summary>
public sealed class StatusToBrushConverter : IValueConverter
{
    public static readonly SolidColorBrush Ok = Freeze(Color.FromRgb(0x2E, 0xA0, 0x43));
    public static readonly SolidColorBrush Fail = Freeze(Color.FromRgb(0xDA, 0x36, 0x33));
    public static readonly SolidColorBrush Warn = Freeze(Color.FromRgb(0xD2, 0x99, 0x22));
    public static readonly SolidColorBrush Running = Freeze(Color.FromRgb(0x4C, 0x8D, 0xFF));
    public static readonly SolidColorBrush Neutral = Freeze(Color.FromRgb(0x6E, 0x76, 0x81));

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value switch
    {
        ResultStatus.Succeeded => Ok,
        ResultStatus.Failed => Fail,
        ResultStatus.Cancelled => Warn,
        ResultStatus.Running => Running,
        true => Ok,
        false => Fail,
        _ => Neutral,
    };

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;

    private static SolidColorBrush Freeze(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }
}

/// <summary>Stable colour per capability group for badges.</summary>
public sealed class CapabilityGroupToBrushConverter : IValueConverter
{
    private static readonly Dictionary<string, SolidColorBrush> Brushes = new()
    {
        ["Text"] = Make(0x3B, 0x82, 0xF6),
        ["Input"] = Make(0x14, 0xB8, 0xA6),
        ["Media"] = Make(0xD9, 0x46, 0xEF),
        ["Audio"] = Make(0xF5, 0x9E, 0x0B),
        ["Vector"] = Make(0x84, 0xCC, 0x16),
        ["Safety"] = Make(0xEF, 0x44, 0x44),
    };

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is string group && Brushes.TryGetValue(group, out var brush) ? brush : StatusToBrushConverter.Neutral;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;

    private static SolidColorBrush Make(byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromArgb(0x40, r, g, b));
        brush.Freeze();
        return brush;
    }
}

/// <summary>Compares the bound value with the parameter (for radio-style toggles).</summary>
public sealed class EqualsConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        string.Equals(value?.ToString(), parameter?.ToString(), StringComparison.OrdinalIgnoreCase);

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is true ? parameter?.ToString() ?? Binding.DoNothing : Binding.DoNothing;
}
