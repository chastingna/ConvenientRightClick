namespace ConvenientRightClick.Core;

/// <summary>轮盘的尺寸口径：**画布该留多大**只有一个算法。
///
/// 加二级扇区之前，这个公式在四处各写了一遍（Core 渲染器、运行时画师、运行时画布、
/// 设置界面预览），常量还各不相同（+8 / +6）。二级环会伸到一级外圈之外，
/// 四处只要漏改一处，二级扇区就会被画布裁掉 —— 所以这次收敛到本类。</summary>
public static class WheelMetrics
{
    /// <summary>画布在外圈之外额外留出的边距（像素）。</summary>
    public const double Padding = 8;

    /// <summary>全盘最大的几何半径：一级外圈与所有二级外圈里最大的那个。</summary>
    public static double MaxGeometryRadius(WheelConfig config)                   // 取最大几何半径 //
    {
        double max = config.Style.OuterRadius;
        foreach (var segment in config.Segments)
        {
            if (segment.Action.Kind != ActionKind.SubMenu) continue;
            if (segment.SubMenu is { } sub && sub.OuterRadius > max) max = sub.OuterRadius;
        }
        return max;
    }

    /// <summary>画布半径：最大几何半径叠加选中突出与描边，再留边距。</summary>
    public static double PanelRadius(WheelConfig config, double padding = Padding)   // 取画布半径 //
        => MaxGeometryRadius(config) * (1 + config.Style.SelectGrowRatio)
           + config.Style.StrokeWidth + padding;
}
