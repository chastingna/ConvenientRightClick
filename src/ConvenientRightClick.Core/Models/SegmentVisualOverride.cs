namespace ConvenientRightClick.Core;

/// <summary>单个扇区的视觉覆盖项。字段为空表示回退到全局样式。</summary>
public sealed class SegmentVisualOverride
{
    /// <summary>该扇区专属填充色，null 表示跟随全局主色调。</summary>
    public ArgbColor? FillColor { get; set; }

    /// <summary>该扇区专属描边色，null 表示跟随全局文本色。</summary>
    public ArgbColor? StrokeColor { get; set; }

    /// <summary>该扇区专属文字色，null 表示跟随全局文本色。</summary>
    public ArgbColor? TextColor { get; set; }

    /// <summary>是否设置了任何覆盖项。</summary>
    public bool HasAny => FillColor != null || StrokeColor != null || TextColor != null;

    /// <summary>创建深拷贝。</summary>
    public SegmentVisualOverride Clone() => new()
    {
        FillColor = FillColor?.Clone(),
        StrokeColor = StrokeColor?.Clone(),
        TextColor = TextColor?.Clone(),
    };
}
