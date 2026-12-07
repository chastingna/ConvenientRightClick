using System.Windows;
using System.Windows.Media;
using ConvenientRightClick.Core;
using Point = System.Windows.Point;
using Pen = System.Windows.Media.Pen;
using Size = System.Windows.Size;
using FlowDirection = System.Windows.FlowDirection;

namespace ConvenientRightClick.Runtime;

/// <summary>轮盘绘制器（重写版）。
///
/// 与旧 WheelRenderer 的关键区别：绘制**不依赖任何「出现进度」**，
/// 淡入改由整个窗口的 Opacity 0→1 承担（见 WheelSurface / WheelWindow）。
/// 扇区着色只乘配置里的「整体不透明度」（style.Opacity），与淡入彻底解耦。
///
/// 为什么这样重写：旧实现把「出现进度」当成绘制期 alpha 参与每个扇区的着色，
/// 于是淡入进度为 0 时首帧画出来接近空白。窗口刚被映射到屏幕时合成表面本来就是空的，
/// 两者叠加就成了「轮盘消失一瞬」的闪烁。
/// 把淡入从「绘制期 alpha」搬到「窗口级 Opacity」之后：
///   · 图层表面在任何时刻都是完整轮盘（有内容，不会空）；
///   · 淡入只是整窗透明度，0→1 平滑，观感明显；
///   · 二者互不干扰，不需要在绘制前抢时间决定画什么。
///
/// 几何与配色仍复用 Core 的既有抽象（IWheelLayout / ISegmentStyleResolver），
/// 本类只负责「怎么画」，不假设具体布局与配色。</summary>
internal static class WheelPainter
{
    /// <summary>开发期：对「绘制器实际使用的段 0 路径」做一次性诊断。
    /// 圆角丢失这类问题必须量**绘制这条路径**，量别的路径会得出错误结论（踩过）。</summary>
    private static bool _diagnosed;

    /// <summary>开发期：绘制输出日志只打一次。</summary>
    private static bool _loggedPaint;

