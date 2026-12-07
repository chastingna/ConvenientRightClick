namespace ConvenientRightClick.Core;

/// <summary>多边形几何工具：命中测试需要它来判断点是否落在某个轮廓内部。</summary>
public static class PolygonMath
{
    /// <summary>射线法判断点是否在多边形内部。边界上的点视为内部。</summary>
    public static bool ContainsPoint((double X, double Y)[] points, double x, double y)   // 判断点是否在多边形内 //
    {
        if (points.Length < 3) return false;
        bool inside = false;
        for (int i = 0, j = points.Length - 1; i < points.Length; j = i++)
        {
            double xi = points[i].X, yi = points[i].Y;
            double xj = points[j].X, yj = points[j].Y;
            // 先判是否正好落在边上，避免边界点被判成外部。
            if (IsOnSegment(xi, yi, xj, yj, x, y)) return true;
            bool intersect = (yi > y) != (yj > y)
                             && x < (xj - xi) * (y - yi) / (yj - yi) + xi;
            if (intersect) inside = !inside;
        }
        return inside;
    }

    /// <summary>判断点是否落在线段上（按距离容差）。</summary>
    private static bool IsOnSegment(double x1, double y1, double x2, double y2, double px, double py)   // 判断点是否在线段上 //
    {
        double dx = x2 - x1, dy = y2 - y1;
        double lenSq = dx * dx + dy * dy;
        if (lenSq < 1e-9) return false;
        double t = ((px - x1) * dx + (py - y1) * dy) / lenSq;
        if (t < 0 || t > 1) return false;
        double cx = x1 + t * dx, cy = y1 + t * dy;
        double ex = px - cx, ey = py - cy;
        return ex * ex + ey * ey < 0.25;   // 0.5 像素容差
    }

    /// <summary>生成完整扇区（楔块）的轮廓点，用作「至少包含 UI」的判定区。</summary>
    public static (double X, double Y)[] BuildSectorOutline(double centerX, double centerY,
        double innerRadius, double outerRadius, double startAngle, double sweepAngle, int arcSteps = 24)   // 生成楔块判定区轮廓 //
    {
        var pts = new List<(double, double)>();
        int steps = Math.Max(2, arcSteps);

        for (int i = 0; i <= steps; i++)
        {
            double a = (startAngle + sweepAngle * i / steps) * Math.PI / 180.0;
            pts.Add((centerX + outerRadius * Math.Cos(a), centerY + outerRadius * Math.Sin(a)));
        }
        if (innerRadius <= 0.001)
        {
            // 无内圈死区时退化为完整扇形，直接连回圆心。
            pts.Add((centerX, centerY));
        }
        else
        {
            for (int i = steps; i >= 0; i--)
            {
                double a = (startAngle + sweepAngle * i / steps) * Math.PI / 180.0;
                pts.Add((centerX + innerRadius * Math.Cos(a), centerY + innerRadius * Math.Sin(a)));
            }
        }
        return pts.ToArray();
    }

    /// <summary>生成整圆轮廓，用作圆环布局的底衬或兜底形状。</summary>
    public static (double X, double Y)[] BuildCircleOutline(double centerX, double centerY, double radius, int steps = 72)   // 生成整圆轮廓 //
    {
        var pts = new (double, double)[steps];
        for (int i = 0; i < steps; i++)
        {
            double a = 360.0 * i / steps * Math.PI / 180.0;
            pts[i] = (centerX + radius * Math.Cos(a), centerY + radius * Math.Sin(a));
        }
        return pts;
    }
}
