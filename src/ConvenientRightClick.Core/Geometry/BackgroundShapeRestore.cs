using System.Globalization;

namespace ConvenientRightClick.Core;

/// <summary>按背景里存下来的「截取时指纹」把形状参数还原回去。
///
/// 为什么需要它：指纹是单向的 —— 它只能告诉你「现在这形状跟截取时不一样」，
/// 却不会告诉你怎么改回去。而形状参数有五个（起始角/扫角/内半径/外半径/间隙角）+ 四角圆角，
/// 靠人手把滑块拖回原值几乎不可能（外圈半径要精确到小数点后三位）。
///
/// 做法是**反解而不是搜索**：指纹里每个字段都带三位小数，
/// 因此「要匹配上」等价于「该参数落在一个宽度为 0.001 的区间里」。
/// 把每条背景给出的区间求交集，取中点即可。
/// 选中态的外半径是「外半径 ×(1+选中突出)」，所以它给出的区间要除以同一个系数再参与交集 ——
/// 这样即使选中突出与截取时不同，也仍然解得出来。
///
/// 只处理**单字段差异**：如果起始角与扫角同时变了（例如改了功能区数量），
/// 那不是「某个滑块被碰了一下」，而是结构变了，此时不做还原（改了也是错的）。</summary>
public static class BackgroundShapeRestore
{
    /// <summary>指纹里每个字段的舍入宽度。</summary>
    private const double Quantum = 0.001;

    /// <summary>一条背景反解出来的参数区间。</summary>
    private readonly record struct Interval(double Low, double High)
    {
        /// <summary>与另一段求交集。</summary>
        public Interval Intersect(Interval other)
            => new(Math.Max(Low, other.Low), Math.Min(High, other.High));

        /// <summary>区间是否非空。</summary>
        public bool IsValid => High > Low;

        /// <summary>取中点。</summary>
        public double Middle => (Low + High) / 2;
    }

    /// <summary>从指纹字符串里取出五个数值与四角。</summary>
    private static double[]? Parse(string signature)                            // 解析指纹 //
    {
        var parts = signature.Split('|', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 5) return null;
        var numbers = new List<double>(9);
        var inv = CultureInfo.InvariantCulture;
        for (int i = 0; i < 5; i++)
        {
            if (!double.TryParse(parts[i], NumberStyles.Float, inv, out double v)) return null;
            numbers.Add(v);
        }
        // 四角：形如 "19.958/2"
        for (int i = 5; i < parts.Length && numbers.Count < 9; i++)
        {
            string head = parts[i].Split('/')[0];
            if (!double.TryParse(head, NumberStyles.Float, inv, out double v)) return null;
            numbers.Add(v);
        }
        while (numbers.Count < 9) numbers.Add(0);
        return numbers.ToArray();
    }

    /// <summary>还原结果说明。</summary>
    public sealed class Result
    {
        /// <summary>是否真的改了东西。</summary>
        public bool Changed { get; init; }

        /// <summary>参与还原的背景条数。</summary>
        public int Considered { get; init; }

        /// <summary>还原后能匹配上的背景条数。</summary>
        public int Matched { get; init; }

        /// <summary>人话说明。</summary>
        public string Message { get; init; } = string.Empty;
    }

