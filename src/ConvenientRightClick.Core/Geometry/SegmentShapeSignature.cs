using System.Globalization;
using System.Text;

namespace ConvenientRightClick.Core;

/// <summary>功能区形状指纹。
///
/// 需求：「一旦调整对应功能区的形状，就要返回那个功能区它没设置背景的样子」。
///
/// 实现方式是**指纹校验**而不是「谁改了谁去清理」：截取背景时记下该扇区当时的形状指纹，
/// 渲染前重算并比对，不一致就不画这张背景。好处有三，且都是事件清理做不到的：
///
///   1. 只影响真正变了的那一格 —— 改权重让第 3 格角度变了，只有第 3 格失效，其余照旧；
///   2. **可逆** —— 把参数改回去指纹重新匹配，背景自己就回来了，不必重新截取；
///   3. 不会漏 —— 以后新增任何影响形状的参数，只要进指纹就自动生效。
///
/// 指纹**不含圆心位置**：截取结果以外接矩形为坐标系，轮盘画在屏幕哪里都不影响贴图。
/// 也**不含颜色/不透明度/文字**：那些不改变形状，改它们不该让背景失效。</summary>
public static class SegmentShapeSignature
{
    /// <summary>算出一个扇区在指定状态下的形状指纹。索引非法时返回空串（表示永不匹配）。</summary>
    public static string Of(WheelConfig config, int index, bool selected)       // 计算扇区形状指纹 //
    {
        var layout = WheelLayoutFactory.Create(config);
        var result = layout.Compute(config);
        if (index < 0 || index >= result.Shapes.Length) return string.Empty;
        var shape = result.Shapes[index];
        if (!shape.IsActive) return string.Empty;
        return Of(config, shape, selected);
    }

    /// <summary>用调用方已经算好的扇区几何计算指纹（渲染层每帧都要用，避免重复算布局）。</summary>
    public static string Of(WheelConfig config, SegmentShape shape, bool selected)   // 按已算好的几何算指纹 //
    {
        if (!shape.IsActive) return string.Empty;

        // 选中时外半径要乘上突出量：两种状态的外接矩形不同，指纹当然也必须不同。
        // 二级目录还要夹到二级内圈以内 —— 口径必须与渲染器一致，
        // 否则背景图的失效判断会按一个渲染时根本不存在的形状来算。
        double grow = selected ? config.Style.SelectGrowRatio : 0;
        double outer = SubMenuGeometry.ClampOuterForSubMenu(config, shape.Index,
            shape.OuterRadius * (1 + grow));

        return Compose(shape.StartAngle, shape.SweepAngle, shape.InnerRadius, outer,
            config.Style.GapDegrees, AnnularLayout.ResolveCorners(config, shape.Index));
    }

    /// <summary>算一个二级扇区的形状指纹。
    ///
    /// 与一级走同一套拼装（<see cref="Compose"/>），只有两处不同：
    /// 圆角取二级自己的设置、半径不参与二级目录的夹取（二级扇区本身就是叶子）。
    /// **起始角在指纹里**，而它由父扇区的中心线决定 —— 父扇区一挪位置指纹就变，
    /// 旧背景自动不画，这正是需求要的效果。</summary>
    public static string OfSub(WheelConfig config, int parentIndex, SegmentShape shape, bool selected)   // 计算二级扇区指纹 //
    {
        if (!shape.IsActive) return string.Empty;
        if (parentIndex < 0 || parentIndex >= config.Segments.Count) return string.Empty;

        double grow = selected ? config.Style.SelectGrowRatio : 0;
        double outer = shape.OuterRadius * (1 + grow);

        return Compose(shape.StartAngle, shape.SweepAngle, shape.InnerRadius, outer,
            config.Style.GapDegrees, SubMenuGeometry.ResolveCorners(config, parentIndex));
    }

    /// <summary>一级与二级共用的指纹拼装：只由**形状**决定，
    /// 不含圆心位置、颜色、不透明度、文字。</summary>
    public static string Compose(double startAngle, double sweepAngle, double innerRadius,
        double outerRadius, double gapDegrees,
        (CornerRadius OuterStart, CornerRadius InnerStart, CornerRadius InnerEnd, CornerRadius OuterEnd) corners)   // 拼装形状指纹 //
    {
        var inv = CultureInfo.InvariantCulture;
        var sb = new StringBuilder(96);
        sb.Append(startAngle.ToString("F3", inv)).Append('|');
        sb.Append(sweepAngle.ToString("F3", inv)).Append('|');
        sb.Append(innerRadius.ToString("F3", inv)).Append('|');
        sb.Append(outerRadius.ToString("F3", inv)).Append('|');
        sb.Append(gapDegrees.ToString("F3", inv)).Append('|');
        AppendCorner(sb, corners.OuterStart);
        AppendCorner(sb, corners.InnerStart);
        AppendCorner(sb, corners.InnerEnd);
        AppendCorner(sb, corners.OuterEnd);
        return sb.ToString();

        static void AppendCorner(StringBuilder sb, CornerRadius corner)
        {
            var inv = CultureInfo.InvariantCulture;
            sb.Append(corner.Value.ToString("F3", inv)).Append('/').Append((int)corner.Unit).Append('|');
        }
    }

    /// <summary>整盘背景的形状指纹：整盘轮廓只由内外半径决定。</summary>
    public static string WholeBackdrop(WheelConfig config)                      // 计算整盘背景指纹 //
    {
        var inv = CultureInfo.InvariantCulture;
        return "whole:" + config.Style.OuterRadius.ToString("F3", inv) + "/" +
               config.Style.InnerRadius.ToString("F3", inv);
    }
}
