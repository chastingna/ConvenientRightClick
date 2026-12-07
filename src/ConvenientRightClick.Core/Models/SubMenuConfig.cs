using System.Text.Json.Serialization;

namespace ConvenientRightClick.Core;

/// <summary>一个二级目录（二级扇区）的配置：几何参数 + 各二级扇区绑定的动作。
///
/// 几何规则：二级扇区以**父扇区的中心线**为轴对称铺开，
/// 因此总张角 = 数量 × 单个角度，左右各分一半。
/// 二级内圈半径**不得小于一级外圈半径** —— 否则二级扇区会和一级扇区叠在一起，
/// 指向同一处时到底算一级还是二级就说不清了（这条由 <see cref="Normalize"/> 强制）。</summary>
public sealed class SubMenuConfig
{
    /// <summary>二级扇区数量下限。</summary>
    public const int MinCount = 1;

    /// <summary>二级扇区数量上限。</summary>
    public const int MaxCount = 8;

    /// <summary>单个二级扇区的最小角度（度）。</summary>
    public const double MinSectorAngle = 10;

    /// <summary>单个二级扇区的最大角度（度）。</summary>
    public const double MaxSectorAngle = 90;

    /// <summary>二级外圈半径上限。比一级外圈上限（420）留出余量，
    /// 否则「二级内圈不得小于一级外圈」这条规则在一级取最大时无法满足。</summary>
    public const double MaxOuterRadius = 560;

    /// <summary>二级内圈与外圈之间至少要留出的径向厚度。</summary>
    public const double MinThickness = 20;

    /// <summary>二级扇区数量。</summary>
    [JsonPropertyName("count")]
    public int Count { get; set; } = 3;

    /// <summary>单个二级扇区的角度（度）。总张角 = 本值 × 数量。</summary>
    [JsonPropertyName("sectorAngle")]
    public double SectorAngle { get; set; } = 30;

    /// <summary>二级内圈半径（像素），必须不小于一级外圈半径。</summary>
    [JsonPropertyName("innerRadius")]
    public double InnerRadius { get; set; }

    /// <summary>二级外圈半径（像素）。</summary>
    [JsonPropertyName("outerRadius")]
    public double OuterRadius { get; set; }

    /// <summary>圆角是否跟随父扇区。true 时用一级的圆角设置，二级不再单独一套。</summary>
    [JsonPropertyName("cornerFollowsParent")]
    public bool CornerFollowsParent { get; set; } = true;

    /// <summary>二级扇区自己的圆角弧度 A（度）。仅在 <see cref="CornerFollowsParent"/> 为 false 时生效。</summary>
    [JsonPropertyName("cornerAngle")]
    public double CornerAngle { get; set; } = 20;

    /// <summary>圆角弧度 A 的上限（度）。</summary>
    public const double MaxCornerAngle = 80;

    /// <summary>各二级扇区的配置，长度始终等于 <see cref="Count"/>。</summary>
    [JsonPropertyName("items")]
    public List<SubItemConfig> Items { get; set; } = new();

    /// <summary>总张角（度）。</summary>
    [JsonIgnore]
    public double TotalSweep => Math.Max(0, Count) * SectorAngle;

    /// <summary>按父扇区当前的外圈半径给出一份默认二级配置：紧贴一级外圈再向外长一圈。</summary>
    public static SubMenuConfig CreateDefault(WheelConfig config)               // 构造默认二级配置 //
    {
        double inner = config.Style.OuterRadius;
        return new SubMenuConfig
        {
            Count = 3,
            SectorAngle = 30,
            InnerRadius = inner,
            OuterRadius = Math.Min(MaxOuterRadius, inner + 80),
        };
    }