    /// <summary>按配置里所有背景的指纹，求出能让它们重新匹配的形状参数并写回配置。</summary>
    public static Result Restore(WheelConfig config)                            // 按指纹还原形状 //
    {
        var layout = WheelLayoutFactory.Create(config);
        var shapes = layout.Compute(config).Shapes;

        // 收集「指纹对不上」的背景，按字段统计区间
        var intervals = new Dictionary<int, Interval>();
        int considered = 0, stale = 0;
        bool sawSweepMismatch = false, sawStartOnly = true;

        for (int i = 0; i < config.Segments.Count; i++)
        {
            if (i >= shapes.Length) continue;
            for (int s = 0; s < 2; s++)
            {
                bool selected = s == 1;
                var entry = config.Segments[i].BackgroundFor(selected);
                if (entry is not { HasFile: true } || string.IsNullOrEmpty(entry.ShapeSignature)) continue;
                considered++;

                string current = SegmentShapeSignature.Of(config, shapes[i], selected);
                if (string.Equals(current, entry.ShapeSignature, StringComparison.Ordinal)) continue;
                stale++;

                var want = Parse(entry.ShapeSignature);
                var have = Parse(current);
                if (want == null || have == null) continue;

                for (int f = 0; f < 9; f++)
                {
                    if (Math.Abs(want[f] - have[f]) < Quantum / 2) continue;

                    if (f == 1) { sawSweepMismatch = true; continue; }   // 扫角：不可逆，跳过
                    if (f == 0) sawStartOnly = false;

                    // 该字段落在 [v-0.001, v+0.001) 内即算匹配
                    double low = want[f] - Quantum, high = want[f] + Quantum;

                    // 外半径在选中态是「外半径 ×(1+突出)」，换算回外半径本身
                    if (f == 3 && selected)
                    {
                        double k = 1 + config.Style.SelectGrowRatio;
                        if (k <= 0) continue;
                        low /= k;
                        high /= k;
                    }

                    var candidate = new Interval(low, high);
                    intervals[f] = intervals.TryGetValue(f, out var existing)
                        ? existing.Intersect(candidate)
                        : candidate;
                }
            }
        }

        if (stale == 0 || considered == 0)
        {
            return new Result
            {
                Considered = considered,
                Matched = considered,
                Message = considered == 0 ? "没有可还原的背景。" : "所有背景的形状都是匹配的，无需还原。",
            };
        }

        if (sawSweepMismatch)
        {
            return new Result
            {
                Considered = considered,
                Matched = considered - stale,
                Message = "有背景的扇区角（扫角）与截取时不同，说明是功能区数量或权重变了，" +
                          "这种情况不能靠调参数还原（改了也是错的形状）。",
            };
        }

        // 逐字段应用交集的中点
        var applied = new List<string>();
        foreach (var (field, interval) in intervals)
        {
            if (!interval.IsValid) continue;
            double v = interval.Middle;
            switch (field)
            {
                case 0 when sawStartOnly:
                    config.StartAngle = v;
                    applied.Add($"起始角={v:F3}°");
                    break;
                case 2:
                    config.Style.InnerRadius = v;
                    applied.Add($"内圈半径={v:F3}");
                    break;
                case 3:
                    config.Style.OuterRadius = v;
                    applied.Add($"外圈半径={v:F5}");
                    break;
                case 4:
                    config.Style.GapDegrees = v;
                    applied.Add($"扇区间隙={v:F3}°");
                    break;
                case >= 5 and <= 8:
                    ApplyCorner(config, field, v);
                    applied.Add($"{(field == 5 ? "外弧起点" : field == 6 ? "内弧起点" : field == 7 ? "内弧终点" : "外弧终点")}圆角 A={v:F3}");
                    break;
            }
        }

        config.Normalize();

        // 还原后重新数一遍
        var after = WheelLayoutFactory.Create(config).Compute(config).Shapes;
        int matched = 0;
        for (int i = 0; i < config.Segments.Count && i < after.Length; i++)
        {
            for (int s = 0; s < 2; s++)
            {
                bool selected = s == 1;
                var entry = config.Segments[i].BackgroundFor(selected);
                if (entry is not { HasFile: true } || string.IsNullOrEmpty(entry.ShapeSignature)) continue;
                if (string.Equals(SegmentShapeSignature.Of(config, after[i], selected),
                        entry.ShapeSignature, StringComparison.Ordinal)) matched++;
            }
        }

        return new Result
        {
            Changed = applied.Count > 0,
            Considered = considered,
            Matched = matched,
            Message = applied.Count > 0
                ? "已还原：" + string.Join("，", applied) + $"（{matched}/{considered} 条背景重新匹配）"
                : "反解不出可用的参数区间：形状变化太大，或改动涉及不可逆的参数。",
        };
    }

    /// <summary>把反解出来的圆角值写回四角（保留原有的单位）。</summary>
    private static void ApplyCorner(WheelConfig config, int field, double value)   // 写回某个角的 A //
    {
        var corners = config.Style.DefaultCorners ??= new CornerStyle();
        var existing = field switch
        {
            5 => corners.OuterStart,
            6 => corners.InnerStart,
            7 => corners.InnerEnd,
            _ => corners.OuterEnd,
        };
        var unit = existing?.Unit ?? CornerUnit.Angle;
        var updated = new CornerRadius { Value = value, Unit = unit };
        switch (field)
        {
            case 5: corners.OuterStart = updated; break;
            case 6: corners.InnerStart = updated; break;
            case 7: corners.InnerEnd = updated; break;
            default: corners.OuterEnd = updated; break;
        }
    }
}
