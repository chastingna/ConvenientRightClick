namespace ConvenientRightClick.Core;

/// <summary>圆角半径的单位。</summary>
public enum CornerUnit
{
    /// <summary>按比例：相对该角可用长度的百分比，随轮盘尺寸自动缩放。</summary>
    Ratio = 0,

    /// <summary>按像素：固定的视觉半径，不随轮盘尺寸变化。</summary>
    Pixel = 1,

    /// <summary>按角度：直接给出圆角在扇区中占用的圆心角 A（度）。
    /// 这是「三圆模型」里的角 A —— A + B + C = 扇区圆心角，左右两个角就是圆角的影响范围。</summary>
    Angle = 2,
}

/// <summary>单个圆角设置：数值 + 单位。
///
/// 三圆模型中的控制量：
///   给「半径」（Ratio / Pixel）时，角 A = arcsin(r / (R ∓ r)) 由相切关系反算；
///   给「角度」（Angle）时，半径 r 由相切关系反算，即
///        r = d · cos(A) − R_弧，其中 d 满足 A = arcsin(r / (R_弧 ∓ r))
///   二者一一对应、不能同时独立指定，因此用 Unit 选择以哪个为控制量。</summary>
public readonly struct CornerRadius
{
    /// <summary>半径数值，含义由 Unit 决定。</summary>
    public double Value { get; init; }

    /// <summary>数值单位。</summary>
    public CornerUnit Unit { get; init; }

    /// <summary>零半径，表示该角保持尖角。</summary>
    public static CornerRadius None => new() { Value = 0, Unit = CornerUnit.Pixel };

    /// <summary>按比例构造圆角。</summary>
    public static CornerRadius FromRatio(double ratio) => new() { Value = ratio, Unit = CornerUnit.Ratio };   // 按比例构造圆角 //

    /// <summary>按像素构造圆角。</summary>
    public static CornerRadius FromPixel(double pixels) => new() { Value = pixels, Unit = CornerUnit.Pixel };   // 按像素构造圆角 //

    /// <summary>按角度构造圆角：直接指定该角占用的圆心角 A（度）。</summary>
    public static CornerRadius FromAngle(double degrees) => new() { Value = degrees, Unit = CornerUnit.Angle };   // 按角度构造圆角 //

    /// <summary>把本设置换算为实际像素半径。availableLength 为该角的可用长度上限；
    /// arcRadius 为该角所属圆弧的半径，仅「按角度」时需要（用于反算半径）。</summary>
    public double Resolve(double availableLength, double arcRadius = 0)         // 换算为实际像素半径 //
    {
        if (Value <= 0 || availableLength <= 0) return 0;

        if (Unit == CornerUnit.Angle)
        {
            if (arcRadius <= 0) return 0;
            // 按角度指定时，真正的半径由 SegmentOutlineBuilder.SolveCorner 依据
            // 「sin A = r/ρ、ρ = R∓r」精确反算（内弧外切、外弧内切用的是不同分母）。
            // 这里只提供一个不超过可用长度的安全上界，供 Limit / 合法性检查使用，
            // 不参与最终几何 —— 避免在两处各写一套容易走样的公式。
            return availableLength / 2.0;
        }

        double px = Unit == CornerUnit.Ratio ? availableLength * Value : Value;
        // 圆角不得超过可用长度的一半，否则相邻圆角会互相吃掉、产生自交。
        return Math.Min(px, availableLength / 2.0);
    }
}

/// <summary>一个扇区的四角圆角设置。
/// 角名对应关系：以扇区从起点角到终点角的方向为准，
/// 外弧起点侧 = OuterStart，内弧起点侧 = InnerStart，内弧终点侧 = InnerEnd，外弧终点侧 = OuterEnd。</summary>
public sealed class CornerStyle
{
    /// <summary>四角统一圆角，作为未单独指定时的回退值。</summary>
    public CornerRadius All { get; set; } = CornerRadius.None;

    /// <summary>外弧起点侧圆角。</summary>
    public CornerRadius? OuterStart { get; set; }

    /// <summary>内弧起点侧圆角。</summary>
    public CornerRadius? InnerStart { get; set; }

    /// <summary>内弧终点侧圆角。</summary>
    public CornerRadius? InnerEnd { get; set; }

    /// <summary>外弧终点侧圆角。</summary>
    public CornerRadius? OuterEnd { get; set; }

    /// <summary>是否设置了任何非零圆角。</summary>
    public bool HasAny =>
        All.Value > 0
        || (OuterStart?.Value ?? 0) > 0
        || (InnerStart?.Value ?? 0) > 0
        || (InnerEnd?.Value ?? 0) > 0
        || (OuterEnd?.Value ?? 0) > 0;

    /// <summary>取得四角各自的最终设置，未单独指定时回退到 All。</summary>
    public (CornerRadius OuterStart, CornerRadius InnerStart, CornerRadius InnerEnd, CornerRadius OuterEnd) ResolveAll()   // 取得四角最终设置 //
        => (OuterStart ?? All, InnerStart ?? All, InnerEnd ?? All, OuterEnd ?? All);

    /// <summary>创建深拷贝。</summary>
    public CornerStyle Clone() => new()
    {
        All = All,
        OuterStart = OuterStart,
        InnerStart = InnerStart,
        InnerEnd = InnerEnd,
        OuterEnd = OuterEnd,
    };
}

/// <summary>扇区形状描述：一组轮廓点，附带每个点的圆角候选半径。
/// 布局层只负责描述"形状长什么样"，是否磨圆、磨多大由轮廓构造器统一处理。</summary>
public sealed class SegmentOutline
{
    /// <summary>轮廓顶点序列，按外弧起点 → 外弧终点 → 内弧终点 → 内弧起点 的顺序闭合。</summary>
    public (double X, double Y)[] Points { get; init; } = Array.Empty<(double, double)>();

    /// <summary>与 Points 一一对应的圆角候选半径。
    /// 值为 0 表示该点不应磨圆（例如平滑圆弧上的中间点或纯圆弧拐点）。</summary>
    public CornerRadius[] Corners { get; init; } = Array.Empty<CornerRadius>();

    /// <summary>各段弧的长度，顺序为 [外弧, 内弧]。用于让弧端角点的圆角上限取整段弧长，
    /// 而不是被采样步长夹到极小值。</summary>
    public double[] ArcLengths { get; init; } = Array.Empty<double>();

    /// <summary>外弧起点在 Points 中的索引，-1 表示该形状没有外弧角点。</summary>
    public int OuterArcStartIndex { get; init; } = -1;

    /// <summary>外弧终点在 Points 中的索引。</summary>
    public int OuterArcEndIndex { get; init; } = -1;

    /// <summary>内弧起点在 Points 中的索引。</summary>
    public int InnerArcStartIndex { get; init; } = -1;

    /// <summary>内弧终点在 Points 中的索引。</summary>
    public int InnerArcEndIndex { get; init; } = -1;
}
