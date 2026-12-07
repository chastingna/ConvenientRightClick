namespace ConvenientRightClick.Core;

/// <summary>二级扇区的几何计算：把「以父扇区中心线为轴对称铺开」这一条规则收敛到一处。
///
/// 规则：
///   · 父扇区的中心角 = 起始角 + 半个张角；
///   · 总张角 = 数量 × 单个角度，从中心角左右各分一半，因此天然对称；
///   · 半径取二级配置自己的内圈与外圈（内圈已由 Normalize 保证不小于一级外圈）。
///
/// 本类不关心二级环怎么画、怎么命中 —— 渲染器与命中测试都从这里取几何，
/// 避免「预览一套、运行时另一套」。</summary>
public static class SubMenuGeometry
{
    /// <summary>计算某个父扇区展开后的全部二级扇区几何；父扇区不是二级目录时返回空数组。</summary>
    public static SegmentShape[] Compute(WheelConfig config, SegmentShape parentShape)   // 计算二级扇区几何 //
    {
        int parent = parentShape.Index;
        if (parent < 0 || parent >= config.Segments.Count) return Array.Empty<SegmentShape>();

        var segment = config.Segments[parent];
        if (segment.Action.Kind != ActionKind.SubMenu) return Array.Empty<SegmentShape>();

        var sub = segment.SubMenu;
        if (sub == null || sub.Count <= 0 || sub.SectorAngle <= 0) return Array.Empty<SegmentShape>();

        double inner = sub.InnerRadius;
        double outer = sub.OuterRadius;
        if (outer <= inner) return Array.Empty<SegmentShape>();

        double mid = parentShape.CenterAngle;
        double start = mid - sub.TotalSweep / 2.0;

        var result = new SegmentShape[sub.Count];
        for (int i = 0; i < sub.Count; i++)
        {
            result[i] = SegmentShape.Create(i, SegmentSpan.Normalize(start + i * sub.SectorAngle),
                sub.SectorAngle, inner, outer);
        }
        return result;
    }

    /// <summary>判断某个父扇区是否需要展开二级环（是二级目录且参数有效）。</summary>
    public static bool IsExpandable(WheelConfig config, int parentIndex)        // 判断能否展开二级 //
    {
        if (parentIndex < 0 || parentIndex >= config.Segments.Count) return false;
        var segment = config.Segments[parentIndex];
        if (segment.Action.Kind != ActionKind.SubMenu) return false;
        var sub = segment.SubMenu;
        return sub is { Count: > 0 } && sub.SectorAngle > 0 && sub.OuterRadius > sub.InnerRadius;
    }

    /// <summary>解析二级扇区生效的四角圆角：跟随父扇区，或用二级自己的角 A。
    /// 绘制与形状指纹都必须走这一份，否则背景图的失效判断会和实际画出来的形状对不上。</summary>
    public static (CornerRadius OuterStart, CornerRadius InnerStart, CornerRadius InnerEnd, CornerRadius OuterEnd)
        ResolveCorners(WheelConfig config, int parentIndex)                      // 解析二级扇区圆角 //
    {
        if (parentIndex >= 0 && parentIndex < config.Segments.Count
            && config.Segments[parentIndex].SubMenu is { CornerFollowsParent: false } sub)
        {
            var radius = CornerRadius.FromAngle(sub.CornerAngle);
            return (radius, radius, radius, radius);
        }
        return AnnularLayout.ResolveCorners(config, parentIndex);
    }

    /// <summary>把某个扇区「选中突出」之后的外半径限制在它自己二级环的内圈之内。
    ///
    /// 为什么必须有这一条：一级外圈 = 二级内圈时（默认就是这个关系），
    /// 选中突出会把一级扇区的外沿再放大 5%，那一截正好压在二级扇区上 ——
    /// 二级扇区内角的圆角是朝外凹进去的，凹口处没有自己的填充，
    /// 于是透出一级扇区的颜色，看起来就是「一二级明显重合」。
    /// 夹住之后：一级最多长到二级内圈为止；二级内圈本来就等于一级外圈时，
    /// 这个扇区展开期间就不长大（它的选中反馈由二级环出现来承担）。</summary>
    public static double ClampOuterForSubMenu(WheelConfig config, int index, double outerRadius)   // 夹住二级目录的外半径 //
    {
        if (index < 0 || index >= config.Segments.Count) return outerRadius;
        var segment = config.Segments[index];
        if (segment.Action.Kind != ActionKind.SubMenu) return outerRadius;

        var sub = segment.SubMenu;
        if (sub == null || sub.OuterRadius <= sub.InnerRadius) return outerRadius;
        return Math.Min(outerRadius, sub.InnerRadius);
    }

    /// <summary>把极坐标落点换算为二级扇区索引；不在扇面内返回 -1。
    /// <paramref name="distance"/> 由调用方给出，本方法只判角度。</summary>
    public static int IndexAt(WheelConfig config, int parentIndex, SegmentShape parentShape, double angle)   // 按角度取二级索引 //
    {
        if (!IsExpandable(config, parentIndex)) return -1;
        var sub = config.Segments[parentIndex].SubMenu!;

        double mid = parentShape.CenterAngle;
        double half = sub.TotalSweep / 2.0;
        // 相对中心角的有符号偏移，规范到 (-180, 180]，跨 0 度也能正确落位。
        double rel = SegmentSpan.Normalize(angle - mid + 180.0) - 180.0;
        if (rel < -half || rel > half) return -1;

        int index = (int)Math.Floor((rel + half) / sub.SectorAngle);
        return Math.Clamp(index, 0, sub.Count - 1);
    }
}
