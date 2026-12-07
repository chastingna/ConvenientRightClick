namespace ConvenientRightClick.Core;

/// <summary>路径绘制指令的种类。</summary>
public enum PathCommandKind
{
    /// <summary>直线到指定点。</summary>
    Line = 0,

    /// <summary>圆弧到指定点。半径、绕行方向与是否大弧由字段给出，
    /// 交由渲染层的 ArcSegment 原生绘制精确圆弧。</summary>
    Arc = 1,
}

/// <summary>圆弧的绕行方向（与 WPF SweepDirection 语义一致）。</summary>
public enum ArcDirection
{
    /// <summary>顺时针。</summary>
    Clockwise = 0,

    /// <summary>逆时针。</summary>
    CounterClockwise = 1,
}

/// <summary>一条绘制指令。</summary>
public readonly struct PathCommand
{
    /// <summary>指令种类。</summary>
    public PathCommandKind Kind { get; init; }

    /// <summary>终点坐标。</summary>
    public double X { get; init; }

    /// <summary>终点坐标。</summary>
    public double Y { get; init; }

    /// <summary>圆弧半径（仅 Arc 指令使用）。</summary>
    public double Radius { get; init; }

    /// <summary>圆弧绕行方向（仅 Arc 指令使用）。</summary>
    public ArcDirection Direction { get; init; }

    /// <summary>是否绘制大弧（仅 Arc 指令使用）。</summary>
    public bool IsLargeArc { get; init; }

    /// <summary>圆弧圆心的 X 坐标（仅 Arc 指令使用）。
    /// 由解析式直接给出，避免从「弦 + 半径」反推时出现多解、把圆弧画到另一侧。
    /// 为 null 时表示由弦反推。</summary>
    public double? CenterX { get; init; }

    /// <summary>圆弧圆心的 Y 坐标（仅 Arc 指令使用）。</summary>
    public double? CenterY { get; init; }

    /// <summary>是否提供了显式圆心。</summary>
    public bool HasCenter => CenterX.HasValue && CenterY.HasValue;
}

/// <summary>扇区路径：起点 + 绘制指令序列 + 是否闭合。
/// 采用指令模型而非纯点序列，是为了保留「直线 / 圆弧」语义 ——
/// 圆角必须是真正的圆弧，点列或贝塞尔拟合都会退化成切角或外凸。</summary>
public sealed class SegmentPath
{
    /// <summary>路径起点。</summary>
    public double StartX { get; init; }

    /// <summary>路径起点。</summary>
    public double StartY { get; init; }

    /// <summary>绘制指令序列。</summary>
    public PathCommand[] Commands { get; init; } = Array.Empty<PathCommand>();

    /// <summary>路径是否闭合。</summary>
    public bool Closed { get; init; } = true;

    /// <summary>是否包含圆弧指令。</summary>
    public bool HasArcs
    {
        get
        {
            foreach (var c in Commands)
            {
                if (c.Kind == PathCommandKind.Arc) return true;
            }
            return false;
        }
    }

    /// <summary>把路径采样为多边形点序列，供命中测试等几何运算使用。</summary>
    public (double X, double Y)[] SamplePoints(int arcSteps = 16)               // 采样为多边形点序列 //
    {
        var pts = new List<(double, double)> { (StartX, StartY) };
        double curX = StartX, curY = StartY;

        foreach (var c in Commands)
        {
            if (c.Kind == PathCommandKind.Line)
            {
                pts.Add((c.X, c.Y));
            }
            else
            {
                pts.AddRange(SampleArc(curX, curY, c, arcSteps));
            }
            curX = c.X;
            curY = c.Y;
        }
        return pts.ToArray();
    }

    /// <summary>把圆弧指令采样为折线点（不含起点）。优先使用指令显式给出的圆心。</summary>
    private static List<(double, double)> SampleArc(double x0, double y0, PathCommand c, int steps)   // 采样圆弧为折线 //
    {
        var list = new List<(double, double)>();
        double x1 = c.X, y1 = c.Y;
        double r = c.Radius;

        double ccx, ccy;
        if (c.HasCenter)
        {
            // 解析式给出的圆心，直接采用 —— 与渲染路径完全一致，不存在多解。
            ccx = c.CenterX!.Value;
            ccy = c.CenterY!.Value;
        }
        else
        {
            double dx = x1 - x0, dy = y1 - y0;
            double chord = Math.Sqrt(dx * dx + dy * dy);
            if (chord < 1e-9 || r <= chord / 2 + 1e-9)
            {
                list.Add((x1, y1));
                return list;
            }

            double mx = (x0 + x1) / 2, my = (y0 + y1) / 2;
            double h = Math.Sqrt(Math.Max(0, r * r - chord * chord / 4));
            double ux = -dy / chord, uy = dx / chord;    // 弦的左法线

            // 圆心取哪一侧由「绕行方向 + 是否大弧」共同决定，与 WPF ArcSegment 语义一致。
            double side = c.Direction == ArcDirection.CounterClockwise ? 1.0 : -1.0;
            if (c.IsLargeArc) side = -side;
            ccx = mx + ux * h * side;
            ccy = my + uy * h * side;
        }

        double a0 = Math.Atan2(y0 - ccy, x0 - ccx);
        double a1 = Math.Atan2(y1 - ccy, x1 - ccx);
        double sweep = a1 - a0;

        if (c.Direction == ArcDirection.CounterClockwise)
        {
            while (sweep < 0) sweep += 2 * Math.PI;
        }
        else
        {
            while (sweep > 0) sweep -= 2 * Math.PI;
        }

        // 仅当圆心是由弦反推时才做「大小弧」纠正；显式圆心已是权威值。
        if (!c.HasCenter && (Math.Abs(sweep) > Math.PI) != c.IsLargeArc)
        {
            double dx2 = x1 - x0, dy2 = y1 - y0;
            double chord2 = Math.Sqrt(dx2 * dx2 + dy2 * dy2);
            double mx2 = (x0 + x1) / 2, my2 = (y0 + y1) / 2;
            double h2 = Math.Sqrt(Math.Max(0, r * r - chord2 * chord2 / 4));
            double ux2 = -dy2 / chord2, uy2 = dx2 / chord2;
            double side2 = c.Direction == ArcDirection.CounterClockwise ? 1.0 : -1.0;
            if (c.IsLargeArc) side2 = -side2;
            ccx = mx2 - ux2 * h2 * side2;
            ccy = my2 - uy2 * h2 * side2;
            a0 = Math.Atan2(y0 - ccy, x0 - ccx);
            a1 = Math.Atan2(y1 - ccy, x1 - ccx);
            sweep = a1 - a0;
            if (c.Direction == ArcDirection.CounterClockwise)
            {
                while (sweep < 0) sweep += 2 * Math.PI;
            }
            else
            {
                while (sweep > 0) sweep -= 2 * Math.PI;
            }
        }

        int n = Math.Max(2, steps);
        for (int i = 1; i <= n; i++)
        {
            double a = a0 + sweep * i / n;
            list.Add((ccx + r * Math.Cos(a), ccy + r * Math.Sin(a)));
        }
        return list;
    }

    /// <summary>转为闭合多边形，供点内判定使用。</summary>
    public (double X, double Y)[] ToPolygon(int arcSteps = 16)                  // 转为闭合多边形 //
        => SamplePoints(arcSteps);
}

