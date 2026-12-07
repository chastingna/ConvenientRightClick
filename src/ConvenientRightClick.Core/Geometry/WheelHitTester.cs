namespace ConvenientRightClick.Core;

/// <summary>两级轮盘的命中结果：命中的一级扇区与二级扇区。</summary>
public readonly struct WheelHit
{
    /// <summary>命中的一级扇区索引，-1 表示无。</summary>
    public int SegmentIndex { get; init; }

    /// <summary>命中的二级扇区索引，-1 表示没落在二级环的扇面里。</summary>
    public int SubIndex { get; init; }

    /// <summary>鼠标到圆心的像素距离。</summary>
    public double Distance { get; init; }

    /// <summary>相对圆心的极角，0 到 360 度。</summary>
    public double Angle { get; init; }

    /// <summary>是否处于死区（不选中任何东西）。</summary>
    public bool InDeadZone { get; init; }

    /// <summary>是否命中了有效的一级扇区。</summary>
    public bool HasSegment => SegmentIndex >= 0;

    /// <summary>是否命中了有效的二级扇区。</summary>
    public bool HasSub => SubIndex >= 0;
}

/// <summary>两级轮盘的命中判定：一级环 + 当前展开的二级环。
///
/// 这是**唯一**一份两级命中实现。此前预览走 <see cref="RadialGeometry.HitTest"/>、
/// 运行时走 <see cref="IWheelLayout.HitTest"/>，同一套规则两份代码；
/// 加二级之后分叉的代价会翻倍，所以这次统一到这里：预览与运行时都调本类。
///
/// 判定顺序（顺序本身就是规则，不能随意调换）：
///   1. **已展开的二级环优先**：指针已经展开某个二级目录、且半径落在它的环带里，
///      就保持在二级里 —— 在环带里横向划动不会突然跳去相邻的一级扇区，
///      角度划出扇面时退化成「还待在父扇区上」（SubIndex = -1）而不是整盘丢失选中；
///   2. 否则走一级环判定（布局自己实现）；
///   3. 一级判定刚好落在一个二级目录上、而指针已经在它的二级环带里，
///      就直接按角度落位 —— 覆盖「快速划进来、上一帧还没展开」这一帧的延迟。</summary>
public static class WheelHitTester
{
    /// <summary>执行两级命中判定。<paramref name="expandedParent"/> 是当前已展开的二级目录索引，-1 表示没有。</summary>
    public static WheelHit Test(WheelConfig config, WheelLayoutResult layout, IWheelLayout wheelLayout,
        double centerX, double centerY, double x, double y, int expandedParent)   // 两级命中判定 //
    {
        double dx = x - centerX;
        double dy = y - centerY;
        double distance = Math.Sqrt(dx * dx + dy * dy);
        double angle = SegmentSpan.Normalize(Math.Atan2(dy, dx) * 180.0 / Math.PI);

        // ── 1. 已展开的二级环优先 ────────────────────────────────────────────
        if (TrySubHit(config, layout, expandedParent, distance, angle) is { } expanded)
        {
            return new WheelHit
            {
                SegmentIndex = expanded.Parent,
                SubIndex = expanded.Sub,
                Distance = distance,
                Angle = angle,
                InDeadZone = false,
            };
        }

        // ── 2. 一级环 ────────────────────────────────────────────────────────
        var hit = wheelLayout.HitTest(config, layout, centerX, centerY, x, y);
        int index = hit.HasSegment ? hit.SegmentIndex : -1;

        // ── 3. 一级刚落到二级目录上、指针已在它的环带里 ───────────────────────
        if (index >= 0 && index != expandedParent
            && TrySubHit(config, layout, index, distance, angle) is { } fresh)
        {
            return new WheelHit
            {
                SegmentIndex = fresh.Parent,
                SubIndex = fresh.Sub,
                Distance = distance,
                Angle = angle,
                InDeadZone = false,
            };
        }

        return new WheelHit
        {
            SegmentIndex = index,
            SubIndex = -1,
            Distance = distance,
            Angle = angle,
            InDeadZone = hit.InDeadZone,
        };
    }

    /// <summary>尝试把落点判定为某个二级环里的位置；不在环带内返回 null。</summary>
    private static (int Parent, int Sub)? TrySubHit(WheelConfig config, WheelLayoutResult layout,
        int parent, double distance, double angle)                               // 尝试二级环判定 //
    {
        if (!SubMenuGeometry.IsExpandable(config, parent)) return null;

        var sub = config.Segments[parent].SubMenu!;
        if (distance < sub.InnerRadius || distance > sub.OuterRadius) return null;
        if (parent >= layout.Shapes.Length) return null;

        var parentShape = layout.Shapes[parent];
        int subIndex = parentShape.IsActive
            ? SubMenuGeometry.IndexAt(config, parent, parentShape, angle)
            : -1;
        return (parent, subIndex);
    }
}
