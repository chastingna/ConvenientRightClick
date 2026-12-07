using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ConvenientRightClick.Core;
using Point = System.Windows.Point;

namespace ConvenientRightClick.Settings;

/// <summary>背景截取画布：把图片按「旋转 / 缩放 / 拖动」摆放，叠加目标轮廓。
///
/// 预览与出图**共用同一个变换矩阵**（<see cref="BuildTransform"/>），
/// 因此所见即所得 —— 变换只写一份，不会出现「预览一种、出图另一种」的错位。
///
/// 轮廓之外铺半透明灰：用 <see cref="Geometry.Combine"/> 求「视图矩形减去轮廓」，
/// 而不是画四条边拼出来 —— 圆角扇形的边界是曲线，拼不出来。</summary>
public sealed class CropCanvas : FrameworkElement
{
    /// <summary>待截取的图片。</summary>
    public ImageSource? Source { get; set; }

    /// <summary>目标轮廓（坐标原点 = 外接矩形左上角）。</summary>
    public Geometry? Outline { get; set; }

    /// <summary>外接矩形尺寸。</summary>
    public Rect OutlineBounds { get; set; } = new(0, 0, 1, 1);

    /// <summary>图片旋转角度（度）。</summary>
    public double Angle { get; set; }

    /// <summary>在「铺满外接矩形」基础上的缩放倍数。</summary>
    public double Scale { get; set; } = 1.0;

    /// <summary>缩放倍数下限，与窗口里的滑块保持一致。</summary>
    public const double MinScale = 0.2;

    /// <summary>缩放倍数上限，与窗口里的滑块保持一致。</summary>
    public const double MaxScale = 4.0;

    /// <summary>滚轮每格的缩放倍率。一格 120，向前（上滚）放大、向后缩小 ——
    /// 这是 Windows 的通用约定，不做可配置。</summary>
    private const double WheelZoomStep = 1.12;

    /// <summary>拖动位移（外接矩形坐标系，DIP）。</summary>
    public Vector Pan { get; set; }

    /// <summary>视图缩放：把外接矩形装进控件并留边。</summary>
    public double ViewScale
    {
        get
        {
            double w = ActualWidth, h = ActualHeight;
            double bw = Math.Max(1, OutlineBounds.Width), bh = Math.Max(1, OutlineBounds.Height);
            if (w <= 4 || h <= 4) return 1;
            return Math.Min(w / bw, h / bh) * 0.88;
        }
    }

    /// <summary>视图原点：外接矩形左上角在控件里的位置。</summary>
    private Point ViewOrigin
    {
        get
        {
            double s = ViewScale;
            return new Point(
                (ActualWidth - OutlineBounds.Width * s) / 2,
                (ActualHeight - OutlineBounds.Height * s) / 2);
        }
    }

    /// <summary>「铺满外接矩形」的基准缩放：取较大的一边，保证不露白。</summary>
    private double CoverScale
    {
        get
        {
            var src = Source;
            if (src == null) return 1;
            double bw = Math.Max(1, OutlineBounds.Width), bh = Math.Max(1, OutlineBounds.Height);
            double iw = Math.Max(1, src.Width), ih = Math.Max(1, src.Height);
            return Math.Max(bw / iw, bh / ih);
        }
    }

    /// <summary>源图像素 → 外接矩形单位（DIP）的比例。</summary>
    private double SourceToBoundsScale => CoverScale * Math.Max(0.05, Scale);

    /// <summary>出图分辨率相对 DIP 的倍数下限（保证小图也不糊）。</summary>
    private const double MinOutputScale = 2.0;

    /// <summary>出图分辨率相对 DIP 的倍数上限。</summary>
    private const double MaxOutputScale = 8.0;

    /// <summary>出图长边像素上限，避免大轮盘 × 高分辨率图组合出超大文件。</summary>
    private const double MaxOutputPixels = 1600;

