using System.Windows;
using System.Windows.Media;
using ConvenientRightClick.Core;
using Point = System.Windows.Point;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using SolidColorBrush = System.Windows.Media.SolidColorBrush;

namespace ConvenientRightClick.Runtime;

/// <summary>轮盘浮层窗口（重写版）：无边框、不抢焦点、鼠标穿透。
///
/// ── 绘制与淡入的设计（与旧实现的关键区别）─────────────────────────────────
/// 绘制：委托给 WheelSurface，**永远以 100% 不透明画整个轮盘**，
///       绘制结果不依赖任何「出现进度」。
/// 淡入：由**本窗口的 Opacity** 0→1 承担，不再让出现进度参与扇区着色。
///
/// 为什么这样能同时做到「淡入明显」和「不闪烁」：
///   旧实现把出现进度当成绘制期 alpha，进度为 0 时首帧画出来接近空白；
///   而窗口刚被映射到屏幕时合成表面本来就是空的，两者叠加就是「轮盘消失一瞬」。
///   改成整窗 Opacity 之后，图层表面在任何时刻都是完整轮盘（始终有内容），
///   淡入只是整窗透明度从 0 到 1 —— 范围完整所以观感明显，且与绘制完全解耦。
///
/// 收起方式：把 Opacity 归零，**不调用 Hide()**，从而避免分层窗口合成表面
/// 反复重建带来的过渡帧；窗口自身一直保持显示状态。</summary>
internal sealed class WheelWindow : Window
{
    private readonly WheelSurface _surface = new();

    /// <summary>窗口当前的物理位置（屏幕像素）。</summary>
    private int _left;
    private int _top;
    private int _physicalWidth;

    /// <summary>最近一次指针位置（屏幕物理像素）。</summary>
    private int _screenX;
    private int _screenY;

    /// <summary>是否处于唤出状态。</summary>
    private bool _revealed;

    /// <summary>选中扇区索引，-1 表示无。</summary>
    public int SelectedIndex => _surface.SelectedIndex;

    /// <summary>覆盖材质层级，-1 表示跟随配置。</summary>
    public int MaterialOverride { get; set; } = -1;

    /// <summary>构造轮盘窗口。</summary>
    public WheelWindow()                                                        // 构造轮盘浮层窗口 //
    {
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        AllowsTransparency = true;
        Background = new SolidColorBrush(Color.FromArgb(0, 0, 0, 0));
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        SnapsToDevicePixels = true;
        UseLayoutRounding = true;
        IsHitTestVisible = false;

        // 整个窗口的透明度就是淡入进度：初始 0，唤出时从 0 升到 1。
        Opacity = 0.0;

        Content = _surface;
        _surface.FadeCompleted += () => { /* 淡入结束；如需收尾动作可在此扩展 */ };
    }

    /// <summary>应用新配置。</summary>
    public void ApplyConfig(WheelConfig config)                                 // 应用新配置 //
    {
        _surface.ApplyConfig(config);
        Width = _surface.Width;
        Height = _surface.Height;
    }

    /// <summary>启动预处理：建句柄、设好穿透与置顶，窗口保持隐藏。
    /// 位置与尺寸在唤出时按按下点直接设定（Win32 物理像素）。</summary>
    public void PrepareHidden()                                                 // 启动预处理 //
    {
        _revealed = false;
        Opacity = 0.0;
        try
        {
            var handle = new System.Windows.Interop.WindowInteropHelper(this).EnsureHandle();
            NativeMethods.ShowWindow(handle, NativeMethods.SW_HIDE);
            ApplyNonActivatingTopmost();
            DebugLog.Write($"预处理(重写版)：句柄=0x{handle.ToInt64():X} " +
                           $"ExStyle=0x{NativeMethods.GetWindowExStyle(handle):X8} 缩放={GetToDeviceScale():F2}");
        }
        catch (Exception ex)
        {
            DebugLog.Write($"预处理失败：{ex.Message}");
        }
    }

