using System.Windows;
using System.Windows.Media;

namespace ConvenientRightClick.Core;

/// <summary>一个背景目标的轮廓与外接矩形。
///
/// 轮廓坐标已经**平移到外接矩形左上角为原点**：截取窗口按这个坐标画边框，
/// 截取结果也是同一坐标系。渲染时把图贴到
/// 「圆心 + <see cref="OffsetX"/>/<see cref="OffsetY"/>」处的矩形上即可 ——
/// 位置信息完全由形状决定，配置里不需要存任何坐标，
/// 也就不会出现「配置里的变换与渲染时的变换不一致」这类经典错位。</summary>
public sealed class BackgroundOutline
{
    /// <summary>构造轮廓描述。</summary>
    public BackgroundOutline(Geometry shape, Rect bounds, double offsetX, double offsetY)   // 构造轮廓 //
    {
        Shape = shape;
        Bounds = bounds;
        OffsetX = offsetX;
        OffsetY = offsetY;
    }

    /// <summary>目标轮廓（闭合几何，仅用于描边与裁剪）。</summary>
    public Geometry Shape { get; }

    /// <summary>外接矩形尺寸（原点为 (0,0)）。</summary>
    public Rect Bounds { get; }

    /// <summary>外接矩形左上角相对轮盘圆心的偏移。</summary>
    public double OffsetX { get; }

    /// <summary>外接矩形左上角相对轮盘圆心的偏移。</summary>
    public double OffsetY { get; }

    /// <summary>把外接矩形放到指定圆心处，得到贴图用的屏幕矩形。</summary>
    public Rect RectAt(double centerX, double centerY)                          // 贴图矩形 //
        => new(centerX + OffsetX, centerY + OffsetY, Bounds.Width, Bounds.Height);
}

/// <summary>按目标解析背景轮廓，供截取窗口与渲染层共用同一套几何。</summary>
public static class BackgroundOutlines
{
    /// <summary>取某个功能区在指定状态下的轮廓（自行解析布局，供设置界面使用）。</summary>
    public static BackgroundOutline? ForSegment(WheelConfig config, int index, bool selected)   // 取功能区轮廓 //
    {
        var layout = WheelLayoutFactory.Create(config);
        var result = layout.Compute(config);
        if (index < 0 || index >= result.Shapes.Length) return null;
        var shape = result.Shapes[index];
        if (!shape.IsActive) return null;
        return ForShape(config, layout, shape, selected);
    }

    /// <summary>用调用方已经算好的扇区几何取轮廓（渲染层每帧都要用，避免重复算布局）。</summary>
    public static BackgroundOutline? ForShape(WheelConfig config, IWheelLayout layout,
        SegmentShape shape, bool selected)                                      // 按已算好的几何取轮廓 //
    {
        double grow = selected ? config.Style.SelectGrowRatio : 0;
        // 与渲染器同一口径：二级目录的外半径要夹在它自己二级内圈以内。
        // 两边口径不一致的话，背景图会盖到二级扇区上。
        var grown = shape with
        {
            OuterRadius = SubMenuGeometry.ClampOuterForSubMenu(config, shape.Index,
                shape.OuterRadius * (1 + grow)),
        };
        // 圆心取 (0,0)：轮廓坐标随后会整体平移到外接矩形，圆心放在哪不影响结果。
        var path = layout.BuildPath(config, grown, 0, 0);
        return Translate(path.ToPolygon());
    }

    /// <summary>取二级扇区的背景轮廓。与一级的区别只有两处：圆角取二级自己的设置、
    /// 路径直接按圆环扇区生成（二级环不受一级布局种类影响）。</summary>
    public static BackgroundOutline? ForSubShape(WheelConfig config, int parentIndex,
        SegmentShape shape, bool selected)                                      // 取二级扇区背景轮廓 //
    {
        double grow = selected ? config.Style.SelectGrowRatio : 0;
        var grown = shape with { OuterRadius = shape.OuterRadius * (1 + grow) };
        var c = SubMenuGeometry.ResolveCorners(config, parentIndex);
        // 圆心取 (0,0)：轮廓坐标随后会整体平移到外接矩形，圆心放在哪不影响结果。
        var path = SegmentOutlineBuilder.BuildAnnularPath(config, 0, 0,
            grown.InnerRadius, grown.OuterRadius, grown.StartAngle, grown.SweepAngle,
            c.OuterStart, c.InnerStart, c.InnerEnd, c.OuterEnd);
        return Translate(path.ToPolygon());
    }

    /// <summary>取整盘背景的轮廓（与底衬形状一致：圆环是整圆、圆弧是扇形）。</summary>
    public static BackgroundOutline? ForWheelBackdrop(WheelConfig config, WheelLayoutResult? result = null)   // 取整盘背景轮廓 //
    {
        var layout = WheelLayoutFactory.Create(config);
        var computed = result ?? layout.Compute(config);
        var points = layout.BuildBackdrop(config, computed, 0, 0);
        if (points == null || points.Length < 3) return null;
        return Translate(points);
    }

    /// <summary>把点序列平移成以外接矩形左上角为原点，并生成几何体。</summary>
    private static BackgroundOutline Translate((double X, double Y)[] points)   // 平移到外接矩形原点 //
    {
        var raw = SegmentGeometry.Bounds(points);
        var moved = new Point[points.Length];
        for (int i = 0; i < points.Length; i++)
        {
            moved[i] = new Point(points[i].X - raw.X, points[i].Y - raw.Y);
        }

        var geo = new StreamGeometry();
        using (var ctx = geo.Open())
        {
            ctx.BeginFigure(moved[0], true, true);
            for (int i = 1; i < moved.Length; i++) ctx.LineTo(moved[i], true, false);
        }
        geo.Freeze();
        return new BackgroundOutline(geo, new Rect(0, 0, raw.Width, raw.Height), raw.X, raw.Y);
    }
}