    /// <summary>出图分辨率：让「源图 1 像素 ≈ 出图 1 像素」。
    ///
    /// 旧实现把它写死成 2（= 外接矩形 DIP × 2），理由是「扇形在屏幕上就那么大，够用了」。
    /// 对屏幕显示确实够用，但代价是把来源图的信息丢掉一大半且不可逆 ——
    /// 一张 2267×1315 的原图配 167×170 DIP 的扇形，出图只有 344×350，等于丢掉 6.6 倍。
    /// 现在按来源分辨率出图，再用长边上限兜底；运行时解码另有上限，
    /// 所以文件里留着细节，每帧的贴图开销也不会跟着涨。</summary>
    public double OutputScale
    {
        get
        {
            if (Source == null) return MinOutputScale;
            double s = SourceToBoundsScale;
            if (s <= 1e-9) return MinOutputScale;
            double wanted = 1.0 / s;
            double longest = Math.Max(1, Math.Max(OutlineBounds.Width, OutlineBounds.Height));
            wanted = Math.Min(wanted, MaxOutputPixels / longest);
            return Math.Clamp(wanted, MinOutputScale, MaxOutputScale);
        }
    }

    /// <summary>构造「图片坐标 → 外接矩形坐标」的变换。预览与出图共用。</summary>
    public Matrix BuildTransform()                                              // 构造图片变换 //
    {
        var src = Source;
        if (src == null) return Matrix.Identity;

        double s = SourceToBoundsScale;
        double cx = OutlineBounds.Width / 2 + Pan.X;
        double cy = OutlineBounds.Height / 2 + Pan.Y;

        var m = new Matrix();
        m.Translate(-src.Width / 2.0, -src.Height / 2.0);   // 图片中心移到原点
        m.Scale(s, s);
        m.Rotate(Angle);
        m.Translate(cx, cy);                                // 放到外接矩形中心（含拖动）
        return m;
    }