    /// <summary>在指定屏幕坐标处唤出轮盘，圆心锁定为按下点。</summary>
    public void Reveal(int screenX, int screenY)                                // 在指定位置唤出轮盘 //
    {
        _screenX = screenX;
        _screenY = screenY;
        _surface.ClearSelection();
        // 丢弃上一次手势的选中动画残留（详见 WheelSurface.PrepareReveal）。
        _surface.PrepareReveal();
        _revealed = true;

        // ① 先按按下点定位并设定尺寸（Win32 物理像素，不用 WPF 的 Left/Top 做几何）。
        PositionAt(screenX, screenY);

        // ①′ 抓取背后的画面（毛玻璃材质用）。必须在这一刻抓：
        //     此刻窗口不是隐藏（首次）就是 Opacity=0（后续），分层窗口此时完全不参与合成，
        //     截屏拿到的就是干净的桌面/窗口内容，不会把自己的上一帧截进去。
        CaptureBackdropIfNeeded();

        // ② 先画好首帧再显示：绘制与淡入完全解耦，首帧就是完整轮盘（不透明）。
        _surface.InvalidateVisual();
        _surface.UpdateLayout();
        if (!IsVisible) Show();

        // ③ 显示后启动淡入：整窗 Opacity 0 → 1。
        //    注意 Opacity 在 PositionAt 之前就已归零，因此即使 Show() 先呈现，
        //    用户看到的也是透明窗口，随后才是平滑渐入。
        Opacity = 0.0;
        double fadeMs = _surface.FadeDurationMs;
        _surface.BeginFade(fadeMs);
        StartFadeDriver(fadeMs);
        StartSelectionDriver();
        ApplyNonActivatingTopmost();
        StartProbeIfNeeded();
    }

    /// <summary>抓取窗口背后的画面并注入呈现层；材质里没用毛玻璃时直接跳过（省掉截屏开销）。</summary>
    private void CaptureBackdropIfNeeded()                                      // 按需抓取背后画面 //
    {
        if (!_surface.NeedsBackdrop)
        {
            _surface.SetBackdropPattern(null);
            return;
        }

        long t0 = Environment.TickCount64;
        var pattern = ScreenBlur.Capture(_left, _top, _physicalWidth);
        _surface.SetBackdropPattern(pattern);
        long dt = Environment.TickCount64 - t0;
        if (DebugLog.Enabled)
        {
            DebugLog.Write($"背景抓图：矩形=({_left},{_top},{_physicalWidth}) 耗时={dt}ms " +
                           $"成功={pattern?.HasImage == true}");
        }
    }

    /// <summary>选中态动画的帧驱动。
    ///
    /// 必须有：选中时扇区要「向外扩大 + 变蓝」，其中扩大量是**逐帧插值**出来的
    /// （WheelVisualState.Advance 按 SelectTransitionMs 做 ease-out 缓动）。
    /// 只更新选中索引而不推进动画，尺寸就只会停在初始值 —— 表现为「不会向外扩大」。
    /// 重写窗口时曾漏掉这个驱动，此处补回。</summary>
    private void StartSelectionDriver()                                         // 启动选中动画帧驱动 //
    {
        if (_selectionDriver != null) return;
        _selectionTick = Environment.TickCount64;
        var t = new System.Windows.Threading.DispatcherTimer(
            System.Windows.Threading.DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(16),   // 约 60fps
        };
        t.Tick += (_, _) =>
        {
            if (!_revealed) return;
            long now = Environment.TickCount64;
            double dt = now - _selectionTick;
            _selectionTick = now;
            _surface.AdvanceSelection(dt);
        };
        _selectionDriver = t;
        t.Start();
    }

    /// <summary>选中动画驱动定时器。</summary>
    private System.Windows.Threading.DispatcherTimer? _selectionDriver;

    /// <summary>上一帧时刻，用于计算 dt。</summary>
    private long _selectionTick;

    /// <summary>驱动整窗透明度 0→1。</summary>
    private System.Windows.Threading.DispatcherTimer? _fadeDriver;

    /// <summary>启动整窗透明度淡入。</summary>
    private void StartFadeDriver(double durationMs)                             // 启动整窗淡入 //
    {
        _fadeDriver?.Stop();
        if (durationMs <= 0) { Opacity = 1.0; return; }

        long start = Environment.TickCount64;
        var timer = new System.Windows.Threading.DispatcherTimer(
            System.Windows.Threading.DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(8),
        };
        timer.Tick += (_, _) =>
        {
            double t = (Environment.TickCount64 - start) / durationMs;
            if (t >= 1.0)
            {
                timer.Stop();
                Opacity = 1.0;
                return;
            }
            Opacity = t;
        };
        _fadeDriver = timer;
        timer.Start();
    }

