namespace ConvenientRightClick.Core;

/// <summary>轮盘布局的种类，决定扇区如何铺满圆周。</summary>
public enum WheelLayoutKind
{
    /// <summary>完整圆环，按权重或等分铺满 360 度（默认）。</summary>
    Annular = 0,

    /// <summary>部分圆弧：占据指定起始角与扫过角，其余方向不响应。</summary>
    Arc = 1,
}

/// <summary>扇区样式的解析方式。</summary>
public enum SegmentStyleKind
{
    /// <summary>全盘统一取主色调与高亮色（默认）。</summary>
    Uniform = 0,

    /// <summary>相邻扇区交替使用主色调的两种亮度，便于区分。</summary>
    Alternating = 1,
}

/// <summary>命中判定区与 UI 渲染形状的绑定方式。</summary>
public enum HitAreaMode
{
    /// <summary>判定区为完整扇区，保证「至少包含 UI」。
    /// 圆角在视觉上磨掉的那块空缺仍然可以选中，手感宽松。</summary>
    Sector = 0,

    /// <summary>判定区跟随 UI 轮廓，视觉上不可点的位置就点不到。</summary>
    FollowVisual = 1,
}

/// <summary>一次布局计算的结果：各扇区块的几何与当前布局类型。</summary>
public sealed class WheelLayoutResult
{
    /// <summary>各扇区块的几何描述，与配置中的扇区一一对应。</summary>
    public SegmentShape[] Shapes { get; init; } = Array.Empty<SegmentShape>();

    /// <summary>当前布局种类，便于渲染层做针对性的绘制决策。</summary>
    public WheelLayoutKind Kind { get; init; }
}

/// <summary>轮盘布局契约：把「扇区如何排布、如何命中、路径怎么画」从渲染与业务中隔离出来。
/// 新增一种布局只需实现本接口并在 WheelLayoutFactory 注册，无需改动渲染器与运行时。</summary>
public interface IWheelLayout
{
    /// <summary>布局种类标识。</summary>
    WheelLayoutKind Kind { get; }

    /// <summary>按配置计算全部扇区的几何。</summary>
    WheelLayoutResult Compute(WheelConfig config);

    /// <summary>极坐标命中测试，返回扇区索引，-1 表示该位置不属于任何扇区。</summary>
    HitTestResult HitTest(WheelConfig config, WheelLayoutResult layout,
        double centerX, double centerY, double x, double y);

    /// <summary>生成某个扇区的绘制路径，已包含圆角处理。</summary>
    SegmentPath BuildPath(WheelConfig config, SegmentShape shape, double centerX, double centerY);

    /// <summary>生成指定扇区的命中判定轮廓（多边形点序列）。
    /// 该轮廓由配置的 HitAreaMode 决定：可能是完整扇区，也可能贴合绘制轮廓。</summary>
    (double X, double Y)[] BuildHitShape(WheelConfig config, SegmentShape shape, double centerX, double centerY);

    /// <summary>生成整个布局的底衬轮廓点序列；返回 null 表示本布局不绘制底衬。</summary>
    (double X, double Y)[]? BuildBackdrop(WheelConfig config, WheelLayoutResult layout, double centerX, double centerY);

    /// <summary>判断点是否落在指定扇区的判定区内。默认按判定轮廓做点内判定，布局可覆写为解析式判定。</summary>
    bool ContainsPoint(WheelConfig config, SegmentShape shape, double centerX, double centerY, double x, double y)   // 判断点是否在判定区内 //
        => PolygonMath.ContainsPoint(BuildHitShape(config, shape, centerX, centerY), x, y);
}
