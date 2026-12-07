using System;
using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace ConvenientRightClick.Core;

/// <summary>扇区图标与文字的绘制 —— **预览与运行时共用这一处**。
///
/// 为什么单独抽出来：原先两个渲染器各写了一套画字代码
/// （预览 `WheelRenderer`、运行时 `WheelPainter`），
/// 预览那边做了宽度裁剪、运行时那边**一个约束都没有** ——
/// 结果同一个长标题在预览里是「运行chrome…」、在真实轮盘上直接冲出扇区。
/// 同一件事写两遍就一定会像这样分叉，所以宽度计算与裁剪现在只有一份。</summary>
public static class SegmentLabel
{
    /// <summary>图标与文字的字号。</summary>
    public const double GlyphSize = 18;
    public const double TextSize = 12;

    /// <summary>扇区在文字锚点处的可用宽度：径向环带与切向弦长取小。
    ///
    /// 只看环带是不够的 —— 扇区数多、外圈半径小时，**切向**才是真正的瓶颈：
    /// 扇区在中半径处的弦长是 2r·sin(扫角/2)，可能远小于环带宽度。</summary>
    public static double AvailableWidth(SegmentShape shape)                     // 文字可用宽度 //
    {
        double band = shape.OuterRadius - shape.InnerRadius;
        double midRadius = (shape.InnerRadius + shape.OuterRadius) / 2.0;
        double halfSweep = Math.Min(Math.Abs(shape.SweepAngle), 180.0) * Math.PI / 360.0;
        double chord = 2.0 * midRadius * Math.Sin(halfSweep);
        return Math.Max(16, Math.Min(band * 0.72, chord * 0.86));
    }

    /// <summary>绘制一个扇区的图标与文字（文字超宽时按实测宽度裁成「前缀…」）。</summary>
    public static void Draw(DrawingContext dc, string glyph, string title, Brush brush,
                            SegmentShape shape, Point center)               // 绘制扇区文字与图标 //
    {
        if (string.IsNullOrWhiteSpace(glyph) && string.IsNullOrWhiteSpace(title)) return;

        var typeface = TypefaceOf();
        var anchor = Anchor(shape, center);

        // 先按可用宽度裁好，再画 —— 画的宽度永远不会超过扇区。
        string text = FitToWidth(title, typeface, TextSize, AvailableWidth(shape));

        if (!string.IsNullOrEmpty(glyph))
        {
            var g = new FormattedText(glyph, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                typeface, GlyphSize, brush, 1.0);
            dc.DrawText(g, new Point(anchor.X - g.Width / 2, anchor.Y - g.Height - 2));
            if (text.Length > 0)
            {
                // 不设 MaxTextWidth：文字已裁到放得下，设了反而可能因边界触发折行。
                var t = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                    typeface, TextSize, brush, 1.0);
                dc.DrawText(t, new Point(anchor.X - t.Width / 2, anchor.Y + 2));
            }
        }
        else if (text.Length > 0)
        {
            var t = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                typeface, TextSize, brush, 1.0);
            dc.DrawText(t, new Point(anchor.X - t.Width / 2, anchor.Y - t.Height / 2));
        }
    }

    /// <summary>扇区文字的锚点：中心角方向、内外半径的中值处。</summary>
    public static Point Anchor(SegmentShape shape, Point center)                // 文字锚点 //
    {
        double midDeg = shape.StartAngle + shape.SweepAngle / 2.0;
        double rad = midDeg * Math.PI / 180.0;
        double r = (shape.InnerRadius + shape.OuterRadius) / 2.0;
        return new Point(center.X + r * Math.Cos(rad), center.Y + r * Math.Sin(rad));
    }

    /// <summary>把文字裁进指定宽度，超出部分用省略号代替（按实测宽度逐字回退）。</summary>
    public static string FitToWidth(string text, Typeface typeface, double fontSize, double maxWidth)   // 按宽度裁剪文字 //
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;
        if (MeasureWidth(text, typeface, fontSize) <= maxWidth) return text;

        const string ellipsis = "…";
        double ellipsisWidth = MeasureWidth(ellipsis, typeface, fontSize);

        for (int len = text.Length - 1; len >= 1; len--)
        {
            // 不要把代理对（emoji 等）从中间切开。
            int cut = len;
            if (char.IsHighSurrogate(text[cut - 1])) cut--;
            if (cut <= 0) break;

            string candidate = text[..cut];
            if (MeasureWidth(candidate, typeface, fontSize) + ellipsisWidth <= maxWidth)
            {
                return candidate + ellipsis;
            }
        }

        return ellipsis;    // 连一个字都放不下
    }

    /// <summary>测量一段文字在当前字体下的渲染宽度。</summary>
    public static double MeasureWidth(string text, Typeface typeface, double fontSize)   // 测量文字宽度 //
        => text.Length == 0
            ? 0
            : new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                typeface, fontSize, Brushes.Transparent, 1.0).Width;

    /// <summary>扇区文字用的字体。</summary>
    public static Typeface TypefaceOf()                                        // 扇区文字字体 //
        => new(new FontFamily("Microsoft YaHei UI"), FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
}
