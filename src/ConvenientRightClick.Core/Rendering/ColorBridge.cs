using System.Windows.Media;

namespace ConvenientRightClick.Core;

/// <summary>颜色与画刷转换工具，隔离 Core 与 WPF 的颜色类型差异。</summary>
public static class ColorBridge
{
    /// <summary>把 Core 的 ARGB 颜色转换为 WPF 颜色。</summary>
    public static Color ToColor(ArgbColor c)                                    // ARGB 模型转 WPF 颜色 //
        => Color.FromArgb(c.A, c.R, c.G, c.B);

    /// <summary>把 WPF 颜色转换为 Core 的 ARGB 模型。</summary>
    public static ArgbColor ToArgb(Color c)                                     // WPF 颜色转 ARGB 模型 //
        => new(c.A, c.R, c.G, c.B);

    /// <summary>创建冻结的纯色画刷，冻结后可跨线程与多次绘制复用。</summary>
    public static SolidColorBrush Brush(ArgbColor c)                            // 创建可复用的冻结画刷 //
    {
        var b = new SolidColorBrush(ToColor(c));
        b.Freeze();
        return b;
    }

    /// <summary>把颜色转换为 #AARRGGBB 文本，供设置界面文本框显示。</summary>
    public static string ToHex(ArgbColor c) => c.ToString();
}
