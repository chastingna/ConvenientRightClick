namespace ConvenientRightClick.Core;

/// <summary>完整圆环布局：扇区按权重或等分铺满 360 度，中心为死区。这是默认布局。</summary>
public sealed class AnnularLayout : IWheelLayout
{
    /// <summary>布局种类标识。</summary>
    public WheelLayoutKind Kind => WheelLayoutKind.Annular;

    /// <summary>按权重或等分计算各扇区的角度区间。</summary>
    public WheelLayoutResult Compute(WheelConfig config)                        // 计算圆环各扇区几何 //
    {
        int n = config.Segments.Count;
        double inner = config.Style.InnerRadius;
        double outer = config.Style.OuterRadius;
        var shapes = new SegmentShape[n];
        if (n == 0) return new WheelLayoutResult { Shapes = shapes, Kind = Kind };

        double[] weights = new double[n];
        double total = 0;
        for (int i = 0; i < n; i++)
        {
            weights[i] = config.Layout == SegmentLayout.Weighted
                ? Math.Max(0.0001, config.Segments[i].Weight)
                : 1.0;
            total += weights[i];
        }

        double start = SegmentSpan.Normalize(config.StartAngle);
        for (int i = 0; i < n; i++)
        {
            double sweep = 360.0 * weights[i] / total;
            shapes[i] = SegmentShape.Create(i, SegmentSpan.Normalize(start), sweep, inner, outer);
            start += sweep;
        }

        return new WheelLayoutResult { Shapes = shapes, Kind = Kind };
    }

    /// <summary>命中测试。判定区行为由配置的 HitAreaMode 决定：
    /// Sector 为完整扇区（保证包含 UI），FollowVisual 贴合绘制轮廓。</summary>
    public HitTestResult HitTest(WheelConfig config, WheelLayoutResult layout,
        double centerX, double centerY, double x, double y)                     // 圆环命中测试 //
    {
        double dx = x - centerX;
        double dy = y - centerY;
        double distance = Math.Sqrt(dx * dx + dy * dy);
        double angle = SegmentSpan.Normalize(Math.Atan2(dy, dx) * 180.0 / Math.PI);
        var shapes = layout.Shapes;

        if (shapes.Length == 0)
            return new HitTestResult { SegmentIndex = -1, Distance = distance, Angle = angle, InDeadZone = true };

        // 选中区是一个环带：内边界取「选中内半径」，外边界取「选中外半径」
        // （后者允许大于外圈半径，好让长出来的那一截也能选中）。
        // 落在环带之外一律视为死区（不选中任何扇区）——
        // 圆心附近与轮盘之外观感一致：轮盘照常显示，但不高亮、不突出。
        double selInner = config.EffectiveSelectInnerRadius;
        double selOuter = config.EffectiveSelectOuterRadius;
        bool dead = distance < selInner || distance > selOuter;

        int index = -1;
        if (!dead)
        {
            if (config.HitAreaMode == HitAreaMode.FollowVisual)
            {
                // 贴合轮廓：只认真正落在绘制形状内的点，视觉空缺处不予命中。
                for (int i = 0; i < shapes.Length; i++)
                {
                    if (ContainsPoint(config, shapes[i], centerX, centerY, x, y)) { index = i; break; }
                }
            }
            else
            {
                for (int i = 0; i < shapes.Length; i++)
                {
                    if (ContainsAngle(shapes[i], angle)) { index = i; break; }
                }
                // 落在扇区间隙时归入最近的扇区，避免高亮闪断。
                if (index < 0) index = NearestShape(shapes, angle);
            }
        }

        return new HitTestResult
        {
            SegmentIndex = index,
            Distance = distance,
            Angle = angle,
            InDeadZone = dead,
        };
    }

