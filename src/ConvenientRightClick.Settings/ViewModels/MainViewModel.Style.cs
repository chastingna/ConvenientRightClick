using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ConvenientRightClick.Contracts;
using ConvenientRightClick.Core;


namespace ConvenientRightClick.Settings;

/// <summary>主界面视图模型 —— 轮盘样式与几何参数：布局、半径、圆角、配色、材质及其文字格式。</summary>
public sealed partial class MainViewModel : ObservableObject
{
    /// <summary>扇区数量，变更时重建卡片与分区表。</summary>
    public int SegmentCount
    {
        get => _config.Segments.Count;
        set
        {
            int clamped = Math.Clamp(value, WheelConfig.MinSegments, WheelConfig.MaxSegments);
            if (clamped == _config.Segments.Count) return;
            _config.SetSegmentCount(clamped);
            RebuildCards();
            RebuildSpans();
            _visual.Reset(clamped, appear: false);
            _visual.SetRevealedImmediately();
            Raise();
            RaiseAllStyle();
            MarkDirty();
        }
    }

    /// <summary>扇区数量的展示文本。</summary>
    public string SegmentCountText => _config.Segments.Count + " 个";

    /// <summary>当前是否采用加权布局（各段角度按 Weight 成比例分配）。
    /// 注意：所有段权重都为 1 时，加权与均分的结果完全相同 —— 因此勾选开关后
    /// 必须再到各段卡片上调整权重，才能看到角度变化。</summary>
    public bool IsWeighted
    {
        get => _config.Layout == SegmentLayout.Weighted;
        set
        {
            _config.Layout = value ? SegmentLayout.Weighted : SegmentLayout.Equal;
            RebuildSpans();
            // 同步各段卡片的权重输入框可用状态（勾选后才允许编辑）
            foreach (var card in Segments) card.WeightEnabled = value;
            Raise();
            RaiseAllStyle();
            MarkDirty();
            RedrawRequested?.Invoke();
        }
    }

    /// <summary>布局下拉框选中索引：0 为完整圆环，1 为部分圆弧。</summary>
    public int LayoutKindIndex
    {
        get => (int)_config.LayoutKind;
        set
        {
            var kind = (WheelLayoutKind)Math.Clamp(value, 0, 1);
            if (_config.LayoutKind == kind) return;
            _config.LayoutKind = kind;
            Raise();
            RaiseAllStyle();
            MarkDirty();
        }
    }

    /// <summary>圆弧总扫过角度。</summary>
    public double ArcSweepAngle
    {
        get => _config.ArcSweepAngle;
        set
        {
            _config.ArcSweepAngle = Math.Clamp(value, 10, 360);
            Raise();
            Raise(nameof(ArcSweepText));
            MarkDirty();
        }
    }

    /// <summary>圆弧扫过角展示文本。</summary>
    public string ArcSweepText => Math.Round(_config.ArcSweepAngle) + "°";

    /// <summary>圆弧起始角度。</summary>
    public double ArcStartAngle
    {
        get => _config.ArcStartAngle;
        set
        {
            _config.ArcStartAngle = value;
            Raise();
            Raise(nameof(ArcStartText));
            MarkDirty();
        }
    }

    /// <summary>圆弧起始角展示文本。</summary>
    public string ArcStartText => Math.Round(_config.ArcStartAngle) + "°";

    /// <summary>部分圆弧是否保留内圈死区。</summary>
    public bool ArcUseInnerDeadZone
    {
        get => _config.ArcUseInnerDeadZone;
        set
        {
            _config.ArcUseInnerDeadZone = value;
            Raise();
            MarkDirty();
        }
    }

    /// <summary>是否正在使用部分圆弧布局，用于控制圆弧参数的显隐。</summary>
    public bool IsArcLayout => _config.LayoutKind == WheelLayoutKind.Arc;

    /// <summary>扇区配色方案下拉框索引：0 统一，1 交替。</summary>
    public int SegmentStyleIndex
    {
        get => (int)_config.SegmentStyleKind;
        set
        {
            var kind = (SegmentStyleKind)Math.Clamp(value, 0, 1);
            if (_config.SegmentStyleKind == kind) return;
            _config.SegmentStyleKind = kind;
            Raise();
            MarkDirty();
        }
    }

