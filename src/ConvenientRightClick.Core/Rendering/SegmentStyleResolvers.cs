namespace ConvenientRightClick.Core;

/// <summary>把「选中混合比例」换算成扇区最终不透明度。
///
/// 语义（2026-09 重新定义）：
///   · 未选中扇区的不透明度 = 全局「扇区不透明度」（globalAlpha）；
///   · 选中扇区的不透明度 = 「选中不透明度」**绝对值**，不再被扇区不透明度缩放；
///   · 两者之间按选中过渡的混合比例缓动，因此切换选中是渐变而不是跳变。
///
/// 旧实现是「全局不透明度 × (1 − 衰减比例)」，选中扇区永远比未选中更淡；
/// 新语义下选中扇区可以更实、更淡或相同，完全由「选中不透明度」决定。</summary>
internal static class OpacityMix
{
    /// <summary>按混合比例求最终不透明度。</summary>
    public static double Resolve(WheelStyleConfig style, double globalAlpha, double mix)   // 求最终不透明度 //
    {
        double sector = Math.Clamp(globalAlpha, 0, 1);
        double selected = Math.Clamp(style.SelectOpacity, 0, 1);
        return sector + Math.Clamp(mix, 0, 1) * (selected - sector);
    }
}

/// <summary>统一配色：全盘扇区共用主色调，选中扇区用高亮色。这是默认方案。</summary>
public sealed class UniformStyleResolver : ISegmentStyleResolver
{
    /// <summary>样式方案标识。</summary>
    public SegmentStyleKind Kind => SegmentStyleKind.Uniform;

    /// <summary>解析扇区视觉参数。</summary>
    public SegmentVisual Resolve(WheelConfig config, int index, bool isSelected,
        double globalAlpha, double animatedAlpha)                               // 解析统一配色 //
    {
        var style = config.Style;
        var baseColor = isSelected ? style.HighlightColor : style.PrimaryColor;

        // 先叠加扇区级覆盖（若配置了），再做透明度缩放。
        var segment = index >= 0 && index < config.Segments.Count ? config.Segments[index] : null;
        var fill = segment?.Visual?.FillColor ?? baseColor;
        var text = segment?.Visual?.TextColor ?? style.TextColor;
        var stroke = segment?.Visual?.StrokeColor ?? style.TextColor;

        double alpha = OpacityMix.Resolve(style, globalAlpha, animatedAlpha);
        return new SegmentVisual
        {
            Fill = fill.ScaleAlpha(alpha),
            Stroke = stroke.ScaleAlpha(alpha * 0.35),
            Text = text.ScaleAlpha(alpha),
            GrowRatio = isSelected ? style.SelectGrowRatio : 0,
            Alpha = alpha,
        };
    }
}

/// <summary>交替配色：相邻扇区在两种亮度之间交替，扇区多时更容易分辨。</summary>
public sealed class AlternatingStyleResolver : ISegmentStyleResolver
{
    /// <summary>相邻扇区的亮度差异比例。</summary>
    public double Contrast { get; init; } = 0.35;

    /// <summary>样式方案标识。</summary>
    public SegmentStyleKind Kind => SegmentStyleKind.Alternating;

    /// <summary>解析扇区视觉参数，偶数索引提亮、奇数索引压暗。</summary>
    public SegmentVisual Resolve(WheelConfig config, int index, bool isSelected,
        double globalAlpha, double animatedAlpha)                               // 解析交替配色 //
    {
        var style = config.Style;
        var baseColor = isSelected ? style.HighlightColor : style.PrimaryColor;

        // 未选中时按奇偶交替调整亮度；选中扇区一律用高亮色，保证反馈明确。
        if (!isSelected)
        {
            double factor = index % 2 == 0 ? 1.0 + Contrast : 1.0 - Contrast;
            baseColor = ShiftBrightness(baseColor, factor);
        }

        var segment = index >= 0 && index < config.Segments.Count ? config.Segments[index] : null;
        var fill = segment?.Visual?.FillColor ?? baseColor;
        var text = segment?.Visual?.TextColor ?? style.TextColor;
        var stroke = segment?.Visual?.StrokeColor ?? style.TextColor;

        double alpha = OpacityMix.Resolve(style, globalAlpha, animatedAlpha);
        return new SegmentVisual
        {
            Fill = fill.ScaleAlpha(alpha),
            Stroke = stroke.ScaleAlpha(alpha * 0.35),
            Text = text.ScaleAlpha(alpha),
            GrowRatio = isSelected ? style.SelectGrowRatio : 0,
            Alpha = alpha,
        };
    }

    /// <summary>按比例提亮或压暗颜色，保持透明度不变。</summary>
    private static ArgbColor ShiftBrightness(ArgbColor color, double factor)    // 调整颜色亮度 //
    {
        byte Scale(byte v)
        {
            double r = v * factor;
            if (r < 0) r = 0;
            if (r > 255) r = 255;
            return (byte)Math.Round(r);
        }
        return new ArgbColor(color.A, Scale(color.R), Scale(color.G), Scale(color.B));
    }
}