    /// <summary>生成扇区绘制路径：四角圆角由相切约束闭式解给出，圆弧用原生圆弧指令。</summary>
    public SegmentPath BuildPath(WheelConfig config, SegmentShape shape, double centerX, double centerY)   // 生成圆环扇区绘制路径 //
    {
        var c = ResolveCorners(config, shape.Index);
        return SegmentOutlineBuilder.BuildAnnularPath(config, centerX, centerY,
            shape.InnerRadius, shape.OuterRadius, shape.StartAngle, shape.SweepAngle,
            c.OuterStart, c.InnerStart, c.InnerEnd, c.OuterEnd);
    }

    /// <summary>生成判定轮廓：完整扇区（含角度间隙容差）或贴合绘制轮廓。
    ///
    /// 注意半径方向**不再放宽**：判定环带的内外边界就是选中区的内外边界。
    /// 旧的「判定区至少包含 UI」规则与「选中内半径可独立于绘制内圈」互斥，已废弃 ——
    /// 现在这两个半径是用户分别指定的两件事。</summary>
    public (double X, double Y)[] BuildHitShape(WheelConfig config, SegmentShape shape, double centerX, double centerY)   // 生成圆环判定轮廓 //
    {
        if (config.HitAreaMode == HitAreaMode.FollowVisual)
        {
            // 贴合模式：直接用绘制路径的采样多边形。
            return BuildPath(config, shape, centerX, centerY).ToPolygon();
        }

        // 完整扇区模式：角度向外扩半个间隙，避免落在间隙里时高亮闪断。
        double gap = config.Style.GapDegrees;
        double start = shape.StartAngle - gap / 2.0;
        double sweep = shape.SweepAngle + gap;
        double inner = Math.Max(0, config.EffectiveSelectInnerRadius);
        double outer = config.EffectiveSelectOuterRadius;
        return PolygonMath.BuildSectorOutline(centerX, centerY, inner, outer, start, sweep);
    }

    /// <summary>判断点是否落在指定扇区的判定区内。</summary>
    public bool ContainsPoint(WheelConfig config, SegmentShape shape, double centerX, double centerY, double x, double y)   // 判断点是否在判定区内 //
        => PolygonMath.ContainsPoint(BuildHitShape(config, shape, centerX, centerY), x, y);

    /// <summary>解析某个扇区最终生效的四角圆角设置：单扇区覆盖优先，否则用全局默认。</summary>
    public static (CornerRadius OuterStart, CornerRadius InnerStart, CornerRadius InnerEnd, CornerRadius OuterEnd) ResolveCorners(WheelConfig config, int index)   // 解析扇区四角圆角 //
    {
        CornerStyle? perSegment = index >= 0 && index < config.Segments.Count ? config.Segments[index].Corners : null;
        if (perSegment != null && perSegment.HasAny) return perSegment.ResolveAll();
        return config.Style.DefaultCorners.ResolveAll();
    }

    /// <summary>底衬为整圆，与圆环布局的覆盖范围一致。</summary>
    public (double X, double Y)[]? BuildBackdrop(WheelConfig config, WheelLayoutResult layout, double centerX, double centerY)   // 圆环底衬为整圆 //
        => PolygonMath.BuildCircleOutline(centerX, centerY, config.Style.OuterRadius);

    /// <summary>判断角度是否落在扇区区间内，处理跨 0 度环绕。</summary>
    public static bool ContainsAngle(SegmentShape shape, double angle)          // 判断角度是否在扇区内 //
    {
        double rel = SegmentSpan.Normalize(angle - shape.StartAngle);
        return rel < shape.SweepAngle;
    }

    /// <summary>找到角度上距离最近的扇区索引，用于扇区间隙兜底。</summary>
    public static int NearestShape(SegmentShape[] shapes, double angle)         // 找角度最近的扇区 //
    {
        int best = 0;
        double bestDelta = double.MaxValue;
        for (int i = 0; i < shapes.Length; i++)
        {
            double rel = SegmentSpan.Normalize(angle - shapes[i].StartAngle);
            double delta = rel < shapes[i].SweepAngle ? 0 : Math.Min(rel - shapes[i].SweepAngle, 360 - rel);
            if (delta < bestDelta) { bestDelta = delta; best = i; }
        }
        return best;
    }
}