    /// <summary>输出段 0 绘制路径的关键指标。</summary>
    private static void DiagnoseOnce(SegmentPath path, WheelConfig config,
        SegmentShape shape, Point center)                                       // 绘制路径一次性诊断 //
    {
        if (_diagnosed) return;
        _diagnosed = true;

        var poly = path.ToPolygon();
        int n = poly.Length;
        double minCurv = double.MaxValue;
        double maxTurn = 0;
        for (int i = 0; i < n; i++)
        {
            var p1 = poly[(i - 1 + n) % n]; var p2 = poly[i]; var p3 = poly[(i + 1) % n];
            double ux = p2.X - p1.X, uy = p2.Y - p1.Y, vx = p3.X - p2.X, vy = p3.Y - p2.Y;
            double lu = Math.Sqrt(ux * ux + uy * uy), lv = Math.Sqrt(vx * vx + vy * vy);
            if (lu > 1e-9 && lv > 1e-9)
            {
                double cs = Math.Clamp((ux * vx + uy * vy) / (lu * lv), -1, 1);
                maxTurn = Math.Max(maxTurn, Math.Acos(cs) * 180 / Math.PI);
            }
            double ax = p1.X, ay = p1.Y, bx = p2.X, by = p2.Y, cx = p3.X, cy = p3.Y;
            double d = 2 * (ax * (by - cy) + bx * (cy - ay) + cx * (ay - by));
            if (Math.Abs(d) < 1e-12) continue;
            double ox = ((ax * ax + ay * ay) * (by - cy) + (bx * bx + by * by) * (cy - ay)
                       + (cx * cx + cy * cy) * (ay - by)) / d;
            double oy = ((ax * ax + ay * ay) * (cx - bx) + (bx * bx + by * by) * (ax - cx)
                       + (cx * cx + cy * cy) * (bx - ax)) / d;
            double cr = Math.Sqrt((ox - bx) * (ox - bx) + (oy - by) * (oy - by));
            if (cr < minCurv) minCurv = cr;
        }

        var corners = AnnularLayout.ResolveCorners(config, 0);
        DebugLog.Write($"【绘制诊断】段0 内={shape.InnerRadius:F2} 外={shape.OuterRadius:F2} " +
                       $"圆心=({center.X:F1},{center.Y:F1}) 点数={n} 命令数={path.Commands.Length}");
        DebugLog.Write($"【绘制诊断】实测最小曲率半径={minCurv:F3} 最大转角={maxTurn:F2}° " +
                       $"（圆角存在时应明显小于内径 {shape.InnerRadius:F2}）");
        DebugLog.Write($"【绘制诊断】圆角设置 内起={corners.InnerStart.Value:F3}/{corners.InnerStart.Unit} " +
                       $"All={config.Style.DefaultCorners.All.Value:F3}/{config.Style.DefaultCorners.All.Unit}");

        // 关键中间量：Limit 上限、Resolve 后的半径、以及按相切关系由角 A 反算的应有半径。
        double radialEdge = Math.Max(1, shape.OuterRadius - shape.InnerRadius);
        double sweepRad = Math.Abs(shape.SweepAngle) * Math.PI / 180.0;
        double outerArc = sweepRad * shape.OuterRadius;
        double innerArc = sweepRad * shape.InnerRadius;
        double rLimit = Math.Min(radialEdge, Math.Min(outerArc, innerArc)) * 0.45;
        double resolved = corners.InnerStart.Resolve(rLimit, shape.InnerRadius);
        double sinA = Math.Sin(Math.Clamp(corners.InnerStart.Value, 0, 80) * Math.PI / 180.0);
        double expectFromAngle = shape.InnerRadius * sinA / (1 - sinA);
        DebugLog.Write($"【绘制诊断】径向边={radialEdge:F2} 外弧长={outerArc:F2} 内弧长={innerArc:F2} " +
                       $"rLimit={rLimit:F3}");
        DebugLog.Write($"【绘制诊断】Resolve(rLimit,内径)={resolved:F3}   按角A反算应有={expectFromAngle:F3}   " +
                       $"两者相差={expectFromAngle - resolved:F3}");

        // 更可靠的判据：**圆角弧上的点会落在内径以内**（圆角是朝扇区内部凹进去的）。
        // 「三点外接圆」在密集折线上会被浮点噪声放大，不适合判「有没有圆角」。
        // 同时统计内弧上的点：它们应严格等于内径（用于确认主弧本身没错）。
        double minR = double.MaxValue, maxR = 0;
        int belowInner = 0, onInner = 0, onOuter = 0, between = 0;
        foreach (var p in poly)
        {
            double r = Math.Sqrt((p.X - center.X) * (p.X - center.X) + (p.Y - center.Y) * (p.Y - center.Y));
            if (r < minR) minR = r;
            if (r > maxR) maxR = r;
            if (r < shape.InnerRadius - 1.0) belowInner++;       // 圆角弧（凹入内径以内）
            else if (Math.Abs(r - shape.InnerRadius) <= 1.0) onInner++;
            else if (Math.Abs(r - shape.OuterRadius) <= 1.0) onOuter++;
            else between++;
        }
        DebugLog.Write($"【绘制诊断】半径范围=[{minR:F2},{maxR:F2}]  内径={shape.InnerRadius:F2} 外径={shape.OuterRadius:F2}");
        DebugLog.Write($"【绘制诊断】点数分布：小于内径={belowInner}  在内弧上={onInner}  " +
                       $"在外弧上={onOuter}  其余={between}");
        DebugLog.Write($"【绘制诊断】判定：{(belowInner > 0 ? "◀ 圆角弧存在（有凹入内径的点）" : "◀ 没有圆角弧！")}");
    }