    /// <summary>收起轮盘：整窗透明度归零，不隐藏窗口（避免合成表面重建）。</summary>
    public void Dismiss()                                                       // 收起轮盘 //
    {
        _fadeDriver?.Stop();
        _fadeDriver = null;
        _surface.StopFade();
        _surface.ClearSelection();
        _revealed = false;
        Opacity = 0.0;
    }

    /// <summary>更新鼠标位置并刷新高亮扇区。</summary>
    public void UpdatePointer(int screenX, int screenY)                         // 更新鼠标位置与高亮 //
    {
        _screenX = screenX;
        _screenY = screenY;
        if (!_revealed) return;

        // 物理屏幕坐标 → 窗口内 DIP 坐标。几何一律自己算，不用 PointFromScreen
        // （它在「无激活 + 分层 + 穿透」的浮层窗口上会与 DPI 换算叠加成双重缩放）。
        double scale = GetToDeviceScale();
        double localX = screenX / scale - _left / scale;
        double localY = screenY / scale - _top / scale;
        _surface.UpdateSelection(localX, localY);

        if (DebugLog.Enabled)
        {
            DebugLog.Write($"高亮 扇区={_surface.SelectedIndex} 物理=({screenX},{screenY}) " +
                           $"本地=({localX:F0},{localY:F0}) 窗口=({_left},{_top}) 缩放={scale:F2}");
        }
    }

    /// <summary>每帧推进选中态动画。</summary>
    public void AdvanceSelection(double dtMs)                                   // 推进选中动画 //
    {
        if (_revealed) _surface.AdvanceSelection(dtMs);
    }

    /// <summary>取得当前选中扇区绑定的动作。</summary>
    public ActionConfig? GetSelectedAction()                                    // 取得当前选中动作 //
        => _surface.SelectedAction;

    /// <summary>把窗口摆放到以按下点为中心的位置，限制在当前显示器工作区内。
    /// 全程 Win32 物理像素，避免 WPF 的 DIP Left/Top 与物理坐标混用导致圆心错位。</summary>
    private void PositionAt(int screenX, int screenY)                           // 把窗口摆放到按下点为中心 //
    {
        var handle = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        double scale = GetToDeviceScale();
        if (scale <= 0) scale = 1;

        double radius = _surface.DrawRadius;
        int pw = (int)Math.Round(radius * 2 * scale);
        int ph = pw;

        int left = screenX - pw / 2;
        int top = screenY - ph / 2;

        IntPtr monitor = NativeMethods.MonitorFromPoint(
            new NativeMethods.POINT { X = screenX, Y = screenY },
            NativeMethods.MONITOR_DEFAULTTONEAREST);
        var info = new NativeMethods.MONITORINFO
        {
            cbSize = System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.MONITORINFO>(),
        };
        if (NativeMethods.GetMonitorInfoW(monitor, ref info))
        {
            var work = info.rcWork;
            left = Math.Clamp(left, work.Left, Math.Max(work.Left, work.Right - pw));
            top = Math.Clamp(top, work.Top, Math.Max(work.Top, work.Bottom - ph));
        }

        _left = left;
        _top = top;
        _physicalWidth = pw;

        // 圆心严格等于按下点，不受工作区夹紧影响：绘制层用它，命中测试也用同一个值。
        double dipCenter = (screenX - left) / scale;
        double dipCenterY = (screenY - top) / scale;
        _centerDipX = dipCenter;
        _centerDipY = dipCenterY;
        _surface.SetCenter(new Point(dipCenter, dipCenterY));

        if (handle != IntPtr.Zero)
        {
            // SWP_NOZORDER|SWP_NOACTIVATE：只移动/改尺寸，不改 Z 序、不抢焦点。
            NativeMethods.SetWindowPos(handle, IntPtr.Zero, left, top, pw, ph, 0x0004 | 0x0010);
        }

        if (DebugLog.Enabled)
        {
            DebugLog.Write($"定位 按下=({screenX},{screenY}) 窗口=({left},{top}) 尺寸=({pw}x{ph}) " +
                           $"缩放={scale:F2} 圆心DIP=({dipCenter:F0},{(screenY - top) / scale:F0})");
        }
    }

