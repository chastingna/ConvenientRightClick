using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using ConvenientRightClick.Core;
using Point = System.Windows.Point;

namespace ConvenientRightClick.Runtime;

/// <summary>轮盘呈现层（重写版）：只负责「把轮盘画出来」，并为整窗淡入提供驱动。
///
/// 设计要点（这是与旧实现最本质的区别）：
///   1. 轮盘的绘制**与淡入进度无关** —— 任何时刻画出来的都是完整轮盘。
///      扇区着色只乘配置里的「整体不透明度」（style.Opacity）。
///   2. 淡入由**整个窗口的 Opacity** 0→1 承担，不再让出现进度参与每个扇区的着色。
///
/// 这样做的直接收益：
///   · 窗口刚显示时，图层表面已经是完整轮盘，不存在「首次绘制才知道画什么」的空表面；
///   · 淡入是整窗透明度变化，从 0 到 1 范围完整，观感明显（不会再出现「设了 400ms 也看不出来」）；
///   · 两者互不干扰，不需要靠「先画一帧再归零」这种抢时序的技巧。
///
/// 本类不隐藏窗口：收起时只把整窗透明度归零（不调用 Hide/Show），
/// 从而避免分层窗口合成表面反复重建带来的过渡帧。</summary>
internal sealed class WheelSurface : FrameworkElement
{
    /// <summary>开发期：用与运行时完全相同的绘制入口画一次，供离线渲染比对工具使用。</summary>
    public void PaintForDebug(DrawingContext dc)                                // 开发期绘制入口 //
    {
        if (DebugLog.Enabled)
        {
            DebugLog.Write($"【PaintForDebug】段数={_config.Segments.Count} " +
                           $"形状数={_layoutResult.Shapes.Length} " +
                           $"圆心=({_center.X:F1},{_center.Y:F1}) 尺寸={Width:F1}x{Height:F1} " +
                           $"样式={_config.SegmentStyleKind}");
        }
        WheelPainter.Paint(dc, _config, _layout, _layoutResult, _styleResolver, _state, _center);
    }

    private readonly DispatcherTimer _fade;
    private long _fadeStart;
    private double _fadeMs;

    /// <summary>当前配置。</summary>
    private WheelConfig _config = WheelConfig.CreateDefault();

    /// <summary>当前布局与其计算结果（配置变更时重建）。</summary>
    private IWheelLayout _layout = new AnnularLayout();
    private WheelLayoutResult _layoutResult = new() { Shapes = Array.Empty<SegmentShape>() };
    private ISegmentStyleResolver _styleResolver = new UniformStyleResolver();

    /// <summary>动画状态（只用于选中态，不再承担淡入）。</summary>
    private readonly WheelVisualState _state = new();

    /// <summary>绘制圆心（相对本元素左上角，DIP）。</summary>
    private Point _center;

    /// <summary>淡入完成时触发。</summary>
    public event Action? FadeCompleted;

    /// <summary>当前是否处于淡入中。</summary>
    public bool IsFading => _fade.IsEnabled;

