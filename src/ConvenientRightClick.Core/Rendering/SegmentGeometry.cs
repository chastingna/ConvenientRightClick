using System.Windows;
using System.Windows.Media;

namespace ConvenientRightClick.Core;

/// <summary>把 <see cref="SegmentPath"/> 转成 WPF 几何体。
///
/// 抽出来是因为它现在有三处调用方（运行时绘制器、预览渲染器、背景截取窗口），
/// 复制三份的话一旦路径模型加了新指令就会有地方漏改。</summary>
public static class SegmentGeometry
{
    /// <summary>路径模型转几何体。</summary>
    public static Geometry Build(SegmentPath path)                              // 路径转几何体 //
    {
        var geo = new StreamGeometry();
        using (var ctx = geo.Open())
        {
            ctx.BeginFigure(new Point(path.StartX, path.StartY), true, path.Closed);
            var lines = new List<Point>();
            foreach (var cmd in path.Commands)
            {
                if (cmd.Kind == PathCommandKind.Line)
                {
                    lines.Add(new Point(cmd.X, cmd.Y));
                    continue;
                }
                // 圆弧：先把已积累的直线段一次性下发，再画精确圆弧。
                if (lines.Count > 0)
                {
                    ctx.PolyLineTo(lines, true, false);
                    lines.Clear();
                }
                ctx.ArcTo(
                    new Point(cmd.X, cmd.Y),
                    new Size(cmd.Radius, cmd.Radius),
                    0,
                    cmd.IsLargeArc,
                    cmd.Direction == ArcDirection.CounterClockwise
                        ? SweepDirection.Counterclockwise
                        : SweepDirection.Clockwise,
                    true,
                    false);
            }
            if (lines.Count > 0) ctx.PolyLineTo(lines, true, false);
        }
        geo.Freeze();
        return geo;
    }

    /// <summary>纯点序列转闭合几何体（底衬这类没有曲线的形状）。</summary>
    public static Geometry BuildPolygon((double X, double Y)[] points)          // 点序列转几何体 //
    {
        var geo = new StreamGeometry();
        using (var ctx = geo.Open())
        {
            ctx.BeginFigure(new Point(points[0].X, points[0].Y), true, true);
            for (int i = 1; i < points.Length; i++)
            {
                ctx.LineTo(new Point(points[i].X, points[i].Y), true, false);
            }
        }
        geo.Freeze();
        return geo;
    }

    /// <summary>点序列的外接矩形。</summary>
    public static Rect Bounds((double X, double Y)[] points)                    // 点序列的外接矩形 //
    {
        if (points.Length == 0) return Rect.Empty;
        double minX = double.MaxValue, minY = double.MaxValue;
        double maxX = double.MinValue, maxY = double.MinValue;
        foreach (var p in points)
        {
            if (p.X < minX) minX = p.X;
            if (p.Y < minY) minY = p.Y;
            if (p.X > maxX) maxX = p.X;
            if (p.Y > maxY) maxY = p.Y;
        }
        return new Rect(minX, minY, maxX - minX, maxY - minY);
    }
}
