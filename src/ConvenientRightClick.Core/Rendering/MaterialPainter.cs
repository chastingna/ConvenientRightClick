using System.Windows;
using System.Windows.Media;

namespace ConvenientRightClick.Core;

/// <summary>轮盘背后画面的取样结果，供「毛玻璃」材质使用。
///
/// 图像必须**恰好覆盖整个绘制面板**（正方形，对应面板矩形 `[0,0,PanelRadius*2]`），
/// 这样渲染层不需要知道窗口位置与 DPI 就能把它贴对位置 —— 分层窗口的抓图坐标
/// 与绘制坐标一旦混用就会错位，这里用「同坐标系」的约定从根上避免。</summary>
public sealed class BackdropPattern
{
    /// <summary>背后的画面（通常已经模糊过）。null 表示取样不可用。</summary>
    public ImageSource? Image { get; init; }

    /// <summary>取样不可用时用来代表「这一层背后是什么颜色」的纯色。
    /// 预览面板就是一块纯色，模糊它与直接用它的颜色没有区别，
    /// 因此预览据此渲染出来的毛玻璃与运行时是一致的，不会骗人。</summary>
    public ArgbColor FallbackColor { get; init; } = new(255, 27, 29, 35);

    /// <summary>是否真的带图。</summary>
    public bool HasImage => Image != null;
}

/// <summary>按材质把一个图层画到给定几何上。
///
/// 材质决定「这一层画什么」，各层自己的不透明度决定「这一层有多不透明」，两者正交：
///
/// | 材质   | 纯色 0% | 纯色 100% | 毛玻璃 100%            |
/// |--------|---------|-----------|------------------------|
/// | 效果   | 看不见  | 完全不透明 | 完全不透明的磨砂画面    |
///
/// 毛玻璃固定混入 40% 的层颜色（<see cref="GlassColorMix"/>）：不混的话整层没有任何
/// 色彩区分，扇区之间就只能靠描边分辨了。这是纯观感系数，不是物理量。</summary>
public static class MaterialPainter
{
    /// <summary>毛玻璃里混入层颜色的固定权重。</summary>
    public const double GlassColorMix = 0.4;

    /// <summary>把一层画到指定几何上（几何之外会被裁掉）。</summary>
    /// <param name="dc">绘制上下文。</param>
    /// <param name="geometry">该层的形状，用作裁剪。</param>
    /// <param name="bounds">整块画布的矩形（毛玻璃图像就是铺满它的）。</param>
    /// <param name="color">该层的颜色（纯色填充色 / 毛玻璃的着色）。</param>
    /// <param name="alpha">该层的最终不透明度 0..1。</param>
    /// <param name="material">材质。</param>
    /// <param name="pattern">背后画面取样，可为 null。</param>
    /// <param name="background">该层自己的背景图；非 null 时**材质不再生效**，但不透明度仍然生效。</param>
    /// <param name="backgroundBounds">背景图的落位矩形（背景图是按外接矩形裁出来的粒度）。</param>
    public static void DrawLayer(DrawingContext dc, Geometry geometry, Rect bounds,
        ArgbColor color, double alpha, WheelMaterial material, BackdropPattern? pattern,
        ImageSource? background = null, Rect? backgroundBounds = null)   // 按材质绘制一个图层 //
    {
        // 「有背景 → 材质不生效」：材质只决定**没有背景时**画什么。
        // 因此材质为「无」时只要还有背景图，这一层照样要画 ——
        // 否则用户把材质切成「无背景」会把辛苦截的背景一起弄没。
        if (material == WheelMaterial.None && background == null) return;
        double a = Math.Clamp(alpha, 0, 1);
        if (a <= 0.0005) return;

        // 旧配置里的 0（旧「亚克力」）按毛玻璃渲染 —— 分层窗口用不了系统背景材质。
        bool glass = material is WheelMaterial.Blur or WheelMaterial.Acrylic;

        // 传入的层颜色**自带 alpha**（配色器已经把该层的不透明度乘进去了）。
        // 这里必须先把 alpha 抹掉、只留 RGB 当颜料，否则会变成 alpha × alpha。
        // 这个错误在屏幕实测上表现为「实测不透明度 ≈ 设定值的平方」（0.5 → 0.25），
        // 只看渲染代码是发现不了的。
        var paint = new ArgbColor(255, color.R, color.G, color.B);

        dc.PushClip(geometry);
        dc.PushOpacity(a);

        if (background != null)
        {
            var target = backgroundBounds ?? bounds;
            var brush = new ImageBrush(background)
            {
                Stretch = Stretch.Fill,
                TileMode = TileMode.None,
                AlignmentX = AlignmentX.Left,
                AlignmentY = AlignmentY.Top,
            };
            RenderOptions.SetBitmapScalingMode(brush, BitmapScalingMode.HighQuality);
            brush.Freeze();
            dc.DrawRectangle(brush, null, target);
        }
        else if (glass && pattern?.Image is { } image)
        {
            var brush = new ImageBrush(image)
            {
                Stretch = Stretch.Fill,
                TileMode = TileMode.None,
                AlignmentX = AlignmentX.Left,
                AlignmentY = AlignmentY.Top,
            };
            // 抓来的图比画布小得多，放大时必须用高质量插值，否则会看到明显的马赛克块。
            RenderOptions.SetBitmapScalingMode(brush, BitmapScalingMode.HighQuality);
            brush.Freeze();
            dc.DrawRectangle(brush, null, bounds);

            // 颜色以固定权重混入，避免毛玻璃层完全没有色彩区分。
            dc.DrawRectangle(ColorBridge.Brush(paint.ScaleAlpha(GlassColorMix)), null, bounds);
        }
        else if (glass)
        {
            // 拿不到背后画面（预览、或抓图失败）：用「背后代表色 + 层色」的混合当作这一层的内容。
            var fallback = pattern?.FallbackColor ?? paint;
            dc.DrawRectangle(ColorBridge.Brush(Mix(fallback, paint, GlassColorMix)), null, bounds);
        }
        else
        {
            dc.DrawRectangle(ColorBridge.Brush(paint), null, bounds);
        }

        dc.Pop();
        dc.Pop();
    }

    /// <summary>按权重把前景色混进背景色（两者都按不透明处理）。</summary>
    public static ArgbColor Mix(ArgbColor back, ArgbColor front, double weight)   // 按权重混合两个颜色 //
    {
        double w = Math.Clamp(weight, 0, 1);
        byte Ch(byte b, byte f) => (byte)Math.Round(b * (1 - w) + f * w);
        return new ArgbColor(255, Ch(back.R, front.R), Ch(back.G, front.G), Ch(back.B, front.B));
    }
}