    /// <summary>把当前选中扇区的填充色设为指定值，null 表示清除覆盖回到全局配色。</summary>
    public void SetSelectedSegmentFill(ArgbColor? color)                        // 设置选中扇区专属填充色 //
    {
        int i = _selectedCardIndex;
        if (i < 0 || i >= _config.Segments.Count) return;
        var seg = _config.Segments[i];
        if (color == null)
        {
            seg.Visual = null;
            Status($"已清除扇区 {i + 1} 的专属配色");
        }
        else
        {
            seg.Visual ??= new SegmentVisualOverride();
            seg.Visual.FillColor = color;
            Status($"已设置扇区 {i + 1} 的专属配色");
        }
        Raise(nameof(SelectedSegmentFillHex));
        MarkDirty();
        RedrawRequested?.Invoke();
    }

    /// <summary>当前选中扇区的专属填充色文本，空表示跟随全局。</summary>
    public string SelectedSegmentFillHex
    {
        get
        {
            int i = _selectedCardIndex;
            if (i < 0 || i >= _config.Segments.Count) return string.Empty;
            return _config.Segments[i].Visual?.FillColor?.ToString() ?? string.Empty;
        }
        set
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                SetSelectedSegmentFill(null);
                return;
            }
            var parsed = ArgbColor.Parse(value);
            if (parsed != null) SetSelectedSegmentFill(parsed);
        }
    }

    /// <summary>触发半径，直接映射到配置。实时约束：必须小于选中内半径。</summary>
    public double TriggerRadius
    {
        get => _config.TriggerRadius;
        set
        {
            _config.TriggerRadius = Math.Clamp(value, 4, TriggerRadiusMaximum);
            Raise();
            Raise(nameof(TriggerRadiusText));
            Raise(nameof(SelectInnerRadiusMinimum));
            MarkDirty();
        }
    }

    /// <summary>触发半径展示文本。</summary>
    public string TriggerRadiusText => Math.Round(_config.TriggerRadius) + " px";

    /// <summary>触发半径的上限：恒小于选中内半径（需求要求实时约束，因此由滑块上限兜住）。</summary>
    public double TriggerRadiusMaximum
        => Math.Max(4, Math.Min(40, _config.EffectiveSelectInnerRadius - 1));

    /// <summary>选中区内边界半径：进入它以内就不选中任何扇区。
    ///
    /// 它与绘制内圈半径是两件事：扇形 UI / 底衬从「内圈半径」开始画，
    /// 而选中从本值开始生效，两者不要求相等。</summary>
    public double SelectInnerRadius
    {
        get => _config.EffectiveSelectInnerRadius;
        set
        {
            _config.SelectInnerRadius =
                Math.Clamp(value, SelectInnerRadiusMinimum, SelectInnerRadiusMaximum);
            Raise();
            Raise(nameof(SelectInnerRadiusText));
            Raise(nameof(TriggerRadiusMaximum));
            MarkDirty();
        }
    }

    /// <summary>选中内半径展示文本。</summary>
    public string SelectInnerRadiusText => Math.Round(_config.EffectiveSelectInnerRadius) + " px";

    /// <summary>选中内半径的下限：必须严格大于触发半径。</summary>
    public double SelectInnerRadiusMinimum => _config.TriggerRadius + 1;

    /// <summary>选中内半径的上限：不得超过当前外圈半径。</summary>
    public double SelectInnerRadiusMaximum => _config.Style.OuterRadius;

    /// <summary>选中区外边界半径。
    ///
    /// 下限是当前外圈半径（选中区至少覆盖整个轮盘），上限与外圈半径滑块相同。
    /// 允许大于外圈半径是有意义的：选中时扇区会向外长一截，
    /// 外边界跟着放大，光标落在长出来的那一截上才不会反而丢选中。</summary>
    public double SelectOuterRadius
    {
        get => _config.EffectiveSelectOuterRadius;
        set
        {
            _config.SelectOuterRadius =
                Math.Clamp(value, SelectOuterRadiusMinimum, SelectOuterRadiusMaximum);
            Raise();
            Raise(nameof(SelectOuterRadiusText));
            MarkDirty();
        }
    }

    /// <summary>选中外半径展示文本。</summary>
    public string SelectOuterRadiusText => Math.Round(_config.EffectiveSelectOuterRadius) + " px";

    /// <summary>选中外半径的下限：当前外圈半径。</summary>
    public double SelectOuterRadiusMinimum => _config.Style.OuterRadius;

    /// <summary>选中外半径的上限：与外圈半径滑块的上限一致。</summary>
    public double SelectOuterRadiusMaximum => WheelConfig.MaxOuterRadius;

    /// <summary>扇区不透明度百分比文本。</summary>
    public string OpacityText => Math.Round(_config.Style.Opacity * 100) + "%";

    /// <summary>背景不透明度百分比文本。</summary>
    public string BackdropOpacityText => Math.Round(_config.Style.BackdropOpacity * 100) + "%";

    /// <summary>外圈半径展示文本。</summary>
    public string OuterText => Math.Round(_config.Style.OuterRadius) + " px";

    /// <summary>内圈半径展示文本。</summary>
    public string InnerText => Math.Round(_config.Style.InnerRadius) + " px";

    /// <summary>描边宽度展示文本。</summary>
    public string StrokeText => Math.Round(_config.Style.StrokeWidth) + " px";

    /// <summary>选中突出百分比文本。</summary>
    public string GrowText => Math.Round(_config.Style.SelectGrowRatio * 100) + "%";

    /// <summary>选中不透明度百分比文本。</summary>
    public string SelectOpacityText => Math.Round(_config.Style.SelectOpacity * 100) + "%";

    /// <summary>扇区间隙展示文本。</summary>
    /// <summary>扇区间隙展示文本。度数是形状的一部分、不做取整，
    /// 所以这里按**真实值**显示（最多三位小数），否则标签会在骗人。</summary>
    public string GapText => Degrees(_config.Style.GapDegrees);

    /// <summary>淡入时长展示文本。</summary>
    public string FadeInText => Math.Round(_config.Style.FadeInMs) + " ms";

    /// <summary>选中过渡时长展示文本。</summary>
    public string TransitionText => Math.Round(_config.Style.SelectTransitionMs) + " ms";

    /// <summary>内圈半径上限，跟随外圈半径联动，保证几何合法。</summary>
    public double InnerMaximum => Math.Max(0, _config.Style.OuterRadius - 20);

    // ---------- 圆角弧度 A（三圆模型中的角 A） ----------

    /// <summary>单个圆角占用的圆心角 A（度）。四角各占 A，中间还需留 B &gt; 0，故 A ≤ 扇区角/4。</summary>
    public double CornerAngle
    {
        get => _config.Style.DefaultCorners.All.Value;
        set
        {
            double v = Math.Clamp(value, 0, CornerAngleMax);
            _config.Style.DefaultCorners.All = CornerRadius.FromAngle(v);
            Raise();
            RaiseAllStyle();
            MarkDirty();
            RedrawRequested?.Invoke();
        }
    }

    /// <summary>角 A 的上限：当前扇区圆心角的一半。
    ///
    /// 几何依据：外弧两侧各有一个圆角，每个吃掉 2A，外弧剩余角度 = φ − 4A 需为正，
    /// 故 **A &lt; φ/2**。早期误取 φ/4，导致 6 扇区时 A 最大只有 15°，
    /// 圆角半径受限（内径 58 时仅 20 DIP），肉眼几乎看不出圆角。
    /// 与 SegmentOutlineBuilder 的 maxAngle 保持一致，改一处必须同步改另一处。</summary>
    public double CornerAngleMax
    {
        get
        {
            int n = Math.Max(1, _config.Segments.Count);
            double sectorAngle = 360.0 / n;
            return sectorAngle / 2.0;
        }
    }

    /// <summary>角 A 的展示文本，附带当前上限。度数按真实值显示（不取整）。</summary>
    public string CornerAngleText => $"{Degrees(_config.Style.DefaultCorners.All.Value)} / 上限 {Degrees(CornerAngleMax)}";

    /// <summary>把一个以「度」为单位的数念成文本：去掉多余小数，整数就不带小数点。
    /// 度数不参与 px/% 的取整，所以这里必须是真实值 —— 否则标签与实际不符。</summary>
    private static string Degrees(double value)                                 // 度数的展示文本 //
        => Math.Round(value, 3, MidpointRounding.AwayFromZero).ToString("0.###") + "°";

    // ---------- 四角独立参数 ----------
    //
    // 三圆模型里 A + B + C = φ。**不要求 A = C**：左右两侧各是一对球
    // （外弧球在 R 圆内侧相切、内弧球在 r 圆外侧相切），每个球只依赖自己那个角的 A，
    // 因此四角可以取不同角度。仅当 A = C 时才有 B = φ − 2A 这个简单关系。

    /// <summary>是否启用四角独立角度（关闭时四角统一取 CornerAngle）。</summary>
    public bool CornerPerSide
    {
        get => _cornerPerSide;
        set
        {
            _cornerPerSide = value;
            if (value)
            {
                // 从当前统一值初始化四角，避免切换时跳变
                double v = _config.Style.DefaultCorners.All.Value;
                SetCornerAngle(0, v);
                SetCornerAngle(1, v);
                SetCornerAngle(2, v);
                SetCornerAngle(3, v);
            }
            else
            {
                _config.Style.DefaultCorners.OuterStart = null;
                _config.Style.DefaultCorners.InnerStart = null;
                _config.Style.DefaultCorners.InnerEnd = null;
                _config.Style.DefaultCorners.OuterEnd = null;
                RaiseAllStyle();
                MarkDirty();
                RedrawRequested?.Invoke();
            }
            Raise();
            RaiseAllStyle();
        }
    }

    /// <summary>四角独立角度是否启用。</summary>
    private bool _cornerPerSide;

    /// <summary>外弧起点侧角的 A（度）。</summary>
    public double CornerAngleOuterStart
    {
        get => GetCornerAngle(0);
        set { SetCornerAngle(0, value); CommitCornerEdit(); }
    }

    /// <summary>内弧起点侧角的 A（度）。</summary>
    public double CornerAngleInnerStart
    {
        get => GetCornerAngle(1);
        set { SetCornerAngle(1, value); CommitCornerEdit(); }
    }

    /// <summary>内弧终点侧角的 A（度）。</summary>
    public double CornerAngleInnerEnd
    {
        get => GetCornerAngle(2);
        set { SetCornerAngle(2, value); CommitCornerEdit(); }
    }

    /// <summary>外弧终点侧角的 A（度）。</summary>
    public double CornerAngleOuterEnd
    {
        get => GetCornerAngle(3);
        set { SetCornerAngle(3, value); CommitCornerEdit(); }
    }

    /// <summary>四角角度展示文本（外起 / 内起 / 内终 / 外终）。</summary>
    public string CornerPerSideText =>
        $"外起 {Degrees(GetCornerAngle(0))} · 内起 {Degrees(GetCornerAngle(1))} · " +
        $"内终 {Degrees(GetCornerAngle(2))} · 外终 {Degrees(GetCornerAngle(3))}";

    /// <summary>读取第 index 个角的 A（0=外起 1=内起 2=内终 3=外终）。</summary>
    private double GetCornerAngle(int index)                                    // 读取单角 A //
    {
        var c = _config.Style.DefaultCorners;
        var v = index switch
        {
            0 => c.OuterStart,
            1 => c.InnerStart,
            2 => c.InnerEnd,
            _ => c.OuterEnd,
        };
        return v?.Value ?? c.All.Value;
    }

    /// <summary>写入第 index 个角的 A。</summary>
    private void SetCornerAngle(int index, double degrees)                      // 写入单角 A //
    {
        double v = Math.Clamp(degrees, 0, CornerAngleMax);
        var spec = CornerRadius.FromAngle(v);
        var c = _config.Style.DefaultCorners;
        switch (index)
        {
            case 0: c.OuterStart = spec; break;
            case 1: c.InnerStart = spec; break;
            case 2: c.InnerEnd = spec; break;
            default: c.OuterEnd = spec; break;
        }
    }

    /// <summary>提交一次单角编辑（刷新界面与预览）。</summary>
    private void CommitCornerEdit()                                             // 提交单角编辑 //
    {
        MarkDirty();
        RedrawRequested?.Invoke();
        Raise();
        RaiseAllStyle();
    }

    /// <summary>圆角功能是否已解锁：扇区数量至少要 4 个。</summary>
    public bool CornerUnlocked => _config.Segments.Count >= CornerMinSegments;

    /// <summary>解锁圆角所需的最少功能区数量。</summary>
    public const int CornerMinSegments = 4;

    /// <summary>未解锁时的提示文本。</summary>
    public string CornerLockedHint => $"功能区少于 {CornerMinSegments} 个，圆角功能未解锁";

    /// <summary>圆角是否处于锁定状态（供界面控制可见性）。</summary>
    public bool CornerLocked => !CornerUnlocked;

    /// <summary>主色调的十六进制文本，支持直接输入修改。</summary>
    public string PrimaryHex
    {
        get => _config.Style.PrimaryColor.ToString();
        set
        {
            var parsed = ArgbColor.Parse(value);
            if (parsed == null) return;
            _config.Style.PrimaryColor = parsed;
            Raise();
            RaiseAllStyle();
            MarkDirty();
        }
    }

    /// <summary>高亮色的十六进制文本。</summary>
    public string HighlightHex
    {
        get => _config.Style.HighlightColor.ToString();
        set
        {
            var parsed = ArgbColor.Parse(value);
            if (parsed == null) return;
            _config.Style.HighlightColor = parsed;
            Raise();
            RaiseAllStyle();
            MarkDirty();
        }
    }

    /// <summary>文本色的十六进制文本。</summary>
    public string TextHex
    {
        get => _config.Style.TextColor.ToString();
        set
        {
            var parsed = ArgbColor.Parse(value);
            if (parsed == null) return;
            _config.Style.TextColor = parsed;
            Raise();
            RaiseAllStyle();
            MarkDirty();
        }
    }

    /// <summary>背景材质下拉框的选中索引。
    ///
    /// 下拉选项顺序是「毛玻璃 / 纯色 / 无背景」，与枚举值**不是**一一对应：
    /// 枚举里 Acrylic=0 是为了兼容老配置（老配置写下的 0 现在按毛玻璃渲染），
    /// 因此这里做一次显式映射，而不是直接把枚举强转成索引。</summary>
    public int BackdropMaterialIndex
    {
        get => MaterialToIndex(_config.Style.BackdropMaterial);
        set
        {
            var material = IndexToMaterial(value);
            if (_config.Style.BackdropMaterial == material) return;
            _config.Style.BackdropMaterial = material;
            Raise();
            MarkDirty();
        }
    }

    /// <summary>功能区材质下拉框的选中索引。</summary>
    public int SegmentMaterialIndex
    {
        get => MaterialToIndex(_config.Style.SegmentMaterial);
        set
        {
            var material = IndexToMaterial(value);
            if (_config.Style.SegmentMaterial == material) return;
            _config.Style.SegmentMaterial = material;
            Raise();
            MarkDirty();
        }
    }

    /// <summary>枚举 → 下拉索引。旧「亚克力」显示为毛玻璃（分层窗口用不了系统背景材质）。</summary>
    private static int MaterialToIndex(WheelMaterial material) => material switch
    {
        WheelMaterial.Solid => 1,
        WheelMaterial.None => 2,
        _ => 0,
    };

    /// <summary>下拉索引 → 枚举。</summary>
    private static WheelMaterial IndexToMaterial(int index) => Math.Clamp(index, 0, 2) switch
    {
        1 => WheelMaterial.Solid,
        2 => WheelMaterial.None,
        _ => WheelMaterial.Blur,
    };
}
