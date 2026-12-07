using System.Windows;
using System.Windows.Media;

namespace ConvenientRightClick.Core;

/// <summary>解析好的背景：图像 + 它在轮盘坐标系里的落位矩形。</summary>
public readonly struct ResolvedBackground
{
    /// <summary>解码好的背景图。</summary>
    public ImageSource? Image { get; init; }

    /// <summary>截取时的轮廓（决定落位矩形）。</summary>
    public BackgroundOutline? Outline { get; init; }

    /// <summary>是否可用。</summary>
    public bool Has => Image != null && Outline != null;

    /// <summary>把背景贴到指定圆心处时的矩形。</summary>
    public Rect RectAt(double centerX, double centerY)
        => Outline?.RectAt(centerX, centerY) ?? Rect.Empty;

    /// <summary>不可用的背景。</summary>
    public static ResolvedBackground None => default;
}

/// <summary>一条背景的可用状态。</summary>
public enum BackgroundState
{
    /// <summary>没有设置。</summary>
    Unset,

    /// <summary>可以正常绘制。</summary>
    Ready,

    /// <summary>形状改过了，指纹不匹配 —— 暂时不画（把形状改回去会自动恢复）。</summary>
    ShapeChanged,

    /// <summary>背景文件不见了。</summary>
    FileMissing,
}

/// <summary>把配置里的背景条目解析成可绘制的东西。
///
/// 三道关卡，任何一道不过就退回材质内容（而不是画一张错位的图）：
///   1. 模式要匹配 —— 整盘与逐功能区互斥，不是当前模式的一律不画；
///   2. 形状指纹要一致 —— 这就是「调整形状后回到没设置背景的样子」；
///   3. 文件要真的在 —— 用户手删了 backgrounds 目录也只是退回材质，不会崩。</summary>
public static class BackgroundResolver
{
    /// <summary>检查一条背景的状态（设置界面用来显示「已设置 / 已失效」）。</summary>
    public static BackgroundState Inspect(BackgroundImageConfig? entry, string expectedSignature)   // 检查背景状态 //
    {
        if (entry is not { HasFile: true }) return BackgroundState.Unset;
        if (!string.IsNullOrEmpty(entry.ShapeSignature)
            && !string.Equals(entry.ShapeSignature, expectedSignature, StringComparison.Ordinal))
        {
            return BackgroundState.ShapeChanged;
        }
        return BackgroundStore.Resolve(entry.FileName) == null
            ? BackgroundState.FileMissing
            : BackgroundState.Ready;
    }

    /// <summary>解析某个功能区在指定状态下的背景。</summary>
    public static ResolvedBackground ForSegment(WheelConfig config, IWheelLayout layout,
        SegmentShape shape, bool selected)                                      // 解析功能区背景 //
    {
        if (config.BackgroundMode != WheelBackgroundMode.PerSegment) return ResolvedBackground.None;
        if (shape.Index < 0 || shape.Index >= config.Segments.Count) return ResolvedBackground.None;

        var entry = config.Segments[shape.Index].BackgroundFor(selected);
        return Resolve(entry,
            SegmentShapeSignature.Of(config, shape, selected),
            BackgroundOutlines.ForShape(config, layout, shape, selected));
    }

    /// <summary>解析某个二级扇区在指定状态下的背景。逻辑与一级完全一致，只是指纹与轮廓
    /// 换成了二级自己的那一套。
    ///
    /// **不受背景模式开关约束**：那个开关管的是「一级怎么显示背景」
    /// （整盘一张 / 逐功能区各一张），而二级环在一级外圈之外 ——
    /// 整盘背景画的是外圈那个圆，根本盖不到二级环上。
    /// 所以二级背景只要设了就该画，与一级用的是哪种模式无关。</summary>
    public static ResolvedBackground ForSubItem(WheelConfig config, int parentIndex, int subIndex,
        SegmentShape shape, bool selected)                                      // 解析二级扇区背景 //
    {
        if (parentIndex < 0 || parentIndex >= config.Segments.Count) return ResolvedBackground.None;
        if (config.Segments[parentIndex].Action.Kind != ActionKind.SubMenu) return ResolvedBackground.None;

        var sub = config.Segments[parentIndex].SubMenu;
        if (sub == null || subIndex < 0 || subIndex >= sub.Items.Count) return ResolvedBackground.None;

        var entry = sub.Items[subIndex].BackgroundFor(selected);
        return Resolve(entry,
            SegmentShapeSignature.OfSub(config, parentIndex, shape, selected),
            BackgroundOutlines.ForSubShape(config, parentIndex, shape, selected));
    }

    /// <summary>解析整盘背景。</summary>
    public static ResolvedBackground ForWheelBackdrop(WheelConfig config, WheelLayoutResult result)   // 解析整盘背景 //
    {
        if (config.BackgroundMode != WheelBackgroundMode.Whole) return ResolvedBackground.None;
        return Resolve(config.WheelBackground,
            SegmentShapeSignature.WholeBackdrop(config),
            BackgroundOutlines.ForWheelBackdrop(config, result));
    }

    /// <summary>三道关卡。</summary>
    private static ResolvedBackground Resolve(BackgroundImageConfig? entry,
        string expectedSignature, BackgroundOutline? outline)                   // 校验并解析 //
    {
        if (entry is not { HasFile: true }) return ResolvedBackground.None;

        // 空指纹 = 不做形状校验（手改配置时的一个逃生口）。
        if (!string.IsNullOrEmpty(entry.ShapeSignature)
            && !string.Equals(entry.ShapeSignature, expectedSignature, StringComparison.Ordinal))
        {
            return ResolvedBackground.None;
        }

        var image = BackgroundStore.Get(entry.FileName);
        if (image == null || outline == null) return ResolvedBackground.None;

        return new ResolvedBackground { Image = image, Outline = outline };
    }
}
