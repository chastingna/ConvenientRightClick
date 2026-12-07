namespace ConvenientRightClick.Core;

/// <summary>单个扇区的几何描述：角度区间与内外半径，不包含任何样式信息。</summary>
public readonly struct SegmentShape
{
    /// <summary>所属扇区索引，便于渲染层回查配置。</summary>
    public int Index { get; init; }

    /// <summary>扇区起始角度（度）。</summary>
    public double StartAngle { get; init; }

    /// <summary>扇区扫过角度（度）。</summary>
    public double SweepAngle { get; init; }

    /// <summary>内半径。</summary>
    public double InnerRadius { get; init; }

    /// <summary>外半径。</summary>
    public double OuterRadius { get; init; }

    /// <summary>该扇区是否在当前布局中实际存在（部分圆弧布局下圈外的扇区为 false）。</summary>
    public bool IsActive { get; init; }

    /// <summary>扇区中心角度。</summary>
    public double CenterAngle => StartAngle + SweepAngle / 2.0;

    /// <summary>按给定角度区间构造一个有效扇区。</summary>
    public static SegmentShape Create(int index, double start, double sweep, double inner, double outer)   // 构造有效扇区 //
        => new()
        {
            Index = index,
            StartAngle = start,
            SweepAngle = sweep,
            InnerRadius = inner,
            OuterRadius = outer,
            IsActive = true,
        };

    /// <summary>构造一个不参与显示的占位扇区。</summary>
    public static SegmentShape Inactive(int index)                              // 构造占位扇区 //
        => new() { Index = index, IsActive = false };
}
