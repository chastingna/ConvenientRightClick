using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;

namespace ConvenientRightClick.Core;

/// <summary>轮盘外观与几何参数集合，对应设置界面「轮盘样式」功能区的全部可调项。</summary>
public sealed class WheelStyleConfig : INotifyPropertyChanged
{
    private WheelMaterial _material = WheelMaterial.Blur;
    private WheelMaterial _segmentMaterial = WheelMaterial.Solid;
    private double _opacity = 0.75;
    private ArgbColor _primaryColor = new(38, 44, 58);
    private ArgbColor _highlightColor = new(64, 156, 255);
    private ArgbColor _textColor = new(240, 244, 250);
    private double _outerRadius = 280;
    private double _innerRadius = 100;
    private double _strokeWidth = 1;
    private double _selectGrowRatio = 0.06;
    private double _selectOpacity = 1.0;
    private double _backdropOpacity = 1.0;
    private double _fadeInMs = 60;
    private double _selectTransitionMs = 120;
    private double _gapDegrees = 0.8;
    private int _hideTextAboveSegments = 9;
    private CornerStyle _defaultCorners = new();

    /// <summary>属性变更事件，供设置界面绑定后即时刷新预览。</summary>
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>赋值并在值变化时触发通知。</summary>
    private void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)   // 赋值并通知变更 //
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    /// <summary>**背景材质**：包裹全部扇区的那一圈底衬用什么画（纯色 / 毛玻璃 / 不画）。
    ///
    /// JSON 键沿用旧的 "material"，这样老配置不需要迁移；
    /// 老配置里的 0（旧「亚克力」）现在按毛玻璃渲染。</summary>
    [JsonPropertyName("material")]
    public WheelMaterial BackdropMaterial
    {
        get => _material;
        set => Set(ref _material, value);
    }

    /// <summary>**功能区材质**：每个扇区本身用什么画（纯色 / 毛玻璃 / 不画填充）。
    /// 与背景材质相互独立：常见搭配是「背景毛玻璃 + 功能区纯色」。</summary>
    [JsonPropertyName("segmentMaterial")]
    public WheelMaterial SegmentMaterial
    {
        get => _segmentMaterial;
        set => Set(ref _segmentMaterial, value);
    }

    /// <summary>未选中扇区的整体不透明度，取值 0.1 到 1.0。</summary>
    [JsonPropertyName("opacity")]
    public double Opacity
    {
        get => _opacity;
        set => Set(ref _opacity, value);
    }

    /// <summary>**背景层的最终不透明度**，取值 0 到 1.0。
    ///
    /// 语义（2026-09 修正）：这就是这一层合成到屏幕上的 alpha ——
    /// 1.0 = 完全不透明，0 = 完全看不见。旧实现会再乘一个材质系数
    /// （旧「亚克力」×0.22），于是「拉到 100% 还是能清楚看到背景」，已删除该系数。
    ///
    /// 与 <see cref="Opacity"/>（扇区不透明度）相互独立。</summary>
    [JsonPropertyName("backdropOpacity")]
    public double BackdropOpacity
    {
        get => _backdropOpacity;
        set => Set(ref _backdropOpacity, value);
    }

    /// <summary>扇区主色调。</summary>
    [JsonPropertyName("primaryColor")]
    public ArgbColor PrimaryColor
    {
        get => _primaryColor;
        set => Set(ref _primaryColor, value);
    }

    /// <summary>鼠标指向扇区时的高亮色。</summary>
    [JsonPropertyName("highlightColor")]
    public ArgbColor HighlightColor
    {
        get => _highlightColor;
        set => Set(ref _highlightColor, value);
    }

    /// <summary>扇区文字与图标颜色。</summary>
    [JsonPropertyName("textColor")]
    public ArgbColor TextColor
    {
        get => _textColor;
        set => Set(ref _textColor, value);
    }

    /// <summary>外圈半径，采样结论默认 280px 以覆盖常见拖动行程。</summary>
    [JsonPropertyName("outerRadius")]
    public double OuterRadius
    {
        get => _outerRadius;
        set => Set(ref _outerRadius, value);
    }

    /// <summary>内圈半径，形成中心死区半径。</summary>
    [JsonPropertyName("innerRadius")]
    public double InnerRadius
    {
        get => _innerRadius;
        set => Set(ref _innerRadius, value);
    }

    /// <summary>圆环描边宽度，0 表示不描边。</summary>
    [JsonPropertyName("strokeWidth")]
    public double StrokeWidth
    {
        get => _strokeWidth;
        set => Set(ref _strokeWidth, value);
    }

    /// <summary>选中时外半径的相对扩大量，0.06 表示向外扩大 6%。</summary>
    [JsonPropertyName("selectGrowRatio")]
    public double SelectGrowRatio
    {
        get => _selectGrowRatio;
        set => Set(ref _selectGrowRatio, value);
    }

    /// <summary>选中时该扇区自身的不透明度（**绝对值**），取值 0.1 到 1.0。
    ///
    /// 语义（2026-09 重新定义）：选中期间该扇区的不透明度**直接改为本值**，
    /// 不再受 <see cref="Opacity"/>（扇区不透明度）影响。
    /// 旧实现是「在整体不透明度上再乘一个衰减比例」（selectFadeRatio），已被本属性取代。</summary>
    [JsonPropertyName("selectOpacity")]
    public double SelectOpacity
    {
        get => _selectOpacity;
        set => Set(ref _selectOpacity, value);
    }

    /// <summary>展开淡入时长毫秒，采样结论取 60ms，过快的手势不该等动画。</summary>
    [JsonPropertyName("fadeInMs")]
    public double FadeInMs
    {
        get => _fadeInMs;
        set => Set(ref _fadeInMs, value);
    }

    /// <summary>选中态过渡时长毫秒，用于扩大与透明度变化的缓动。</summary>
    [JsonPropertyName("selectTransitionMs")]
    public double SelectTransitionMs
    {
        get => _selectTransitionMs;
        set => Set(ref _selectTransitionMs, value);
    }

    /// <summary>扇区之间的角度间隙（度），避免相邻扇区视觉粘连。</summary>
    [JsonPropertyName("gapDegrees")]
    public double GapDegrees
    {
        get => _gapDegrees;
        set => Set(ref _gapDegrees, value);
    }

    /// <summary>扇区数量较多时自动隐藏文字的阈值，0 表示始终显示文字。</summary>
    [JsonPropertyName("hideTextAboveSegments")]
    public int HideTextAboveSegments
    {
        get => _hideTextAboveSegments;
        set => Set(ref _hideTextAboveSegments, value);
    }

    /// <summary>全局默认的四角圆角设置；单个扇区可用 SegmentConfig.Corners 覆盖。</summary>
    [JsonPropertyName("defaultCorners")]
    public CornerStyle DefaultCorners
    {
        get => _defaultCorners;
        set => Set(ref _defaultCorners, value);
    }

    /// <summary>创建该样式配置的深拷贝。</summary>
    public WheelStyleConfig Clone() => new()
    {
        BackdropMaterial = BackdropMaterial,
        SegmentMaterial = SegmentMaterial,
        Opacity = Opacity,
        BackdropOpacity = BackdropOpacity,
        PrimaryColor = PrimaryColor.Clone(),
        HighlightColor = HighlightColor.Clone(),
        TextColor = TextColor.Clone(),
        OuterRadius = OuterRadius,
        InnerRadius = InnerRadius,
        StrokeWidth = StrokeWidth,
        SelectGrowRatio = SelectGrowRatio,
        SelectOpacity = SelectOpacity,
        FadeInMs = FadeInMs,
        SelectTransitionMs = SelectTransitionMs,
        GapDegrees = GapDegrees,
        HideTextAboveSegments = HideTextAboveSegments,
        DefaultCorners = DefaultCorners.Clone(),
    };

    /// <summary>把越界参数收敛回合法区间，并保证内圈小于外圈。
    ///
    /// **px 与百分比一律取整**（用户在界面里看到的数就是这里存下来的数）：
    /// 显示层只负责把值念出来，不做四舍五入，因此不可能出现「标签写 167、实际是 167.188」。
    /// 代价是**存量小数会被改写**，而形状指纹包含外半径/内半径/间隙/圆角，
    /// 所以改了半径参数后，按旧值截取的背景会失配并暂停显示（文件与条目都还在）。
    ///
    /// 度数与圆角**不在取整范围内**：它们是形状的一部分，取整会连累更多指纹，
    /// 而且圆角需要小数精度。为了不让标签骗人，度数在界面上按真实值显示。
    ///
    /// **返回是否真的改动过**：调用方据此决定要不要把取整结果写回磁盘
    /// （不写回的话，界面上是整数、文件里还是 167.188，导出配置就会带着小数跑）。</summary>
    public bool Normalize()
    {
        var before = (BackdropMaterial, SegmentMaterial, Opacity, BackdropOpacity, SelectOpacity,
                      SelectGrowRatio, OuterRadius, InnerRadius, StrokeWidth, FadeInMs,
                      SelectTransitionMs, GapDegrees);

        // 枚举越界值一律收回纯色，避免手改配置文件写出未定义材质。
        if (!Enum.IsDefined(typeof(WheelMaterial), BackdropMaterial)) BackdropMaterial = WheelMaterial.Solid;
        if (!Enum.IsDefined(typeof(WheelMaterial), SegmentMaterial)) SegmentMaterial = WheelMaterial.Solid;

        // 百分比（存的是 0..1 的比例）：精确到 1%
        Opacity = Round2(Math.Clamp(Opacity, 0.1, 1.0));
        BackdropOpacity = Round2(Math.Clamp(BackdropOpacity, 0, 1.0));
        SelectOpacity = Round2(Math.Clamp(SelectOpacity, 0.1, 1.0));
        SelectGrowRatio = Round2(Math.Clamp(SelectGrowRatio, 0, 0.5));

        // 像素：取整
        OuterRadius = Math.Round(Math.Clamp(OuterRadius, 80, 420));
        InnerRadius = Math.Round(Math.Clamp(InnerRadius, 0, 320));
        if (InnerRadius > OuterRadius - 20) InnerRadius = Math.Max(0, OuterRadius - 20);
        StrokeWidth = Math.Round(Math.Clamp(StrokeWidth, 0, 10));

        // 毫秒：取整（本来就没有小数意义，顺手一起收干净）
        FadeInMs = Math.Round(Math.Clamp(FadeInMs, 0, 400));
        SelectTransitionMs = Math.Round(Math.Clamp(SelectTransitionMs, 0, 600));

        // 度数：不动
        GapDegrees = Math.Clamp(GapDegrees, 0, 6);

        var after = (BackdropMaterial, SegmentMaterial, Opacity, BackdropOpacity, SelectOpacity,
                     SelectGrowRatio, OuterRadius, InnerRadius, StrokeWidth, FadeInMs,
                     SelectTransitionMs, GapDegrees);
        return !before.Equals(after);
    }

    /// <summary>把 0..1 的比例取到 1% 精度（界面上显示的就是百分比整数）。</summary>
    private static double Round2(double value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);
}
