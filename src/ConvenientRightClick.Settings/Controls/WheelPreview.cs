using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using ConvenientRightClick.Core;

namespace ConvenientRightClick.Settings;

/// <summary>轮盘实时预览画布：与运行时共用 Core 渲染器，并支持扇区命中、悬停与拖放落点提示。</summary>
public sealed class WheelPreview : FrameworkElement
{
    /// <summary>配置依赖属性，变更后立即重绘。</summary>
    public static readonly DependencyProperty ConfigProperty = DependencyProperty.Register(
        nameof(Config), typeof(WheelConfig), typeof(WheelPreview),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>视觉状态依赖属性，承载选中态动画。</summary>
    public static readonly DependencyProperty VisualProperty = DependencyProperty.Register(
        nameof(Visual), typeof(WheelVisualState), typeof(WheelPreview),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>拖放目标扇区索引，-1 表示无目标。</summary>
    public static readonly DependencyProperty DropTargetIndexProperty = DependencyProperty.Register(
        nameof(DropTargetIndex), typeof(int), typeof(WheelPreview),
        new FrameworkPropertyMetadata(-1, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>鼠标左键点中某扇区时触发，参数为扇区索引。</summary>
    public event Action<int>? SegmentClicked;

    /// <summary>鼠标右键点中某扇区时触发，用于清除绑定。</summary>
    public event Action<int>? SegmentRightClicked;

    /// <summary>鼠标在扇区上移动时触发，-1 表示移出所有扇区。</summary>
    public event Action<int>? SegmentHovered;

    /// <summary>当前配置。</summary>
    public WheelConfig? Config
    {
        get => (WheelConfig?)GetValue(ConfigProperty);
        set => SetValue(ConfigProperty, value);
    }

    /// <summary>当前视觉状态。</summary>
    public WheelVisualState? Visual
    {
        get => (WheelVisualState?)GetValue(VisualProperty);
        set => SetValue(VisualProperty, value);
    }

    /// <summary>拖放目标扇区索引。</summary>
    public int DropTargetIndex
    {
        get => (int)GetValue(DropTargetIndexProperty);
        set => SetValue(DropTargetIndexProperty, value);
    }

    /// <summary>预览缩放比例，让轮盘完整落在可用空间内。</summary>
    private double ScaleFactor
    {
        get
        {
            var cfg = Config;
            if (cfg == null) return 1;
            // 画布半径口径统一走 WheelMetrics：二级环可能伸到一级外圈之外，漏了就会被裁掉。
            double panel = WheelMetrics.PanelRadius(cfg);
            double available = Math.Min(ActualWidth, ActualHeight) / 2 - 8;
            if (available <= 10) return 1;
            return Math.Min(1, available / panel);
        }
    }

    /// <summary>预览中心点。</summary>
    private Point Center => new(ActualWidth / 2, ActualHeight / 2);

    /// <summary>绘制预览：先画轮盘，再叠加拖放落点提示。</summary>
    protected override void OnRender(DrawingContext dc)                          // 绘制预览与落点提示 //
    {
        base.OnRender(dc);
        var cfg = Config;
        if (cfg == null || cfg.Segments.Count == 0) return;

        var state = Visual ?? new WheelVisualState();
        var center = Center;
        double scale = ScaleFactor;

        // 毛玻璃预览：预览面板本身就是一块纯色（Panel 的 #23262E），
        // 模糊它与直接用它的颜色在视觉上没有区别，因此这里把面板底色当作
        // 「背后的画面」交给渲染器 —— 这样预览给出的结果与运行时是一致的，不会骗人。
        var backdrop = new BackdropPattern
        {
            FallbackColor = new ArgbColor(255, 0x23, 0x26, 0x2E),
        };

        dc.PushTransform(new ScaleTransform(scale, scale, center.X, center.Y));
        WheelRenderer.Draw(dc, cfg, state, center, 1.0, backdrop);
        dc.Pop();

        if (DropTargetIndex >= 0 && DropTargetIndex < cfg.Segments.Count)
        {
            DrawDropHint(dc, cfg, DropTargetIndex, center, scale);
        }
    }

    /// <summary>绘制拖放落点提示：在外圈上加一道金色描边。</summary>
    private void DrawDropHint(DrawingContext dc, WheelConfig cfg, int index, Point center, double scale)   // 绘制拖放落点提示 //
    {
        var spans = RadialGeometry.ComputeSpans(cfg);
        if (index >= spans.Length) return;

        double outer = (WheelMetrics.PanelRadius(cfg) - 2) * scale;
        double inner = Math.Max(0, cfg.Style.InnerRadius - 4) * scale;
        var points = RadialGeometry.BuildSegmentPath(
            center.X, center.Y, inner, outer, spans[index].Start, spans[index].Sweep, cfg.Style.GapDegrees);

        var geo = new StreamGeometry();
        using (var ctx = geo.Open())
        {
            ctx.BeginFigure(new Point(points[0].X, points[0].Y), true, true);
            var rest = new List<Point>(points.Length - 1);
            for (int i = 1; i < points.Length; i++) rest.Add(new Point(points[i].X, points[i].Y));
            ctx.PolyLineTo(rest, true, false);
        }
        geo.Freeze();

        var pen = new Pen(new SolidColorBrush(Color.FromArgb(230, 255, 196, 64)), 2.5);
        pen.Freeze();
        dc.DrawGeometry(null, pen, geo);
    }

    /// <summary>处理鼠标移动：命中扇区则通知外部更新高亮。</summary>
    protected override void OnMouseMove(MouseEventArgs e)                        // 处理预览悬停 //
    {
        base.OnMouseMove(e);
        var cfg = Config;
        if (cfg == null) return;

        var pos = e.GetPosition(this);
        int index = HitTestPreview(cfg, pos);
        SegmentHovered?.Invoke(index);

        if (e.LeftButton == MouseButtonState.Pressed && e.RightButton == MouseButtonState.Released)
        {
            // 拖动过程中持续提示落点，便于看清将绑定到哪个扇区。
            DropTargetIndex = index;
        }
    }

    /// <summary>处理鼠标离开，清除悬停与落点提示。</summary>
    protected override void OnMouseLeave(MouseEventArgs e)                       // 处理鼠标离开预览 //
    {
        base.OnMouseLeave(e);
        SegmentHovered?.Invoke(-1);
        DropTargetIndex = -1;
    }

    /// <summary>处理左键点击：选中该扇区作为当前编辑目标。</summary>
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)        // 处理左键点击扇区 //
    {
        base.OnMouseLeftButtonDown(e);
        var cfg = Config;
        if (cfg == null) return;

        int index = HitTestPreview(cfg, e.GetPosition(this));
        if (index >= 0)
        {
            SegmentClicked?.Invoke(index);
            e.Handled = true;
        }
    }

    /// <summary>处理右键点击：清除该扇区的绑定。</summary>
    protected override void OnMouseRightButtonUp(MouseButtonEventArgs e)         // 处理右键清除绑定 //
    {
        base.OnMouseRightButtonUp(e);
        var cfg = Config;
        if (cfg == null) return;

        int index = HitTestPreview(cfg, e.GetPosition(this));
        if (index >= 0)
        {
            SegmentRightClicked?.Invoke(index);
            e.Handled = true;
        }
    }

    /// <summary>把预览坐标换算回轮盘几何坐标并做命中测试。
    ///
    /// 用与运行时同一个 <see cref="WheelHitTester"/>：预览「点得中、实际点不中」
    /// 这类分叉在两个层级（一级 + 二级）下会成倍放大，所以这次直接合并成一份。
    /// 展开的父扇区取当前视觉状态的选中索引 —— 它正是渲染二级环的那一个。</summary>
    private int HitTestPreview(WheelConfig cfg, Point pos)                       // 预览坐标命中测试 //
    {
        var center = Center;
        double scale = ScaleFactor;
        if (scale <= 0) return -1;
        double x = center.X + (pos.X - center.X) / scale;
        double y = center.Y + (pos.Y - center.Y) / scale;

        var layout = WheelLayoutFactory.Create(cfg);
        var layoutResult = layout.Compute(cfg);
        int expanded = Visual?.SelectedIndex ?? -1;
        var hit = WheelHitTester.Test(cfg, layoutResult, layout, center.X, center.Y, x, y, expanded);
        return hit.HasSegment ? hit.SegmentIndex : -1;
    }

    /// <summary>供诊断显示当前缩放比例。</summary>
    public double CurrentScale => ScaleFactor;

    /// <summary>供拖拽放置时查询落点扇区，未命中返回 -1。</summary>
    public int HitTestPoint(Point position)                                     // 查询落点扇区索引 //
    {
        var cfg = Config;
        if (cfg == null) return -1;
        return HitTestPreview(cfg, position);
    }
}