    /// <summary>把各参数收敛到合法区间，并把动作数量对齐到数量。
    /// **返回是否真的改动过**，调用方据此决定要不要写回磁盘。</summary>
    public bool Normalize(WheelConfig config)                                   // 收敛二级参数到合法区间 //
    {
        bool changed = false;

        int oldCount = Count;
        Count = Math.Clamp(Count, MinCount, MaxCount);
        if (oldCount != Count) changed = true;

        double oldAngle = SectorAngle;
        SectorAngle = Math.Round(Math.Clamp(SectorAngle, MinSectorAngle, MaxSectorAngle) * 10) / 10.0;
        if (Math.Abs(oldAngle - SectorAngle) > 1e-9) changed = true;

        // 内圈下限是「一级外圈半径」这条硬规则的落点。
        // 内圈为 0（旧配置或刚创建）视为「跟随一级外圈半径」。
        double minInner = config.Style.OuterRadius;
        double oldInner = InnerRadius;
        if (InnerRadius <= 0) InnerRadius = minInner;
        double maxInner = Math.Max(minInner, MaxOuterRadius - MinThickness);
        InnerRadius = Math.Round(Math.Clamp(InnerRadius, minInner, maxInner));
        if (Math.Abs(oldInner - InnerRadius) > 1e-9) changed = true;

        double oldOuter = OuterRadius;
        double minOuter = InnerRadius + MinThickness;
        if (OuterRadius <= 0) OuterRadius = Math.Min(MaxOuterRadius, minOuter + 60);
        OuterRadius = Math.Round(Math.Clamp(OuterRadius, minOuter, Math.Max(minOuter, MaxOuterRadius)));
        if (Math.Abs(oldOuter - OuterRadius) > 1e-9) changed = true;

        if (EnsureItemCount()) changed = true;

        // 二级扇区**不能再套二级扇区**：只有一层，父扇区才是容器。
        // 界面上的拖放已经拦住了，这里再兜一道 —— 手改配置文件、或将来某条路径漏判时，
        // 一个 Kind=SubMenu 的二级项在运行时是无动作可执行的死格子。
        foreach (var item in Items)
        {
            if (item.Action.Kind != ActionKind.SubMenu) continue;
            item.Action = ActionConfig.Empty();
            changed = true;
        }

        double oldCorner = CornerAngle;
        CornerAngle = Math.Round(Math.Clamp(CornerAngle, 0, MaxCornerAngle) * 10) / 10.0;
        if (Math.Abs(oldCorner - CornerAngle) > 1e-9) changed = true;

        return changed;
    }

    /// <summary>把内外半径整体平移一个增量。
    ///
    /// 需求：「一级外半径加减多少，二级内外半径同样加减多少」。
    /// 平移天然保持「内圈不小于一级外圈」这条约束（两者加同一个数），
    /// 所以这里只需要把结果夹回合法区间。</summary>
    public void ShiftRadii(double delta)                                        // 内外半径整体平移 //
    {
        if (Math.Abs(delta) < 1e-9) return;
        InnerRadius += delta;
        OuterRadius += delta;
        if (InnerRadius < 0) InnerRadius = 0;
        if (OuterRadius < InnerRadius + MinThickness) OuterRadius = InnerRadius + MinThickness;
        if (OuterRadius > MaxOuterRadius) OuterRadius = MaxOuterRadius;
        if (InnerRadius > OuterRadius - MinThickness) InnerRadius = Math.Max(0, OuterRadius - MinThickness);
    }

    /// <summary>把动作列表长度对齐到数量：不足补空配置，多余截断。返回是否改动过。</summary>
    public bool EnsureItemCount()                                               // 对齐动作数量 //
    {
        bool changed = false;
        while (Items.Count < Count) { Items.Add(new SubItemConfig()); changed = true; }
        while (Items.Count > Count) { Items.RemoveAt(Items.Count - 1); changed = true; }
        return changed;
    }

    /// <summary>清空全部二级扇区的背景条目，并返回被清掉的文件名（文件由调用方移进回收站）。
    ///
    /// 用于「父扇区换了位置」：子扇区的角度全变了，旧图贴上去必然错位。
    /// **只清图片、不动动作** —— 子扇区的功能与相对顺序都保留。</summary>
    public List<string> ClearItemBackgrounds()                                  // 清空二级背景条目 //
    {
        var discarded = new List<string>();
        foreach (var item in Items)
        {
            foreach (bool selected in new[] { false, true })
            {
                var entry = item.BackgroundFor(selected);
                if (entry is { HasFile: true }) discarded.Add(entry.FileName);
                item.SetBackground(selected, null);
            }
        }
        return discarded;
    }

    /// <summary>创建深拷贝。</summary>
    public SubMenuConfig Clone()                                                // 深拷贝二级配置 //
    {
        var copy = new SubMenuConfig
        {
            Count = Count,
            SectorAngle = SectorAngle,
            InnerRadius = InnerRadius,
            OuterRadius = OuterRadius,
            CornerFollowsParent = CornerFollowsParent,
            CornerAngle = CornerAngle,
            Items = new List<SubItemConfig>(Items.Count),
        };
        foreach (var item in Items) copy.Items.Add(item.Clone());
        return copy;
    }
}