    /// <summary>绘制。</summary>
    protected override void OnRender(DrawingContext dc)                         // 绘制截取预览 //
    {
        base.OnRender(dc);
        dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x14, 0x16, 0x1B)), null,
            new Rect(0, 0, ActualWidth, ActualHeight));

        var src = Source;
        if (src == null || Outline == null) return;

        double vs = ViewScale;
        var origin = ViewOrigin;
        var transform = BuildTransform();

        dc.PushTransform(new TranslateTransform(origin.X, origin.Y));
        dc.PushTransform(new ScaleTransform(vs, vs));

        // ① 图片（整幅都画：轮廓外的部分压暗后仍然可见，便于判断取景）
        var group = new DrawingGroup();
        using (var g = group.Open())
        {
            g.PushTransform(new MatrixTransform(transform));
            g.DrawImage(src, new Rect(0, 0, src.Width, src.Height));
            g.Pop();
        }
        dc.DrawDrawing(group);

        // ② 轮廓之外压暗
        double bw = OutlineBounds.Width, bh = OutlineBounds.Height;
        var viewRect = new RectangleGeometry(new Rect(-bw, -bh, bw * 3, bh * 3));
        var outside = Geometry.Combine(viewRect, Outline, GeometryCombineMode.Exclude, Transform.Identity);
        dc.DrawGeometry(new SolidColorBrush(Color.FromArgb(150, 0x18, 0x1A, 0x21)), null, outside);

        // ③ 只描边、不填充的轮廓
        var pen = new Pen(new SolidColorBrush(Color.FromRgb(0x7F, 0xB4, 0xFF)), 1.6 / vs);
        pen.Freeze();
        dc.DrawGeometry(null, pen, Outline);

        dc.Pop();
        dc.Pop();
    }

    /// <summary>滚轮缩放：**向前（上滚）放大、向后（下滚）缩小**，
    /// 并且以光标所在处为锚点 —— 缩放时光标下面的画面不动，手感才对。</summary>
    protected override void OnMouseWheel(MouseWheelEventArgs e)                // 滚轮缩放 //
    {
        base.OnMouseWheel(e);
        if (Source == null || e.Delta == 0) return;

        ZoomAt(e.GetPosition(this), Math.Pow(WheelZoomStep, e.Delta / 120.0));
        e.Handled = true;      // 不要让它再冒泡给别的可滚动的东西
    }

    /// <summary>以控件上的某一点为锚点缩放：锚点下面的画面保持不动。
    /// 倍率会被夹到与滑块相同的区间，两边不会各说各话。</summary>
    public void ZoomAt(Point anchor, double factor)                             // 按锚点缩放 //
    {
        if (Source == null || factor <= 0) return;

        double before = Scale;
        double after = Math.Clamp(before * factor, MinScale, MaxScale);
        if (Math.Abs(after - before) < 1e-9) return;    // 已经顶到边界，不做无意义的位移

        // 锚点从控件坐标换到「外接矩形坐标系」。视图缩放与视图原点都只跟控件尺寸有关，
        // 缩放前后不变，所以这里用缩放前那一套换算即可。
        double vs = Math.Max(0.01, ViewScale);
        var origin = ViewOrigin;
        double bx = (anchor.X - origin.X) / vs;
        double by = (anchor.Y - origin.Y) / vs;

        var pan = CropGeometryZoom(bx, by, after / before);

        Scale = after;
        Pan = new Vector(pan.X, pan.Y);
        InvalidateVisual();
        Changed?.Invoke();
    }

    /// <summary>调 Core 的纯数学解算（本类只管坐标换算与重绘）。</summary>
    private (double X, double Y) CropGeometryZoom(double anchorX, double anchorY, double factor)   // 解算新位移 //
        => CropZoom.SolvePan(OutlineBounds.Width, OutlineBounds.Height,
            Pan.X, Pan.Y, anchorX, anchorY, factor);

    /// <summary>拖动图片。</summary>
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)       // 开始拖动 //
    {
        base.OnMouseLeftButtonDown(e);
        _dragFrom = e.GetPosition(this);
        _dragPan = Pan;
        CaptureMouse();
        e.Handled = true;
    }

    /// <summary>拖动中。</summary>
    protected override void OnMouseMove(MouseEventArgs e)                       // 拖动中 //
    {
        base.OnMouseMove(e);
        if (!IsMouseCaptured) return;
        var now = e.GetPosition(this);
        double vs = Math.Max(0.01, ViewScale);
        Pan = new Vector(
            _dragPan.X + (now.X - _dragFrom.X) / vs,
            _dragPan.Y + (now.Y - _dragFrom.Y) / vs);
        InvalidateVisual();
        Changed?.Invoke();
    }

    /// <summary>结束拖动。</summary>
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)         // 结束拖动 //
    {
        base.OnMouseLeftButtonUp(e);
        if (IsMouseCaptured) ReleaseMouseCapture();
    }

    private Point _dragFrom;
    private Vector _dragPan;

    /// <summary>变换改变时通知外部刷新滑块显示。</summary>
    public event Action? Changed;

    /// <summary>把当前取景渲染成成品背景图（轮廓内不透明、轮廓外透明）。</summary>
    public BitmapSource? RenderCrop()                                           // 渲染截取结果 //
    {
        var src = Source;
        if (src == null || Outline == null) return null;

        double bw = Math.Max(1, OutlineBounds.Width), bh = Math.Max(1, OutlineBounds.Height);
        int pw = Math.Max(1, (int)Math.Round(bw * OutputScale));
        int ph = Math.Max(1, (int)Math.Round(bh * OutputScale));

        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.PushTransform(new ScaleTransform(OutputScale, OutputScale));
            dc.PushClip(Outline);
            var group = new DrawingGroup();
            using (var g = group.Open())
            {
                g.PushTransform(new MatrixTransform(BuildTransform()));
                g.DrawImage(src, new Rect(0, 0, src.Width, src.Height));
                g.Pop();
            }
            dc.DrawDrawing(group);
            dc.Pop();
            dc.Pop();
        }

        var rtb = new RenderTargetBitmap(pw, ph, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(visual);
        rtb.Freeze();
        return rtb;
    }

    /// <summary>重置为「铺满 + 不旋转 + 不拖动」。</summary>
    public void ResetFit()                                                      // 重置取景 //
    {
        Angle = 0;
        Scale = 1.0;
        Pan = default;
        InvalidateVisual();
        Changed?.Invoke();
    }
}