    /// <summary>把整个轮盘画到指定 DrawingContext 上。</summary>
    public static void Paint(DrawingContext dc, WheelConfig config, IWheelLayout layout,
        WheelLayoutResult layoutResult, ISegmentStyleResolver styleResolver,
        WheelVisualState state, Point center, BackdropPattern? backdrop = null)   // 绘制轮盘 //
    {
        int n = config.Segments.Count;
        if (n <= 0) return;

        var style = config.Style;

        // 扇区整体不透明度：只取配置值，作用于**未选中**的扇区。
        // 选中扇区的不透明度由配色器按「选中不透明度」这个绝对值给出，不受本值影响。
        // 与淡入的分工不变：整窗 Opacity 只负责淡入 0→1，本值只负责最终不透明度。
        double sectorOpacity = Math.Clamp(style.Opacity, 0.1, 1.0);

        // 图层材质（毛玻璃）需要「整块画布」的矩形 —— 抓来的背景图正好铺满它。
        //
        // 这里刻意用 [0,0,2R,2R] 而不是「以圆心为中心」：运行时的抓图覆盖的是**整个窗口矩形**，
        // 而窗口就是这块画布；窗口被工作区夹紧时圆心并不在画布正中，
        // 若按圆心居中摆放，贴图就会整体错位。预览走的是 WheelRenderer，那边按圆心居中。
        double panel = PanelRadiusOf(config);
        var bounds = new Rect(0, 0, panel * 2, panel * 2);

        // 底衬：形状交给布局决定（圆环是整圆、圆弧是扇形），材质决定这一层画什么。
        // 「无背景」由 MaterialPainter 直接跳过，不会再出现「选了无背景反而铺一层实心圆盘」。
        var backdropPoints = layout.BuildBackdrop(config, layoutResult, center.X, center.Y);
        if (backdropPoints is { Length: >= 3 })
        {
            var bg = BackgroundResolver.ForWheelBackdrop(config, layoutResult);
            MaterialPainter.DrawLayer(dc, BuildPolygon(backdropPoints), bounds, style.PrimaryColor,
                Math.Clamp(style.BackdropOpacity, 0, 1), style.BackdropMaterial, backdrop,
                bg.Image, bg.RectAt(center.X, center.Y));
        }

        bool showText = style.HideTextAboveSegments <= 0 || n <= style.HideTextAboveSegments;

        for (int i = 0; i < layoutResult.Shapes.Length; i++)
        {
            var shape = layoutResult.Shapes[i];
            if (!shape.IsActive) continue;
            if (shape.Index < 0 || shape.Index >= n) continue;

            bool selected = shape.Index == state.SelectedIndex;
            // globalAlpha 传「扇区不透明度」；选中扇区的最终不透明度由配色器改用
            // 「选中不透明度」绝对值，不受本值缩放。绘制期仍不乘任何淡入进度。
            var visual = styleResolver.Resolve(config, shape.Index, selected,
                globalAlpha: sectorOpacity, animatedAlpha: state.GetAlpha(shape.Index));

            // 选中态扩大：几何层据此重算外半径。
            // 二级目录要被夹在二级内圈以内，否则长出来的那一截会压在二级扇区上。
            var grown = shape with
            {
                OuterRadius = SubMenuGeometry.ClampOuterForSubMenu(config, shape.Index,
                    shape.OuterRadius * (1 + visual.GrowRatio)),
            };

            var path = layout.BuildPath(config, grown, center.X, center.Y);
            if (shape.Index == 0) DiagnoseOnce(path, config, grown, center);
            var geometry = BuildGeometry(path);

            // 扇区填充同样走材质；有背景图时材质不生效但不透明度仍然生效。
            var bg = BackgroundResolver.ForSegment(config, layout, shape, selected);
            MaterialPainter.DrawLayer(dc, geometry, bounds, visual.Fill, visual.Alpha,
                style.SegmentMaterial, backdrop, bg.Image, bg.RectAt(center.X, center.Y));

            if (style.StrokeWidth > 0.01)
            {
                var pen = new Pen(ColorBridge.Brush(visual.Stroke), style.StrokeWidth);
                pen.Freeze();
                dc.DrawGeometry(null, pen, geometry);
            }

            if (shape.Index == 0 && !_loggedPaint)
            {
                _loggedPaint = true;
                DebugLog.Write($"【绘制输出】段0 填充={visual.Fill.A},{visual.Fill.R},{visual.Fill.G},{visual.Fill.B} " +
                               $"描边宽={style.StrokeWidth:F2} 几何空={geometry.IsEmpty()} " +
                               $"外半径={grown.OuterRadius:F2} 圆心=({center.X:F1},{center.Y:F1}) " +
                               $"背景材质={style.BackdropMaterial} 功能区材质={style.SegmentMaterial}");
            }

            if (showText) PaintLabel(dc, config, shape.Index, grown, visual, center);
        }

        // 二级环画在一级环之后：它在外圈之外，先画会被底衬压住边缘。
        SubMenuRenderer.Draw(dc, config, layoutResult, styleResolver, state, center,
            bounds, backdrop, showText);
    }

    /// <summary>整块画布的半径：口径统一走 WheelMetrics，二级环伸得比一级外圈更远时也要覆盖到。</summary>
    private static double PanelRadiusOf(WheelConfig config)                     // 取画布半径 //
        => WheelMetrics.PanelRadius(config);

    /// <summary>扇区路径转 WPF 几何体。</summary>
    private static Geometry BuildGeometry(SegmentPath path)                     // 路径转几何体 //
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
                    true, false);
            }
            if (lines.Count > 0) ctx.PolyLineTo(lines, true, false);
        }
        geo.Freeze();
        return geo;
    }

    /// <summary>点序列转几何体（用于底衬）。</summary>
    private static Geometry BuildPolygon((double X, double Y)[] points)         // 点序列转几何体 //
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

    /// <summary>绘制扇区的图标与文字。
    ///
    /// 文字颜色取配色器给出的 visual.Text（已含整体不透明度与选中态淡化），
    /// 不再直接用 style.TextColor —— 否则调低不透明度时扇区变透明而文字依旧实心。
    ///
    /// **宽度裁剪不在这里做**：统一交给 Core 的 <see cref="SegmentLabel"/>，
    /// 与设置界面的预览共用同一份 —— 原先这里没有宽度约束，长标题会冲出扇区。</summary>
    private static void PaintLabel(DrawingContext dc, WheelConfig config, int index,
        SegmentShape shape, SegmentVisual visual, Point center)                // 绘制文字与图标 //
    {
        var action = config.Segments[index].Action;
        SegmentLabel.Draw(dc, action.Glyph, action.ResolveTitle(),
                          Core.ColorBridge.Brush(visual.Text), shape, center);
    }
}