    /// <summary>取得本窗口的设备→DIP 缩放比。</summary>
    private double GetToDeviceScale()                                           // 取得设备到 DIP 的缩放比 //
    {
        var src = PresentationSource.FromVisual(this);
        var m = src?.CompositionTarget?.TransformToDevice;
        if (m.HasValue && m.Value.M11 > 0) return m.Value.M11;
        try
        {
            double dip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
            if (dip > 0) return dip;
        }
        catch (Exception) { }
        return 1.0;
    }

    /// <summary>置顶但不激活。在窗口未显示时调用，避免显示后再改 Z 序引起重排。</summary>
    private void ApplyNonActivatingTopmost()                                    // 置顶但不激活 //
    {
        var handle = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero) return;
        // SWP_NOSIZE|SWP_NOMOVE|SWP_NOACTIVATE，HWND_TOPMOST
        NativeMethods.SetWindowPos(handle, new IntPtr(-1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);
    }

    /// <summary>窗口句柄就绪后设置穿透与材质。</summary>
    protected override void OnSourceInitialized(EventArgs e)                    // 句柄就绪后设置穿透与材质 //
    {
        base.OnSourceInitialized(e);
        // WPF 的 IsHitTestVisible 只影响内部命中测试，对 Win32 无效，必须改扩展样式：
        // 按住右键期间钩子会吞掉移动消息，此时若轮盘窗口还接收鼠标，
        // 光标重绘就没人处理，表现为「指针不动」。
        var handle = new System.Windows.Interop.WindowInteropHelper(this).Handle;
        bool ok = NativeMethods.AddWindowExStyle(handle,
            NativeMethods.WS_EX_TRANSPARENT | NativeMethods.WS_EX_NOACTIVATE | NativeMethods.WS_EX_TOOLWINDOW);
        DebugLog.Write($"轮盘窗口穿透设置: 成功={ok} 句柄=0x{handle.ToInt64():X} " +
                       $"ExStyle=0x{NativeMethods.GetWindowExStyle(handle):X8}");

        // 注意：这里**不再**请求任何 DWM 系统背景材质。
        // 本窗口是分层窗口（AllowsTransparency），系统背景材质在该架构上不可能生效，
        // 强行调用只会留下「轮盘外面多出一个方块背景」。毛玻璃改由 ScreenBlur 自绘。
        DebugLog.Write($"材质：背景={_surface.BackdropMaterial} 功能区={_surface.SegmentMaterial}（自绘，不使用系统背景材质）");
    }

    // ── 开发期诊断（接口保持不变，便于既有工具继续使用）──────────────────────

    /// <summary>开发期：连续抓图开关。</summary>
    public static bool FlashProbeEnabled { get; set; }

    /// <summary>开发期：抓图目录。</summary>
    public string FlashProbeDir { get; set; } = "";

    /// <summary>开发期：无条件落盘。</summary>
    public static bool ProbeDumpAll { get; set; } = true;

    /// <summary>开发期：标记落盘窗口（重写版为常驻落盘，这里保留为兼容空操作）。</summary>
    public void MarkProbeDump() { }

    /// <summary>开发期：启用/停用连续抓图。</summary>
    public void EnableContinuousProbe(bool on) { FlashProbeEnabled = on; }

    /// <summary>开发期：抓图线程（独立线程，约 30fps，跟随光标区域）。
    /// 用于取「屏幕实际合成结果」作为判断闪烁的唯一可靠依据。</summary>
    private Thread? _probeThread;

