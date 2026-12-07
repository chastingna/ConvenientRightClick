using System.Globalization;
using System.Windows.Data;

namespace ConvenientRightClick.Settings;

/// <summary>把窗口高度换算成底部参数面板的高度**下限或上限**。
///
/// 为什么需要它：底部的参数面板在 Auto 行里按内容自适应高度，于是两头都会出问题：
///
///   · **内容多 / 窗口矮** → 面板长得比窗口还高，被裁掉的部分（尤其是最下面那排
///     「保存并应用」按钮）既看不见也点不到 → 需要**上限**；
///   · **内容少**（例如「配置」面板里只有一条存档、「设置」面板只有两个勾选）
///     → 面板只有一百多像素高，预览区把剩下的全吃掉，看起来就是
///     「预览框巨大而空、下面挤成一条」 → 需要**下限**。
///
/// 上下限都由窗口高度算出，避免出现 MinHeight &gt; MaxHeight 这种自相矛盾的组合。
/// 预留量通过 `ConverterParameter` 指定：上限用 270（预览区下限 + 边距），
/// 下限用 400（给预览留够，但把多出来的空间分给面板）。</summary>
public sealed class PanelMaxHeightConverter : IValueConverter
{
    /// <summary>默认预留量（未通过 ConverterParameter 指定时使用）。</summary>
    public double Reserve { get; set; } = 270;

    /// <summary>面板的最小可用高度，避免窗口极小时被压成 0。</summary>
    public double Minimum { get; set; } = 140;

    /// <summary>窗口高度 → 面板高度上限/下限。</summary>
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)   // 换算面板高度 //
    {
        double windowHeight = value is double d && !double.IsNaN(d) ? d : 0;
        double reserve = Reserve;
        if (parameter is string text
            && double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out double custom))
        {
            reserve = custom;
        }
        return Math.Max(Minimum, windowHeight - reserve);
    }

    /// <summary>不支持反向转换。</summary>
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)   // 不支持反向 //
        => throw new NotSupportedException();
}
