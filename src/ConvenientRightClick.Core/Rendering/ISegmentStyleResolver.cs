namespace ConvenientRightClick.Core;

/// <summary>单个扇区解析后的视觉参数。渲染层只消费这个结构，不再自己推导颜色。</summary>
public readonly struct SegmentVisual
{
    /// <summary>填充色（已含最终透明度）。</summary>
    public ArgbColor Fill { get; init; }

    /// <summary>描边色（已含最终透明度）。</summary>
    public ArgbColor Stroke { get; init; }

    /// <summary>文字与图标颜色（已含最终透明度）。</summary>
    public ArgbColor Text { get; init; }

    /// <summary>该扇区相对外半径的扩大比例。</summary>
    public double GrowRatio { get; init; }

    /// <summary>该扇区不透明度比例。</summary>
    public double Alpha { get; init; }
}

/// <summary>扇区样式的解析契约：决定每个扇区用什么颜色、多大扩大量、多少透明度。
/// 新增配色方案只需实现本接口并在 SegmentStyleFactory 注册，渲染器无需改动。</summary>
public interface ISegmentStyleResolver
{
    /// <summary>样式方案标识。</summary>
    SegmentStyleKind Kind { get; }

    /// <summary>解析指定扇区在给定状态下的视觉参数。</summary>
    SegmentVisual Resolve(WheelConfig config, int index, bool isSelected, double globalAlpha, double animatedAlpha);
}