    /// <summary>开发期：启动抓图线程（只启动一次）。</summary>
    private void StartProbeIfNeeded()                                           // 启动抓图线程 //
    {
        if (!FlashProbeEnabled || string.IsNullOrEmpty(FlashProbeDir)) return;
        if (_probeThread != null) return;
        try { System.IO.Directory.CreateDirectory(FlashProbeDir); } catch (Exception) { return; }

        string dir = FlashProbeDir;
        bool all = ProbeDumpAll;
        var t = new Thread(() =>
        {
            long t0 = Environment.TickCount64;
            int idx = 0;
            while (true)
            {
                long dt = Environment.TickCount64 - t0;
                if (dt > 120000 || idx > 200000) break;
                if (!NativeMethods.GetCursorPos(out var pt)) { Thread.Sleep(4); continue; }
                try
                {
                    const int half = 260;
                    using var bmp = new System.Drawing.Bitmap(half * 2, half * 2);
                    using (var g = System.Drawing.Graphics.FromImage(bmp))
                    {
                        g.CopyFromScreen(pt.X - half, pt.Y - half, 0, 0,
                            new System.Drawing.Size(half * 2, half * 2));
                    }
                    if (all || Opacity > 0.001)
                    {
                        bmp.Save(System.IO.Path.Combine(dir, $"p{idx:D5}_{dt:D6}ms.png"),
                            System.Drawing.Imaging.ImageFormat.Png);
                    }
                }
                catch (Exception) { }
                idx++;
                Thread.Sleep(2);
            }
        })
        { IsBackground = true, Name = "ConvenientRightClick.Probe" };
        _probeThread = t;
        t.Start();
    }

    /// <summary>开发期：窗口在屏幕上的物理矩形（左、上、边长）。圆心即按下点，
    /// 半径即 边长/2；离线工具据此定位取样点，无需自行推算 DPI 缩放。</summary>
    public (int Left, int Top, int Size) DebugScreenRect => (_left, _top, _physicalWidth);

    /// <summary>开发期：淡入进度。</summary>
    public double DebugRevealProgress => _surface.FadeProgress;

    /// <summary>开发期：--debug-point <dx> <dy> 唤出后把指针设到「圆心 + 偏移」处，
    /// 用于验证选中高亮（不必依赖真实鼠标移动到扇区上）。</summary>
    public void DebugPointAt(int dx, int dy)                                    // 开发期设定指针位置 //
    {
        double scale = GetToDeviceScale();
        int px = _left + (int)Math.Round((_centerDipX + dx) * scale);
        int py = _top + (int)Math.Round((_centerDipY + dy) * scale);
        NativeMethods.SetCursorPos(px, py);
        UpdatePointer(px, py);
        DebugLog.Write($"调试定点：偏移=({dx},{dy}) 屏幕=({px},{py}) 选中={_surface.SelectedIndex}");
    }

    /// <summary>绘制圆心（DIP，相对窗口左上角）。</summary>
    private double _centerDipX;
    private double _centerDipY;

    /// <summary>开发期：诊断绘制半径。</summary>
    public double DebugPanelRadius => _surface.DrawRadius;

    /// <summary>开发期：段 0 形状。</summary>
    public SegmentShape DebugShape0 => SegmentShape.Create(0, 0, 0, 0, 0);

    /// <summary>开发期：段 0 圆角半径（由绘制器实际使用的多边形实测最小曲率半径）。</summary>
    public double DebugFirstFilletRadius
    {
        get
        {
            var poly = _surface.DebugShape0Polygon();
            int n = poly.Length;
            if (n < 3) return 0;
            double minCurv = double.MaxValue;
            for (int i = 0; i < n; i++)
            {
                var p1 = poly[(i - 1 + n) % n]; var p2 = poly[i]; var p3 = poly[(i + 1) % n];
                double ax = p1.X, ay = p1.Y, bx = p2.X, by = p2.Y, cx = p3.X, cy = p3.Y;
                double d = 2 * (ax * (by - cy) + bx * (cy - ay) + cx * (ay - by));
                if (Math.Abs(d) < 1e-12) continue;
                double ux = ((ax * ax + ay * ay) * (by - cy) + (bx * bx + by * by) * (cy - ay)
                           + (cx * cx + cy * cy) * (ay - by)) / d;
                double uy = ((ax * ax + ay * ay) * (cx - bx) + (bx * bx + by * by) * (ax - cx)
                           + (cx * cx + cy * cy) * (bx - ax)) / d;
                double cr = Math.Sqrt((ux - bx) * (ux - bx) + (uy - by) * (uy - by));
                if (cr < minCurv) minCurv = cr;
            }
            return minCurv == double.MaxValue ? 0 : minCurv;
        }
    }

    /// <summary>开发期：段 0 轮廓点数。</summary>
    public int DebugShape0PointCount => _surface.DebugShape0Polygon().Length;
}
