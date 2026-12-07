using System.Windows;
using System.Windows.Media;

namespace ConvenientRightClick.Core;

/// <summary>二级扇区的绘制：预览与运行时共用这一份。
///
/// 二级扇区沿用**父扇区**的配色（同一个配色器索引），这样二级环的颜色与它所属的
/// 一级扇区天然一致，不需要再单独配一套颜色；只有「选中哪一个二级扇区」是独立状态。
///
/// 绘制发生在**一级环画完之后**：二级环在外圈之外，压不到一级扇区；
/// 反过来先画二级会被一级的底衬盖住边缘。</summary>
public static class SubMenuRenderer
{
    /// <summary>绘制当前展开的二级环；没有展开时什么都不做。
    ///
    /// <paramref name="bounds"/> 是图层材质（毛玻璃）需要的整块画布矩形，
    /// 由调用方给出 —— 预览按圆心居中，运行时按窗口左上角对齐，两者口径不同。</summary>
    public static void Draw(DrawingContext dc, WheelConfig config, WheelLayoutResult layout,
        ISegmentStyleResolver styleResolver, WheelVisualState state, Point center,
        Rect bounds, BackdropPattern? backdrop, bool showText)                   // 绘制二级环 //
    {
        int parent = state.SelectedIndex;
        if (!SubMenuGeometry.IsExpandable(config, parent)) return;
        if (parent >= layout.Shapes.Length) return;

        var parentShape = layout.Shapes[parent];
        if (!parentShape.IsActive) return;

        var shapes = SubMenuGeometry.Compute(config, parentShape);
        if (shapes.Length == 0) return;

        var style = config.Style;
        var sub = config.Segments[parent].SubMenu!;
        var corners = SubMenuGeometry.ResolveCorners(config, parent);
        double sectorOpacity = Math.Clamp(style.Opacity, 0.1, 1.0);

        for (int i = 0; i < shapes.Length; i++)
        {
            var shape = shapes[i];
            bool selected = i == state.SelectedSubIndex;

            // 配色取父扇区索引：二级扇区不单独配色，只区分选没选中。
            var visual = styleResolver.Resolve(config, parent, selected, sectorOpacity,
                state.GetSubAlpha(i));
            var grown = shape with { OuterRadius = shape.OuterRadius * (1 + visual.GrowRatio) };

            var path = SegmentOutlineBuilder.BuildAnnularPath(config, center.X, center.Y,
                grown.InnerRadius, grown.OuterRadius, grown.StartAngle, grown.SweepAngle,
                corners.OuterStart, corners.InnerStart, corners.InnerEnd, corners.OuterEnd);
            var geometry = SegmentGeometry.Build(path);

            // 背景与一级同一套逻辑：按形状指纹校验，对不上就不画。
            var bg = BackgroundResolver.ForSubItem(config, parent, i, grown, selected);
            MaterialPainter.DrawLayer(dc, geometry, bounds, visual.Fill, visual.Alpha,
                style.SegmentMaterial, backdrop, bg.Image, bg.RectAt(center.X, center.Y));

            if (style.StrokeWidth > 0.01)
            {
                var pen = new Pen(ColorBridge.Brush(visual.Stroke), style.StrokeWidth);
                pen.Freeze();
                dc.DrawGeometry(null, pen, geometry);
            }

            if (!showText) continue;

            var action = i < sub.Items.Count ? sub.Items[i].Action : ActionConfig.Empty();
            SegmentLabel.Draw(dc, action.Glyph, action.ResolveTitle(),
                              ColorBridge.Brush(visual.Text), grown, center);
        }
    }
}
