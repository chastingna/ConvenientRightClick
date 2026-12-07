using System.Globalization;
using System.Windows.Data;

namespace ConvenientRightClick.Settings;

/// <summary>把 0 到 1 的比例显示为百分比文本。</summary>
public sealed class PercentConverter : IValueConverter
{
    /// <summary>比例转百分比文本。</summary>
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)   // 比例转百分比文本 //
        => value is double d ? Math.Round(d * 100) + "%" : "0%";

    /// <summary>百分比文本转回比例，忽略无法解析的输入。</summary>
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)   // 百分比文本转比例 //
        => Binding.DoNothing;
}

/// <summary>把布尔值取反，用于「非暂停」这类绑定。</summary>
public sealed class InverseBoolConverter : IValueConverter
{
    /// <summary>布尔取反。</summary>
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)   // 布尔取反 //
        => value is bool b && !b;

    /// <summary>反向转换同样取反。</summary>
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)   // 反向布尔取反 //
        => value is bool b && !b;
}

/// <summary>字符串非空则为可见，用于占位提示。</summary>
public sealed class NotEmptyToVisibilityConverter : IValueConverter
{
    /// <summary>非空字符串转为可见。</summary>
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)   // 非空则可见 //
        => string.IsNullOrWhiteSpace(value as string)
            ? System.Windows.Visibility.Collapsed
            : System.Windows.Visibility.Visible;

    /// <summary>不支持反向转换。</summary>
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)   // 不支持反向转换 //
        => Binding.DoNothing;
}

/// <summary>布尔取反后转可见性（false → 可见）。</summary>
public sealed class InverseBoolToVisibilityConverter : IValueConverter
{
    /// <summary>false 可见、true 折叠。</summary>
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)   // 取反转可见性 //
        => value is bool b && b ? System.Windows.Visibility.Collapsed : System.Windows.Visibility.Visible;

    /// <summary>不支持反向转换。</summary>
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)   // 不支持反向转换 //
        => Binding.DoNothing;
}

/// <summary>布尔转透明度：false 时变淡（用于「收藏后垃圾桶不可删」的视觉提示）。</summary>
public sealed class EnabledToOpacityConverter : IValueConverter
{
    /// <summary>可用 → 1.0，不可用 → 0.3。</summary>
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)   // 可用性转透明度 //
        => value is bool b && b ? 1.0 : 0.3;

    /// <summary>不支持反向转换。</summary>
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)   // 不支持反向转换 //
        => Binding.DoNothing;
}
