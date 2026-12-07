using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace ConvenientRightClick.Core;

/// <summary>轮盘绘制器：设置界面的预览与运行时的实际渲染共用本类，保证所见即所得。
/// 本类不假设任何具体几何与配色 —— 几何来自 IWheelLayout，配色来自 ISegmentStyleResolver，
/// 因此新增布局或配色方案时无需修改本文件。</summary>
public static class WheelRenderer
{
    /// <summary>绘制整个轮盘，包含背景、扇区、选中态与文字。</summary>
    public static void Draw(DrawingContext dc, WheelConfig config, WheelVisualState state,
        Point center, double reveal = 1.0, BackdropPattern? backdrop = null)   // 绘制完整轮盘 //
    {
        if (config.Segments.Count <= 0) return;

        var layout = WheelLayoutFactory.Create(config);
        var styleResolver = SegmentStyleFactory.Create(config);
        Draw(dc, config, layout, styleResolver, state, center, reveal, backdrop);
    }

    /// <summary>使用调用方给定的布局与配色绘制轮盘，便于复用已算好的实例。</summary>
    public static void Draw(DrawingContext dc, WheelConfig config, IWheelLayout layout,
        ISegmentStyleResolver styleResolver, WheelVisualState state, Point center, double reveal = 1.0,
        BackdropPattern? backdrop = null)   // 用指定布局与配色绘制 //
    {
        int n = config.Segments.Count;
        if (n <= 0) return;

        var style = config.Style;
        var layoutResult = layout.Compute(config);

        // 扇区整体不透明度：只取配置值。
        // 淡入（reveal）改用整层透明度下发，这样「选中不透明度」这个绝对值也能一起淡入，
        // 而不会被卷进「全局不透明度 × 衰减比例」的老式乘法里。
        double globalAlpha = Math.Clamp(style.Opacity, 0.1, 1.0);

        // 图层材质需要「整块画布」的矩形：毛玻璃的内容就铺满它。
        // 注意这里必须**以轮盘圆心为中心**，不能写成 (0,0,2R,2R)：
        // 预览把轮盘画在控件中心，写成左上角对齐会让矩形整体偏出去，
        // 扇区被裁掉之后看起来就是「只有靠近原点的那一个扇区被填充」。
        // 半径口径统一走 WheelMetrics —— 二级环可能比一级外圈更大，漏了就会被裁掉。
        double panel = WheelMetrics.PanelRadius(config);
        var bounds = new Rect(center.X - panel, center.Y - panel, panel * 2, panel * 2);

        dc.PushOpacity(Math.Clamp(reveal, 0, 1));
        try
        {
            DrawBackdrop(dc, config, layout, layoutResult, style, center, bounds, backdrop);

            bool showText = style.HideTextAboveSegments <= 0 || n <= style.HideTextAboveSegments;

            foreach (var shape in layoutResult.Shapes)
            {
                if (!shape.IsActive) continue;
                if (shape.Index < 0 || shape.Index >= n) continue;

                bool selected = shape.Index == state.SelectedIndex;
                double animatedAlpha = state.GetAlpha(shape.Index);

                // 选中态扩大：由配色器给出扩大量，几何层据此重算外半径。
                // 二级目录要被夹在二级内圈以内，否则长出来的那一截会压在二级扇区上。
                var visual = styleResolver.Resolve(config, shape.Index, selected, globalAlpha, animatedAlpha);
                var grown = shape with
                {
                    OuterRadius = SubMenuGeometry.ClampOuterForSubMenu(config, shape.Index,
                        shape.OuterRadius * (1 + visual.GrowRatio)),
                };

                var path = layout.BuildPath(config, grown, center.X, center.Y);
                var geometry = SegmentGeometry.Build(path);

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

                if (showText)
                {
                    DrawSegmentLabel(dc, config, shape.Index, grown, visual, center, style);
                }
            }

            // 二级环画在一级环之后：它在外圈之外，先画会被底衬压住边缘。
            SubMenuRenderer.Draw(dc, config, layoutResult, styleResolver, state, center,
                bounds, backdrop, showText);
        }
        finally
        {
            dc.Pop();
        }
    }

    /// <summary>绘制底衬，形状由布局决定，材质决定画什么。
    /// 底衬只用「背景不透明度」，与扇区不透明度相互独立。</summary>
    private static void DrawBackdrop(DrawingContext dc, WheelConfig config, IWheelLayout layout,
        WheelLayoutResult layoutResult, WheelStyleConfig style, Point center, Rect bounds,
        BackdropPattern? backdrop)   // 绘制布局底衬 //
    {
        var points = layout.BuildBackdrop(config, layoutResult, center.X, center.Y);
        if (points == null || points.Length < 3) return;

        // 整盘背景（模式为 Whole 时）优先于材质；不透明度仍然生效。
        var bg = BackgroundResolver.ForWheelBackdrop(config, layoutResult);
        MaterialPainter.DrawLayer(dc, SegmentGeometry.BuildPolygon(points), bounds, style.PrimaryColor,
            Math.Clamp(style.BackdropOpacity, 0, 1), style.BackdropMaterial, backdrop,
            bg.Image, bg.RectAt(center.X, center.Y));
    }

    /// <summary>绘制单个扇区的图标与文字 —— 转交 Core 的 <see cref="SegmentLabel"/>。
    ///
    /// 这里是预览路径；运行时另有 WheelPainter，两者以前各写了一套画字代码，
    /// 于是"预览里裁了、运行时没裁"。现在只有 SegmentLabel 一份实现。</summary>
    private static void DrawSegmentLabel(DrawingContext dc, WheelConfig config, int index,
        SegmentShape shape, SegmentVisual visual, Point center, WheelStyleConfig style)   // 绘制扇区文字与图标 //
    {
        var action = config.Segments[index].Action;
        SegmentLabel.Draw(dc, action.Glyph, action.ResolveTitle(),
                          ColorBridge.Brush(visual.Text), shape, center);
    }
}