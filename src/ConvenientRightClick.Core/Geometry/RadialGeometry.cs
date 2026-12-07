namespace ConvenientRightClick.Core;

/// <summary>一次极坐标命中测试的结果：落在哪个扇区、距圆心多远、角度多少。</summary>
public readonly struct HitTestResult
{
    /// <summary>命中的扇区索引，-1 表示未命中任何扇区。</summary>
    public int SegmentIndex { get; init; }

    /// <summary>鼠标到圆心的像素距离。</summary>
    public double Distance { get; init; }

    /// <summary>相对圆心的极角，取值 0 到 360 度。</summary>
    public double Angle { get; init; }

    /// <summary>是否处于内圈死区内（距离小于内圈半径）。</summary>
    public bool InDeadZone { get; init; }

    /// <summary>是否命中了有效扇区。</summary>
    public bool HasSegment => SegmentIndex >= 0;
}

/// <summary>单个扇区在圆周上的角度区间，单位为度，采用相对起始角的偏移量。</summary>
public readonly struct SegmentSpan
{
    /// <summary>扇区起始角度，范围 0 到 360。</summary>
    public double Start { get; init; }

    /// <summary>扇区扫过角度，始终为正。</summary>
    public double Sweep { get; init; }

    /// <summary>扇区中心角度，等于起始角加半个扫过角。</summary>
    public double Center => Start + Sweep / 2.0;

    /// <summary>把角度规范到 0 到 360 区间。</summary>
    public static double Normalize(double degrees)
    {
        double d = degrees % 360.0;
        if (d < 0) d += 360.0;
        return d;
    }
}

/// <summary>轮盘几何计算：角度分区、极坐标命中测试、扇区路径点生成。</summary>
public static class RadialGeometry
{
    /// <summary>按配置计算所有扇区的角度区间表，等分或按权重分配。</summary>
    public static SegmentSpan[] ComputeSpans(WheelConfig config)          // 计算各扇区角度区间 //
    {
        int n = config.Segments.Count;
        if (n <= 0) return Array.Empty<SegmentSpan>();

        double[] weights = new double[n];
        double total = 0;
        for (int i = 0; i < n; i++)
        {
            weights[i] = config.Layout == SegmentLayout.Weighted ? Math.Max(0.0001, config.Segments[i].Weight) : 1.0;
            total += weights[i];
        }

        var spans = new SegmentSpan[n];
        double start = SegmentSpan.Normalize(config.StartAngle);
        for (int i = 0; i < n; i++)
        {
            double sweep = 360.0 * weights[i] / total;
            spans[i] = new SegmentSpan { Start = SegmentSpan.Normalize(start), Sweep = sweep };
            start += sweep;
        }
        return spans;
    }

    /// <summary>把鼠标位置换算为相对圆心的极坐标并判定所属扇区。</summary>
    public static HitTestResult HitTest(WheelConfig config, double centerX, double centerY, double x, double y)
    {
        var spans = ComputeSpans(config);
        return HitTestWithSpans(config, spans, centerX, centerY, x, y);
    }

    /// <summary>在已算好角度区间的前提下执行命中测试，避免每帧重复计算分区。</summary>
    public static HitTestResult HitTestWithSpans(
        WheelConfig config, SegmentSpan[] spans, double centerX, double centerY, double x, double y)
    {
        double dx = x - centerX;
        double dy = y - centerY;
        double distance = Math.Sqrt(dx * dx + dy * dy);
        double angle = SegmentSpan.Normalize(Math.Atan2(dy, dx) * 180.0 / Math.PI);

        if (spans.Length == 0)
            return new HitTestResult { SegmentIndex = -1, Distance = distance, Angle = angle, InDeadZone = true };

        // 选中环带：内边界取「选中内半径」，外边界取「选中外半径」（可大于外圈半径）。
        // 与运行时（AnnularLayout / ArcLayout 的命中测试）保持一致，否则预览会「骗人」。
        bool dead = distance < config.EffectiveSelectInnerRadius
                    || distance > config.EffectiveSelectOuterRadius;
        int index = -1;
        if (!dead)
        {
            for (int i = 0; i < spans.Length; i++)
            {
                if (ContainsAngle(spans[i], angle)) { index = i; break; }
            }
            // 落在扇区间隙时归入最近的扇区，避免高亮闪断。
            if (index < 0) index = NearestSpan(spans, angle);
        }

        return new HitTestResult
        {
            SegmentIndex = index,
            Distance = distance,
            Angle = angle,
            InDeadZone = dead,
        };
    }

    /// <summary>判断某角度是否落在给定的扇区区间内，处理跨 0 度环绕。</summary>
    public static bool ContainsAngle(SegmentSpan span, double angle)
    {
        double rel = SegmentSpan.Normalize(angle - span.Start);
        return rel < span.Sweep;
    }

    /// <summary>找到角度上距离最近的扇区索引，用于间隙兜底。</summary>
    public static int NearestSpan(SegmentSpan[] spans, double angle)
    {
        int best = 0;
        double bestDelta = double.MaxValue;
        for (int i = 0; i < spans.Length; i++)
        {
            double rel = SegmentSpan.Normalize(angle - spans[i].Start);
            double delta = rel < spans[i].Sweep ? 0 : Math.Min(rel - spans[i].Sweep, 360 - rel);
            if (delta < bestDelta) { bestDelta = delta; best = i; }
        }
        return best;
    }

    /// <summary>生成扇区的绘制路径点，先走外弧再走内弧，可直接用于 StreamGeometry。</summary>
    public static (double X, double Y)[] BuildSegmentPath(
        double centerX, double centerY, double innerRadius, double outerRadius,
        double startAngle, double sweep, double gapDegrees)               // 生成扇形轮廓点序列 //
    {
        double gap = Math.Min(gapDegrees, sweep * 0.5);
        double from = startAngle + gap / 2.0;
        double to = startAngle + sweep - gap / 2.0;
        if (to <= from) { from = startAngle; to = startAngle + sweep; }

        var points = new List<(double, double)>();
        double outerSweep = to - from;
        int steps = Math.Max(2, (int)Math.Ceiling(Math.Abs(outerSweep) / 4.0));

        for (int i = 0; i <= steps; i++)
        {
            double a = (from + outerSweep * i / steps) * Math.PI / 180.0;
            points.Add((centerX + outerRadius * Math.Cos(a), centerY + outerRadius * Math.Sin(a)));
        }
        for (int i = steps; i >= 0; i--)
        {
            double a = (from + outerSweep * i / steps) * Math.PI / 180.0;
            points.Add((centerX + innerRadius * Math.Cos(a), centerY + innerRadius * Math.Sin(a)));
        }
        return points.ToArray();
    }

    /// <summary>计算扇区文字的锚点位置，取扇区中心角度上的半径中值处。</summary>
    public static (double X, double Y) TextAnchor(
        double centerX, double centerY, double innerRadius, double outerRadius, double centerAngle)
    {
        double r = (innerRadius + outerRadius) / 2.0;
        double a = centerAngle * Math.PI / 180.0;
        return (centerX + r * Math.Cos(a), centerY + r * Math.Sin(a));
    }

    /// <summary>根据拖动位移判断是否越过触发阈值。</summary>
    public static bool ExceedsTrigger(double dx, double dy, double threshold)   // 判断位移是否超过触发阈值 //
    {
        return dx * dx + dy * dy > threshold * threshold;
    }
}
