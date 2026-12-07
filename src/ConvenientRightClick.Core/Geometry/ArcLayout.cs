namespace ConvenientRightClick.Core;

/// <summary>部分圆弧布局：只占据指定起始角与扫过角，其余方向完全不响应。
/// 用于「轮盘只在屏幕上方呈现一段扇形」这类需求。</summary>
public sealed class ArcLayout : IWheelLayout
{
    /// <summary>布局种类标识。</summary>
    public WheelLayoutKind Kind => WheelLayoutKind.Arc;

    /// <summary>本布局自身使用的起始角（度）。</summary>
    public double StartAngle { get; init; } = -150;

    /// <summary>本布局占据的总扫过角（度）。</summary>
    public double SweepAngle { get; init; } = 120;

    /// <summary>部分圆弧是否沿用内圈死区；false 时从圆心开始成为一个完整扇形。</summary>
    public bool UseInnerDeadZone { get; init; } = true;

    /// <summary>把指定的总扫过角按权重分配到各扇区。</summary>
    public WheelLayoutResult Compute(WheelConfig config)                        // 计算圆弧各扇区几何 //
    {
        int n = config.Segments.Count;
        double inner = UseInnerDeadZone ? config.Style.InnerRadius : 0;
        double outer = config.Style.OuterRadius;
        var shapes = new SegmentShape[n];
        if (n == 0) return new WheelLayoutResult { Shapes = shapes, Kind = Kind };

        double totalSweep = Math.Clamp(Math.Abs(SweepAngle), 1, 360);
        double[] weights = new double[n];
        double total = 0;
        for (int i = 0; i < n; i++)
        {
            weights[i] = config.Layout == SegmentLayout.Weighted
                ? Math.Max(0.0001, config.Segments[i].Weight)
                : 1.0;
            total += weights[i];
        }

        double start = SegmentSpan.Normalize(StartAngle);
        for (int i = 0; i < n; i++)
        {
            double sweep = totalSweep * weights[i] / total;
            shapes[i] = SegmentShape.Create(i, SegmentSpan.Normalize(start), sweep, inner, outer);
            start += sweep;
        }

        return new WheelLayoutResult { Shapes = shapes, Kind = Kind };
    }

    /// <summary>命中测试：半径与「是否落在圆弧覆盖范围」双重判定，范围外不归属任何扇区。</summary>
    public HitTestResult HitTest(WheelConfig config, WheelLayoutResult layout,
        double centerX, double centerY, double x, double y)                     // 圆弧命中测试 //
    {
        double dx = x - centerX;
        double dy = y - centerY;
        double distance = Math.Sqrt(dx * dx + dy * dy);
        double angle = SegmentSpan.Normalize(Math.Atan2(dy, dx) * 180.0 / Math.PI);
        var shapes = layout.Shapes;

        if (shapes.Length == 0)
            return new HitTestResult { SegmentIndex = -1, Distance = distance, Angle = angle, InDeadZone = true };

        // 选中环带：内边界 = 选中内半径（保留中心死区关闭时取 0），
        // 外边界 = 选中外半径（可大于外圈半径）；环带之外一律不选中。
        double inner = UseInnerDeadZone ? config.EffectiveSelectInnerRadius : 0;
        bool dead = distance < inner || distance > config.EffectiveSelectOuterRadius;

        // 圆弧布局的关键差异：覆盖范围之外不归属任何扇区，而不是兜底到最近扇区。
        double covered = Math.Clamp(Math.Abs(SweepAngle), 1, 360);
        bool insideArc = covered >= 359.999
            || ArcContainsAngle(angle, SegmentSpan.Normalize(StartAngle), covered);

        int index = -1;
        if (!dead && insideArc)
        {
            if (config.HitAreaMode == HitAreaMode.FollowVisual)
            {
                for (int i = 0; i < shapes.Length; i++)
                {
                    if (ContainsPoint(config, shapes[i], centerX, centerY, x, y)) { index = i; break; }
                }
            }
            else
            {
                for (int i = 0; i < shapes.Length; i++)
                {
                    if (AnnularLayout.ContainsAngle(shapes[i], angle)) { index = i; break; }
                }
                if (index < 0) index = AnnularLayout.NearestShape(shapes, angle);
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

    /// <summary>生成扇区绘制路径，按配置对四角做圆角处理。</summary>
    public SegmentPath BuildPath(WheelConfig config, SegmentShape shape, double centerX, double centerY)   // 生成圆弧扇区绘制路径 //
    {
        var c = AnnularLayout.ResolveCorners(config, shape.Index);
        return SegmentOutlineBuilder.BuildAnnularPath(config, centerX, centerY,
            shape.InnerRadius, shape.OuterRadius, shape.StartAngle, shape.SweepAngle,
            c.OuterStart, c.InnerStart, c.InnerEnd, c.OuterEnd);
    }

    /// <summary>生成判定轮廓：完整扇区或贴合绘制轮廓，由 HitAreaMode 决定。
    /// 半径取**选中环带**的内外边界（与 AnnularLayout 一致），不再用绘制半径。</summary>
    public (double X, double Y)[] BuildHitShape(WheelConfig config, SegmentShape shape, double centerX, double centerY)   // 生成圆弧判定轮廓 //
    {
        if (config.HitAreaMode == HitAreaMode.FollowVisual)
        {
            return BuildPath(config, shape, centerX, centerY).ToPolygon();
        }
        double inner = UseInnerDeadZone ? config.EffectiveSelectInnerRadius : 0;
        double outer = config.EffectiveSelectOuterRadius;
        return PolygonMath.BuildSectorOutline(centerX, centerY, inner, outer,
            shape.StartAngle, shape.SweepAngle);
    }

    /// <summary>判断点是否落在指定扇区的判定区内。</summary>
    public bool ContainsPoint(WheelConfig config, SegmentShape shape, double centerX, double centerY, double x, double y)   // 判断点是否在判定区内 //
        => PolygonMath.ContainsPoint(BuildHitShape(config, shape, centerX, centerY), x, y);

    /// <summary>底衬为圆弧自身的形状，避免在圆弧之外多出一块整圆底。</summary>
    public (double X, double Y)[]? BuildBackdrop(WheelConfig config, WheelLayoutResult layout, double centerX, double centerY)   // 圆弧底衬随圆弧形状 //
    {
        var active = layout.Shapes.Where(s => s.IsActive).ToArray();
        if (active.Length == 0) return null;

        double start = active[0].StartAngle;
        double end = active[^1].StartAngle + active[^1].SweepAngle;
        double outer = config.Style.OuterRadius;
        double inner = UseInnerDeadZone ? config.Style.InnerRadius : 0;
        return PolygonMath.BuildSectorOutline(centerX, centerY, inner, outer, start, end - start);
    }

    /// <summary>判断角度是否落在圆弧覆盖范围内，处理跨 0 度环绕。</summary>
    public static bool ArcContainsAngle(double angle, double arcStart, double arcSweep)   // 判断角度是否在圆弧内 //
    {
        double rel = SegmentSpan.Normalize(angle - arcStart);
        return rel <= arcSweep;
    }
}