    /// <summary>构造呈现层。</summary>
    public WheelSurface()                                                       // 构造呈现层 //
    {
        IsHitTestVisible = false;
        _fade = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(8),
        };
        _fade.Tick += OnFadeTick;
    }

    /// <summary>应用新配置：重建布局、配色与几何缓存，并同步尺寸。</summary>
    public void ApplyConfig(WheelConfig config)                                 // 应用新配置 //
    {
        _config = config;
        _layout = WheelLayoutFactory.Create(_config);
        _layoutResult = _layout.Compute(_config);
        _styleResolver = SegmentStyleFactory.Create(_config);

        double half = PanelRadius;
        Width = half * 2;
        Height = half * 2;
        _center = new Point(half, half);
        _state.Reset(_config.Segments.Count, appear: false);
        InvalidateVisual();
    }

    /// <summary>轮盘绘制半径：口径统一走 WheelMetrics（含二级环可能伸得更远的部分）。</summary>
    private double PanelRadius => WheelMetrics.PanelRadius(_config);

    /// <summary>绘制半径（供窗口计算尺寸与圆心）。</summary>
    public double DrawRadius => PanelRadius;

    /// <summary>绘制圆心。</summary>
    public Point Center => _center;

    /// <summary>设定绘制圆心（窗口被工作区夹紧时，圆心仍是按下点，需由窗口算好传入）。</summary>
    public void SetCenter(Point center)                                         // 设定绘制圆心 //
    {
        _center = center;
        InvalidateVisual();
    }

    /// <summary>唤出前重置动画状态：把上一次手势留下的选中动画清零。
    ///
    /// 必须有：收起时只把选中索引置 -1，选中混合比例是靠帧驱动缓动回落的，
    /// 而收起后驱动就不再推进。若不在唤出前清零，上一次选中的那个扇区会带着
    /// 「仍处于选中过渡中」的不透明度出现在新一次唤出里，看起来就是某个扇区亮了一瞬。</summary>
    public void PrepareReveal()                                                 // 唤出前重置动画状态 //
        => _state.Reset(_config.Segments.Count, appear: true);

    /// <summary>淡入时长（毫秒），取自配置的 FadeInMs。</summary>
    public double FadeDurationMs => Math.Max(0, _config.Style.FadeInMs);

    /// <summary>材质请求层级（已废弃：系统背景材质在分层窗口上不可用，保留仅为兼容调用方）。</summary>
    public WheelMaterial Material => _config.Style.BackdropMaterial;

    /// <summary>主色调（供材质着色）。</summary>
    public ArgbColor PrimaryColor => _config.Style.PrimaryColor;

    /// <summary>当前选中的扇区索引，-1 表示无。</summary>
    public int SelectedIndex => _state.SelectedIndex;

    /// <summary>当前选中的二级扇区索引，-1 表示没落在二级扇面里。</summary>
    public int SelectedSubIndex => _state.SelectedSubIndex;

    /// <summary>更新鼠标位置对应的选中扇区（一级 + 二级一起判）。</summary>
    public void UpdateSelection(double localX, double localY)                   // 更新选中扇区 //
    {
        // 展开的父扇区由上一帧的选中态给出：指针必须先落在一级环上才会展开二级，
        // 因此用「当前选中」当展开态是自洽的，不需要额外状态。
        var hit = WheelHitTester.Test(_config, _layoutResult, _layout, _center.X, _center.Y,
            localX, localY, _state.SelectedIndex);
        int idx = hit.HasSegment ? hit.SegmentIndex : -1;
        int sub = idx >= 0 ? hit.SubIndex : -1;

        if (idx != _state.SelectedIndex || sub != _state.SelectedSubIndex)
        {
            _state.SetSelected(idx);
            _state.SetSelectedSub(sub);
            if (DebugLog.Enabled)
            {
                DebugLog.Write($"选中变化 -> 一级={idx} 二级={sub} 本地=({localX:F0},{localY:F0}) " +
                               $"距圆心={hit.Distance:F0} 死区={hit.InDeadZone}");
            }
        }
        InvalidateVisual();
    }

    /// <summary>清除选中态。</summary>
    public void ClearSelection()                                                // 清除选中态 //
    {
        _state.SetSelected(-1);
        _state.SetSelectedSub(-1);
    }

    /// <summary>取得当前选中项对应的动作：落在二级扇面里取二级动作，否则取一级动作。</summary>
    public ActionConfig? SelectedAction                                         // 当前选中动作 //
    {
        get
        {
            int i = _state.SelectedIndex;
            if (i < 0 || i >= _config.Segments.Count) return null;

            int s = _state.SelectedSubIndex;
            if (s >= 0)
            {
                var sub = _config.Segments[i].SubMenu;
                if (sub != null && s < sub.Items.Count) return sub.Items[s].Action;
                return null;        // 二级索引越界：不执行任何动作，而不是退回父扇区
            }

            // 二级目录自己没有动作：指针只停在父扇区上时松手什么也不做。
            if (_config.Segments[i].Action.Kind == ActionKind.SubMenu) return null;
            return _config.Segments[i].Action;
        }
    }

    /// <summary>推进选中态动画（由窗口每帧调用）。</summary>
    public void AdvanceSelection(double dtMs)                                   // 推进选中动画 //
    {
        _state.Advance(_config, Math.Clamp(dtMs, 1, 60));
        InvalidateVisual();
    }

    /// <summary>开始淡入（由窗口在显示后调用）。</summary>
    public void BeginFade(double durationMs)                                    // 开始淡入 //
    {
        _fadeMs = Math.Max(0, durationMs);
        _fadeStart = Environment.TickCount64;
        if (_fadeMs <= 0) { _fade.Stop(); FadeCompleted?.Invoke(); return; }
        _fade.Start();
    }

    /// <summary>停止淡入。</summary>
    public void StopFade()                                                      // 停止淡入 //
        => _fade.Stop();

    /// <summary>淡入进度 0..1（供诊断与窗口透明度使用）。</summary>
    public double FadeProgress                                                  // 淡入进度 //
    {
        get
        {
            if (_fadeMs <= 0) return 1.0;
            double t = (Environment.TickCount64 - _fadeStart) / _fadeMs;
            return Math.Clamp(t, 0, 1);
        }
    }

    /// <summary>每帧推进淡入。</summary>
    private void OnFadeTick(object? sender, EventArgs e)                        // 推进淡入 //
    {
        if (FadeProgress >= 1.0)
        {
            _fade.Stop();
            FadeCompleted?.Invoke();
        }
    }

    /// <summary>开发期诊断：当前绘制所用的段 0 路径多边形（用于核对圆角是否真的进入绘制）。</summary>
    public (double X, double Y)[] DebugShape0Polygon()
    {
        if (_layoutResult.Shapes.Length == 0) return Array.Empty<(double, double)>();
        var shape = _layoutResult.Shapes[0];
        var visual = _styleResolver.Resolve(_config, 0, false, 1.0, 1.0);
        var grown = shape with { OuterRadius = shape.OuterRadius * (1 + visual.GrowRatio) };
        return _layout.BuildPath(_config, grown, _center.X, _center.Y).ToPolygon();
    }

    /// <summary>绘制：完整轮盘；不透明度来自配置，与淡入进度无关。</summary>
    protected override void OnRender(DrawingContext dc)                         // 绘制轮盘 //
    {
        base.OnRender(dc);
        WheelPainter.Paint(dc, _config, _layout, _layoutResult, _styleResolver, _state, _center, _backdrop);
    }

    /// <summary>背后画面的取样结果（毛玻璃用）。由窗口在唤出时抓取并注入。</summary>
    private BackdropPattern? _backdrop;

    /// <summary>注入背后画面取样；null 表示不可用（毛玻璃会退化成代表色）。</summary>
    public void SetBackdropPattern(BackdropPattern? pattern)                    // 注入背后画面取样 //
    {
        _backdrop = pattern;
        InvalidateVisual();
    }

    /// <summary>当前材质是否需要「背后的画面」。两种材质都不用毛玻璃时就不必抓图。</summary>
    public bool NeedsBackdrop => IsGlass(_config.Style.BackdropMaterial)
                                 || IsGlass(_config.Style.SegmentMaterial);

    private static bool IsGlass(WheelMaterial material)
        => material is WheelMaterial.Blur or WheelMaterial.Acrylic;

    /// <summary>背景材质（供诊断显示）。</summary>
    public WheelMaterial BackdropMaterial => _config.Style.BackdropMaterial;

    /// <summary>功能区材质（供诊断显示）。</summary>
    public WheelMaterial SegmentMaterial => _config.Style.SegmentMaterial;
}
