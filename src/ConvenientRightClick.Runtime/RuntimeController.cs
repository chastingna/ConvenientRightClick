using System.Windows;
using System.Windows.Threading;
using ConvenientRightClick.Contracts;
using ConvenientRightClick.Core;
using Application = System.Windows.Application;

namespace ConvenientRightClick.Runtime;

/// <summary>运行时总控：把钩子、手势判定、轮盘窗口、托盘与 IPC 串起来。</summary>
internal sealed class RuntimeController : IDisposable
{
    private readonly Application _app;
    private readonly WheelWindow _wheel = new();
    private readonly MouseHook _hook = new();
    private readonly TrayIcon _tray = new();
    private readonly IpcServer _ipc = new();
    private readonly DispatcherTimer _timer;

    private WheelConfig _config;
    private long _configStamp;
    private bool _paused;
    private bool _disposed;
    private bool _wheelVisible;

    /// <summary>配置时间戳的检查周期（tick 数）。50 ms 一个 tick，40 个约 2 秒。</summary>
    private const int StampCheckTicks = 40;
    private int _ticksSinceStampCheck;

    /// <summary>开发期材质覆盖，-1 表示跟随配置。</summary>
    public static int MaterialOverride { get; set; } = -1;

    /// <summary>构造总控并完成全部接线，构造完成后即可 Start。</summary>
    public RuntimeController(Application app)                                   // 构造运行时总控 //
    {
        _app = app;
        _config = ConfigStore.Load();
        _configStamp = ConfigStore.GetStamp();
        _config.Style.Normalize();
        if (MaterialOverride >= 0) _wheel.MaterialOverride = MaterialOverride;
        _wheel.ApplyConfig(_config);

        ApplyTriggerRadius();
        _hook.SuppressMoveWhileHeld = _config.SuppressMoveWhileHeld;
        _hook.OnTakeOver = OnTakeOver;
        _hook.OnMoveHeld = OnMoveHeld;
        _hook.OnRelease = OnRelease;

        _tray.TogglePauseRequested += () => SetPaused(!_paused);
        _tray.OpenSettingsRequested += OpenSettings;
        _tray.ReloadRequested += () => ReloadConfig(true);
        _tray.ExitRequested += () =>
        {
            ExitLog.Note("托盘菜单：退出");
            _app.Dispatcher.Invoke(() => _app.Shutdown());
        };

        _ipc.ReloadRequested += () => _app.Dispatcher.Invoke(() => ReloadConfig(false));
        _ipc.PausedRequested += p => _app.Dispatcher.Invoke(() => SetPaused(p));
        _ipc.StatusProvider = BuildStatus;

        // 兜底定时器：手停下不动时也能保证高亮与配置变更被及时处理。
        _timer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMilliseconds(50),
        };
        _timer.Tick += OnFallbackTick;
    }

    /// <summary>当前是否处于暂停状态。</summary>
    public bool IsPaused => _paused;

    /// <summary>钩子是否安装成功。</summary>
    public bool HookInstalled => _hook.IsInstalled;

    /// <summary>开发期逐帧抓图目录（--debug-flash-probe），null 表示关闭。</summary>
    public static string? DebugFlashProbeDir { get; set; }

    public void EnableContinuousProbe(bool on)                                  // 启用连续抓图 //
    {
        _wheel.FlashProbeDir = DebugFlashProbeDir ?? "";
        _wheel.EnableContinuousProbe(on);
    }

    /// <summary>开发期：唤出后把指针设到「圆心 + 偏移」，用于验证选中高亮与向外扩大。</summary>
    public void DebugPointAt(int dx, int dy)                                    // 开发期设定指针位置 //
        => _wheel.DebugPointAt(dx, dy);

    /// <summary>开发期诊断：在指定物理坐标直接唤出轮盘，并采样记录淡入进度曲线。
    /// 仅由 --debug-reveal 触发。存在的理由：合成右键会被 GestureStateMachine 主动忽略
    /// （防死循环的刻意设计），因此「首帧定位」与「淡入时长」无法用注入输入自动验证。</summary>
    public void DebugReveal(int x, int y)                                       // 开发期直接唤出轮盘 //
    {
        // 抓图时每帧写盘开销很大，只做一次「收起→唤出」，避免多次抓图线程同时写同一目录
        // 造成文件名交叉（那样分析亮度会看到假的「回落」）。
        // 需要测重复唤出时用 --debug-reveal-repeat。
        WheelWindow.FlashProbeEnabled = DebugFlashProbeDir != null;
        _wheel.FlashProbeDir = DebugFlashProbeDir ?? "";

        if (!DebugRevealRepeat) { DebugRevealOnce(x, y); return; }

        DebugRevealOnce(x, y);
        var seq = new System.Windows.Threading.DispatcherTimer(
            System.Windows.Threading.DispatcherPriority.Normal, _wheel.Dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(800),
        };
        int step = 0;
        seq.Tick += (_, _) =>
        {
            step++;
            if (step > 4) { seq.Stop(); DebugLog.Write("多次唤出测试结束"); return; }
            if (step % 2 == 1)
            {
                DebugLog.Write($"--- 第 {step / 2 + 1} 次唤出前的收起 ---");
                HideWheel();
            }
            else
            {
                DebugLog.Write($"--- 第 {step / 2 + 1} 次唤出 ---");
                DebugRevealOnce(x, y);
            }
        };
        seq.Start();
    }

    /// <summary>开发期：是否做多次唤出测试（--debug-reveal-repeat）。</summary>
    public static bool DebugRevealRepeat { get; set; }

    /// <summary>开发期：模拟真实手势（--debug-gesture x y）。</summary>
    public static bool DebugGesture { get; set; }

    /// <summary>开发期诊断：模拟一次真实右键拖动，走**与钩子完全相同的代码路径**。
    ///
    /// 为什么需要它：此前用 DebugReveal 直接调 WheelWindow.Reveal，绕过了
    /// 「按下 → 按住移动 → 越过阈值 → 在**按住状态下**唤出」这一整段。
    /// 少了这段就测不出用户报的闪烁 —— 而歧义恰恰出在这里：
    /// 唤出发生在右键保持按下、且鼠标仍在移动的中途。
    /// 这里把 MouseHook 的按下状态与 RuntimeController 的回调按真实顺序串起来，
    /// 用真实的步进移动（而不是一步跳到终点）复现拖动过程。</summary>
    public void DebugGestureRun(int downX, int downY)                           // 模拟真实右键拖动 //
    {
        WheelWindow.FlashProbeEnabled = DebugFlashProbeDir != null;
        _wheel.FlashProbeDir = DebugFlashProbeDir ?? "";

        // 起点
        NativeMethods.SetCursorPos(downX, downY);
        DebugLog.Write($"=== 模拟手势开始 按下点=({downX},{downY}) 阈值={_hook.ThresholdSquared:F0}(²) ===");

        // 抓图在模拟手势里由 --debug-flash-probe 在外面启动；这里只触发一次落盘窗口，
        // 保证录到「唤出前后」的关键帧。
        _wheel.MarkProbeDump();

        // ① 右键按下：与钩子收到 WM_RBUTTONDOWN 后走的一样
        _hook.MarkHeld(downX, downY);
        // 事件流起点：必须与真实路径一样从「按下」开始计时，否则对比没有意义。
        _traceGestureStart = Environment.TickCount64;
        TraceEvent("模拟按下", downX, downY, "模拟手势");

        // ② 按住移动：用小步进逼近并越过阈值，复现真实拖动
        //    阈值半径 = TriggerRadius（配置 12），实际位移换算到物理像素要乘缩放。
        double scale = 1;
        try { scale = System.Windows.Media.VisualTreeHelper.GetDpi(_wheel).PixelsPerDip; } catch (Exception) { }
        if (scale <= 0) scale = 1;
        int steps = 40;
        double targetPx = _config.TriggerRadius * scale * 2.2;   // 明确越过阈值

        var moveTimer = new System.Windows.Threading.DispatcherTimer(
            System.Windows.Threading.DispatcherPriority.Normal, _wheel.Dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(12),   // 约 80Hz，接近真实鼠标移动频率
        };
        int i = 0;
        moveTimer.Tick += (_, _) =>
        {
            i++;
            if (i > steps) { moveTimer.Stop(); DebugLog.Write("=== 模拟手势移动结束 ==="); return; }

            double t = (double)i / steps;
            int x = downX + (int)Math.Round(targetPx * t);
            int y = downY + (int)Math.Round(targetPx * t * 0.5);
            NativeMethods.SetCursorPos(x, y);

            // 与钩子回调完全一致的调用序列
            bool active = _hook.HeldExceedsTrigger(x, y);
            OnMoveHeld(x, y, active);
        };
        moveTimer.Start();
    }

    /// <summary>唤出轮盘一次并输出诊断。</summary>
    private void DebugRevealOnce(int x, int y)                                  // 唤出轮盘一次 //
    {
        _wheel.Reveal(x, y);
        _wheelVisible = true;

        // 诊断：把「运行时实际用的圆角设置」与「轮廓点数」一起打出来。
        // 只看配置文件不够 —— 必须确认运行时真的拿到了这个值，
        // 并且轮廓里真的包含了圆角弧（点数会明显多于纯尖角轮廓）。
        var corners = AnnularLayout.ResolveCorners(_config, 0);
        var shape = _wheel.DebugShape0;
        double filletR = _wheel.DebugFirstFilletRadius;
        DebugLog.Write($"调试唤出：坐标=({x},{y}) Visible={_wheel.IsVisible} " +
                       $"Left={_wheel.Left:F0} Top={_wheel.Top:F0} W={_wheel.Width:F0} H={_wheel.Height:F0} " +
                       $"ActualW={_wheel.ActualWidth:F0} PanelR={_wheel.DebugPanelRadius:F1}");
        DebugLog.Write($"  圆角(运行时)：All={_config.Style.DefaultCorners.All.Value:F3}/{_config.Style.DefaultCorners.All.Unit} " +
                       $"段0内起={corners.InnerStart.Value:F3}/{corners.InnerStart.Unit} " +
                       $"HasAny={_config.Style.DefaultCorners.HasAny}");
        DebugLog.Write($"  轮廓(段0)：内={shape.InnerRadius:F2} 外={shape.OuterRadius:F2} " +
                       $"起始={shape.StartAngle:F2} 扫角={shape.SweepAngle:F2} " +
                       $"首段圆角半径={filletR:F3} 点数={_wheel.DebugShape0PointCount}");

        // 按 8ms 采样淡入进度，记录到达 1.0 所需的毫秒数，用于核对 FadeInMs 是否生效。
        long start = Environment.TickCount64;
        var probe = new System.Windows.Threading.DispatcherTimer(
            System.Windows.Threading.DispatcherPriority.Send,
            _wheel.Dispatcher)
        {
            Interval = TimeSpan.FromMilliseconds(8),
        };
        probe.Tick += (_, _) =>
        {
            long dt = Environment.TickCount64 - start;
            double p = _wheel.DebugRevealProgress;
            DebugLog.Write($"淡入采样 t={dt}ms 进度={p:F3}");
            if (p >= 1 || dt > 500)
            {
                probe.Stop();
                DebugLog.Write($"淡入结束：用时={dt}ms 配置FadeInMs={_config.Style.FadeInMs}");
            }
        };
        probe.Start();
    }

    /// <summary>启动接管：安装钩子、启动管道与定时器、建立托盘。</summary>
    public void Start()                                                         // 启动运行时接管 //
    {
        bool installed = _hook.Install();
        _hook.Enabled = true;
        // 启动时提前建好轮盘窗口句柄（不显示）：这样首次唤出前就能完成定位与穿透设置，
        // 避免「先以默认位置显形一帧再跳到按下点」的闪烁。
        _wheel.PrepareHidden();
        _ipc.Start();
        _timer.Start();
        _tray.Update(false, MaterialText());
        DebugLog.Write($"启动：钩子安装={installed} 阈值²={_hook.ThresholdSquared:F0} " +
                       $"桌面={_config.ScopeDesktop} 资源管理器={_config.ScopeExplorer} " +
                       $"{MaterialText()}");

        if (!installed)
        {
            _tray.ShowBalloon("轮盘启动异常", "鼠标钩子安装失败，轮盘不可用。");
        }
    }

    /// <summary>暂停或恢复接管，暂停时立即复位手势并隐藏轮盘。</summary>
    public void SetPaused(bool paused)                                          // 暂停或恢复接管 //
    {
        _paused = paused;
        _hook.Enabled = !paused;
        if (paused)
        {
            _hook.ClearHeld();
            HideWheel();
        }
        _tray.Update(paused, MaterialText());
    }

    /// <summary>从磁盘重新读取配置，可选是否给出气泡反馈。</summary>
    public void ReloadConfig(bool notify)                                       // 重新读取配置 //
    {
        try
        {
            var fresh = ConfigStore.Load();
            fresh.Style.Normalize();
            _config = fresh;
            _configStamp = ConfigStore.GetStamp();
            ApplyTriggerRadius();
            _hook.SuppressMoveWhileHeld = _config.SuppressMoveWhileHeld;

            _wheel.ApplyConfig(_config);

            if (_wheelVisible)
            {
                // 几何变化后立即重算高亮，避免旧分区残留。
                _wheel.UpdatePointer(CurrentCursorX(), CurrentCursorY());
            }

            _tray.Update(_paused, MaterialText());
            if (notify) _tray.ShowBalloon("配置已重载", MaterialText());
        }
        catch (Exception ex)
        {
            if (notify) _tray.ShowBalloon("配置重载失败", ex.Message);
        }
    }

    /// <summary>打开设置程序，已在运行则通过管道通知其前置。</summary>
    public void OpenSettings()                                                  // 打开设置界面 //
    {
        try
        {
            string path = ActionExecutor.SettingsExecutablePath();
            ActionExecutor.Launch(path, string.Empty);
        }
        catch (Exception ex)
        {
            _tray.ShowBalloon("无法打开设置", ex.Message);
        }
    }

    /// <summary>开发期：输入事件流采样。记录真实手势的每一次按下/移动/松开及其相对时刻，
    /// 用于与模拟手势逐事件对比 —— 闪烁只出现在真实输入下，差异必然在这条事件流里。
    /// 开启方式：--debug-input-trace。日志写入 input-trace.log，不混进 runtime-debug.log。</summary>
    public static bool InputTrace { get; set; }

    /// <summary>事件流采样：当前手势的事件计数与起点时刻。</summary>
    private int _traceSeq;
    private long _traceGestureStart;
    private int _tracePreThreshold;
    private int _traceAfterReveal;
    private bool _traceRevealLogged;

    /// <summary>记录一个输入事件到事件流日志。</summary>
    private void TraceEvent(string kind, int x, int y, string extra)            // 记录输入事件 //
    {
        if (!InputTrace) return;
        long now = Environment.TickCount64;
        long rel = _traceGestureStart == 0 ? 0 : now - _traceGestureStart;
        InputTraceLog.Write($"{_traceSeq++,5}  t={rel,5}ms  {kind,-10} ({x},{y})  {extra}");
    }

    /// <summary>开始一次手势的事件流记录。</summary>
    private void TraceGestureBegin(int x, int y)                                // 开始事件流记录 //
    {
        if (!InputTrace) return;
        _traceSeq = 0;
        _tracePreThreshold = 0;
        _traceAfterReveal = 0;
        _traceRevealLogged = false;
        _traceGestureStart = Environment.TickCount64;
        InputTraceLog.Write($"===== 手势开始 ({x},{y}) 阈值半径={Math.Sqrt(_hook.ThresholdSquared):F1} " +
                            $"缩放={GetScaleForTrace():F2} =====");
    }

    /// <summary>结束一次手势的事件流记录并输出统计。</summary>
    private void TraceGestureEnd(int x, int y)                                  // 结束事件流记录 //
    {
        if (!InputTrace) return;
        InputTraceLog.Write($"===== 手势结束 ({x},{y}) 共 {_traceSeq} 个事件，" +
                            $"越阈值前 {_tracePreThreshold} 个，唤出后 {_traceAfterReveal} 个，" +
                            $"总时长 {Environment.TickCount64 - _traceGestureStart}ms =====");
        _traceGestureStart = 0;
    }

    /// <summary>取当前 DPI 缩放（仅诊断用，失败返回 1）。</summary>
    private double GetScaleForTrace()                                           // 取缩放比 //
    {
        try
        {
            double s = System.Windows.Media.VisualTreeHelper.GetDpi(_wheel).PixelsPerDip;
            return s > 0 ? s : 1;
        }
        catch (Exception) { return 1; }
    }

    /// <summary>右键按下：判定作用域，决定是否接管本次手势。</summary>
    private bool OnTakeOver(int x, int y)                                       // 处理右键按下 //
    {
        TraceGestureBegin(x, y);
        if (_paused)
        {
            TraceEvent("按下", x, y, "已暂停->放行");
            DebugLog.Write($"按下 ({x},{y}) -> 已暂停，放行");
            return false;
        }
        bool inScope = DebugLog.BypassScope
                       || ScopeDetector.IsInScope(x, y, _config.ScopeDesktop, _config.ScopeExplorer);
        TraceEvent("按下", x, y, $"作用域内={inScope} {(inScope ? "接管" : "放行")}");
        DebugLog.Write($"按下 ({x},{y}) -> 作用域内={inScope}，{(inScope ? "接管" : "放行")}");
        return inScope;
    }

    /// <summary>按住右键移动：越过阈值后由钩子回调驱动，这里只负责唤出与更新高亮。</summary>
    private void OnMoveHeld(int x, int y, bool active)                          // 处理按住期间的移动 //
    {
        // 诊断：记录回调入口，用来判断是「没回调」还是「回调里没更新」。
        if (DebugLog.Enabled)
        {
            _moveHeldCount++;
            if (_moveHeldCount % 3 == 1)
            {
                DebugLog.Write($"移动回调 第{_moveHeldCount}次 ({x},{y}) active={active} " +
                               $"轮盘可见={_wheelVisible} 当前选中={_wheel.SelectedIndex}");
            }
        }

        // 事件流采样：每一次移动都记，不做抽样 —— 闪烁的成因往往就在被抽样掉的那些事件里。
        if (InputTrace)
        {
            if (!active) _tracePreThreshold++;
            else if (_traceRevealLogged) _traceAfterReveal++;
            TraceEvent("移动", x, y, $"active={active} 可见={_wheelVisible} 待唤出={_revealPending}");
        }

        if (!active)
        {
            // 尚未越过阈值，不做任何显示，保持与原生右键拖动手感一致。
            return;
        }

        // _revealPending 防止在投递出去、尚未执行期间被重复投递。
        if (!_wheelVisible && !_revealPending)
        {
            // 开发期：--debug-gesture-defer 把唤出推迟到**下一次真实的钩子移动回调**里执行，
            // 用来复现「在低层鼠标钩子回调中调用 Show()」这一真实上下文。
            // 从 DispatcherTimer 里调 Reveal 是测不出闪烁的 —— 上下文不同。
            if (DebugGestureDefer)
            {
                if (!_deferredRevealDone)
                {
                    _deferredRevealDone = true;
                    DebugLog.Write($"越过阈值 ({x},{y}) -> 标记：下一次移动回调内唤出");
                    return;   // 本次先不唤出
                }
                // 注意：这里**不要** return，让本次继续走下面的 UpdatePointer
            }
            else
            {
                DebugLog.Write($"越过阈值 ({x},{y}) -> 唤出轮盘");
            }

            // 圆心锁定为「按下点」，与用户预期一致：轮盘在原位置弹出，不跟着光标跑。
            long tReveal = Environment.TickCount64;
            _traceRevealLogged = true;
            TraceEvent("唤出投递", x, y, $"按下点=({_hook.DownX},{_hook.DownY})");
            DebugLog.Write($"  >>> 唤出开始（后随本次移动回调） ({x},{y})");

            // 关键：唤出**不在钩子回调内同步执行**，而是投递到 Dispatcher 上稍后执行。
            // 原因：低层鼠标钩子要求回调极快返回，而在钩子内同步 Show() 会让回调阻塞约 100ms
            // （窗口创建+布局+首帧合成），这段时间钩子无法处理任何鼠标消息。
            // 投递出去后，显示动作发生在钩子之外、消息循环的下一次迭代里。
            int dx = _hook.DownX, dy = _hook.DownY;
            _revealPending = true;
            _wheel.Dispatcher.BeginInvoke(new Action(() =>
            {
                // 投递到执行之间，手势可能已经结束了（快速「按下 → 拖过阈值 → 松手」）。
                // 此时若照样 Reveal，轮盘会在松手之后弹出来并且再也收不回去 ——
                // 钩子已经 _held=false，没有移动回调来更新它。实测到过「轮盘挂在屏幕上不走」。
                if (!_hook.IsHeld)
                {
                    _revealPending = false;
                    TraceEvent("唤出取消", dx, dy, "投递期间手势已结束");
                    return;
                }

                long tNow = Environment.TickCount64;
                TraceEvent("唤出执行", dx, dy,
                    $"投递到执行延迟={tNow - tReveal}ms 距按下={tNow - _traceGestureStart}ms");
                DebugLog.Write($"  >>> 实际唤出（Dispatcher 内） ({dx},{dy})");
                _wheel.Reveal(dx, dy);
                _wheelVisible = true;
                _revealPending = false;
                long tDone = Environment.TickCount64;
                TraceEvent("唤出完成", dx, dy, $"Reveal 耗时={tDone - tNow}ms");
                DebugLog.Write($"  <<< 唤出结束 Visible={_wheel.IsVisible} Left={_wheel.Left:F0} Top={_wheel.Top:F0} " +
                               $"W={_wheel.Width:F0} H={_wheel.Height:F0}");
            }), System.Windows.Threading.DispatcherPriority.Normal);
        }
        _wheel.UpdatePointer(x, y);
    }

    /// <summary>开发期：把首次唤出推迟到钩子移动回调内执行（--debug-gesture-defer）。</summary>
    public static bool DebugGestureDefer { get; set; }

    /// <summary>开发期：推迟唤出是否已执行。</summary>
    private bool _deferredRevealDone;

    /// <summary>唤出是否已投递、等待 Dispatcher 执行（防止重复投递）。</summary>
    private bool _revealPending;

    private int _moveHeldCount;


    /// <summary>右键松开：轮盘手势执行动作，普通单击补发合成点击。</summary>
    private void OnRelease(int x, int y)                                        // 处理右键松开 //
    {
        bool wasWheel = _wheelVisible;
        int selected = _wheel.SelectedIndex;
        ActionConfig? action = _wheel.GetSelectedAction();
        TraceEvent("松开", x, y, $"轮盘手势={wasWheel} 选中={selected}");
        DebugLog.Write($"松开 ({x},{y}) -> 轮盘手势={wasWheel} 选中扇区={selected} " +
                       $"动作={action?.Kind.ToString() ?? "无"}");

        HideWheel();
        TraceGestureEnd(x, y);

        if (wasWheel)
        {
            if (selected >= 0 && action != null)
            {
                // 「关闭轮盘」由运行时自己处理：走正常退出（摘钩子 + 撤托盘），
                // 而不是让 Core 把进程杀掉 —— 那样托盘图标会一直残留到鼠标划过才消失。
                if (action.Kind == ActionKind.CloseRuntime)
                {
                    DebugLog.Write("收到「关闭轮盘」动作 -> 正常退出");
                    ExitLog.Note("扇区动作：关闭轮盘");
                    _app.Dispatcher.BeginInvoke(new Action(() => _app.Shutdown()));
                    return;
                }

                var context = new ActionContext
                {
                    ScreenX = x,
                    ScreenY = y,
                    // 只抓一个窗口句柄（微秒级）。目录解析留到下面那个后台任务里按需做 ——
                    // 首次激活 Shell COM 要 130–190 ms，压在这里就是可见卡顿。
                    TargetWindow = ScopeDetector.RootWindow(x, y),
                };
                // 动作执行可能启动进程，放到线程池以免阻塞钩子链路。
                var captured = action;
                var capturedContext = context;
                Task.Run(() =>
                {
                    var result = ActionExecutor.Execute(captured, capturedContext);
                    DebugLog.Write($"动作执行结果 成功={result.Success} 说明={result.Message}");
                    if (!result.Success && !string.IsNullOrWhiteSpace(result.Message))
                    {
                        _app.Dispatcher.BeginInvoke(new Action(() =>
                            _tray.ShowBalloon("动作执行失败", result.Message)));
                    }
                });
            }
            return;
        }

        // 未越过阈值：补发一次合成右键点击，在松开点弹出原生菜单。
        DebugLog.Write("未越阈值 -> 补发合成右键点击");
        _hook.SendSyntheticRightClick(x, y);
    }

    /// <summary>兜底定时器：处理配置被外部改动、钩子意外掉线，以及移动消息缺失的情况。</summary>
    /// <summary>兜底轮询：重新装钩子、接管按住期间的手势、以及**低频**检查配置是否被外部改动。</summary>
    private void OnFallbackTick(object? sender, EventArgs e)                    // 兜底检查配置与钩子 //
    {
        // 配置只在每 40 个 tick（约 2 秒）时检查一次，而不是每个 tick 都查。
        //
        // 依据：设置程序保存后会通过 IPC 主动通知（IpcClient.NotifyReload ->
        // ReloadConfig），热重载的**主路径是推送**，这个轮询只是"有人绕过设置程序
        // 直接改了 config.json"的兜底。实测 GetStamp 单次 28 µs，原实现 20 次/秒
        // 占掉运行时空闲 CPU 的 27%（31.2 ms/15 s 里约 8.5 ms）。
        // 改成 2 秒一次后，外部改动的感知延迟最多 2 秒，而 syscall 从 20/s 降到 0.5/s。
        if (++_ticksSinceStampCheck >= StampCheckTicks)
        {
            _ticksSinceStampCheck = 0;
            long stamp = ConfigStore.GetStamp();
            if (stamp != _configStamp && stamp != 0)
            {
                ReloadConfig(false);
            }
        }

        if (!_paused && !_hook.IsInstalled)
        {
            // 钩子被系统摘除后尝试重新安装，避免功能静默失效。
            _hook.Install();
        }

        PollHeldGesture();
    }

    /// <summary>兜底轮询按住期间的手势：移动消息不可靠时（例如某些输入方式不产生 WM_MOUSEMOVE），
    /// 仅靠移动回调会导致轮盘唤不出来，必须由定时器接管阈值判定与高亮更新。</summary>
    private void PollHeldGesture()                                              // 兜底轮询按住手势 //
    {
        if (_paused || !_hook.IsHeld) return;
        if (!NativeMethods.GetCursorPos(out var pt)) return;

        if (!_wheelVisible)
        {
            if (!_hook.HeldExceedsTrigger(pt.X, pt.Y)) return;
            DebugLog.Write($"兜底轮询越过阈值 ({pt.X},{pt.Y}) -> 唤出轮盘");
            _wheel.Reveal(_hook.DownX, _hook.DownY);
            _wheelVisible = true;
        }

        _wheel.UpdatePointer(pt.X, pt.Y);
    }

    /// <summary>隐藏轮盘并复位计时。
    ///
    /// **不再按 `_wheelVisible` 提前返回**：那个判断制造过一个真实的时序漏洞 ——
    /// 「唤出已投递、尚未执行」的那一瞬间 `_wheelVisible` 还是 false，
    /// 此时松手会让本方法直接返回什么都不做，随后投递的 Reveal 把轮盘显示出来，
    /// 就再也没人收它（钩子已经 _held=false，没有移动回调）。</summary>
    private void HideWheel()                                                    // 隐藏轮盘 //
    {
        _wheel.Dismiss();
        _wheelVisible = false;
    }

    /// <summary>取当前显示缩放（1.0 = 100%）。取不到按 1.0 处理，绝不因此抛异常。
    ///
    /// 三个来源按可信度排列：
    ///   1. **窗口已上屏**：`VisualTreeHelper.GetDpi(_wheel)` 最准（Reveal 之后）；
    ///   2. **否则按光标所在窗口**：`GetDpiForWindow(WindowFromPoint(光标))`；
    ///   3. 都取不到才 1.0。
    ///
    /// 为什么不能直接用 `VisualTreeHelper.GetDpi`：它对**尚未连接 PresentationSource**
    /// 的 Visual 恒返回 1.0 而**不抛异常** —— 实测这台机器主屏是 200%，
    /// 但构造期的这次调用拿到 1.0，于是阈值算成 25² 而不是 50²，修复等于没做。
    /// 也不能用 `GetDpiForSystem()`：它返回的是「系统 DPI」（本机 96），
    /// 在 per-monitor 感知的进程里并不代表实际屏幕缩放。</summary>
    private double DeviceScale()                                                // 取显示缩放 //
    {
        try
        {
            if (_wheel.IsVisible && System.Windows.PresentationSource.FromVisual(_wheel) is not null)
            {
                double scale = System.Windows.Media.VisualTreeHelper.GetDpi(_wheel).PixelsPerDip;
                if (scale > 0.1) return scale;
            }
        }
        catch (Exception)
        {
            // 落到下一种取法。
        }

        try
        {
            if (NativeMethods.GetCursorPos(out NativeMethods.POINT point))
            {
                IntPtr hwnd = NativeMethods.WindowFromPoint(point);
                if (hwnd != IntPtr.Zero)
                {
                    uint dpi = NativeMethods.GetDpiForWindow(hwnd);
                    if (dpi > 0) return dpi / 96.0;
                }
            }
        }
        catch (Exception)
        {
            // 落到默认值。
        }

        return 1.0;
    }

    /// <summary>把配置里的触发半径换算成**屏幕物理像素**再平方，交给钩子。
    ///
    /// `TriggerRadius` 的单位是 DIP（配置与界面滑块都是），而 `WH_MOUSE_LL`
    /// 回调拿到的是屏幕物理像素坐标。直接传 DIP² 去比物理像素² 的话，
    /// 200% 缩放下实际触发行程只有设定值的一半 —— 表现为「高 DPI 机器上右键稍动一下就弹出轮盘」，
    /// 而区分点击与拖动正是这个参数存在的唯一目的。</summary>
    private void ApplyTriggerRadius()                                           // 应用触发阈值 //
    {
        double pixels = _config.TriggerRadius * DeviceScale();
        _hook.ThresholdSquared = pixels * pixels;
    }

    /// <summary>取得当前光标的屏幕横坐标。</summary>
    private static int CurrentCursorX()                                         // 取得光标横坐标 //
        => NativeMethods.GetCursorPos(out var pt) ? pt.X : 0;

    /// <summary>取得当前光标的屏幕纵坐标。</summary>
    private static int CurrentCursorY()                                         // 取得光标纵坐标 //
        => NativeMethods.GetCursorPos(out var pt) ? pt.Y : 0;

    /// <summary>材质说明文本，供托盘与设置界面显示。
    ///
    /// 描述的是**自绘材质**，不是系统背景材质 —— 本窗口是分层窗口，
    /// DWM 系统背景材质在该架构上不可能生效（详见 ScreenBlur 的说明）。</summary>
    private string MaterialText()                                               // 材质说明文本 //
    {
        var s = _config.Style;
        string text = $"背景材质={MaterialName(s.BackdropMaterial)} " +
                      $"功能区材质={MaterialName(s.SegmentMaterial)}";
        bool glass = IsGlass(s.BackdropMaterial) || IsGlass(s.SegmentMaterial);
        return glass ? text + "（自绘毛玻璃）" : text;

        static bool IsGlass(WheelMaterial m) => m is WheelMaterial.Blur or WheelMaterial.Acrylic;
    }

    /// <summary>材质的中文名。</summary>
    private static string MaterialName(WheelMaterial material)                  // 材质中文名 //
        => material switch
        {
            WheelMaterial.Solid => "纯色",
            WheelMaterial.None => "无",
            _ => "毛玻璃",
        };

    /// <summary>构造状态应答，供设置程序查询。</summary>
    private IpcMessage BuildStatus()                                            // 构造状态应答 //
    {
        return new IpcMessage
        {
            Kind = IpcMessageKind.StatusReply,
            HookActive = _hook.IsInstalled && !_paused,
            Material = $"{MaterialName(_config.Style.BackdropMaterial)} / " +
                       $"{MaterialName(_config.Style.SegmentMaterial)}",
            ConfigStamp = _configStamp,
            Paused = _paused,
            Note = MaterialText(),
        };
    }

    /// <summary>释放全部资源，确保钩子一定被卸载。</summary>
    public void Dispose()                                                       // 释放运行时资源 //
    {
        if (_disposed) return;
        _disposed = true;
        try { _timer.Stop(); } catch (Exception) { }
        _hook.Dispose();
        _ipc.Dispose();
        _tray.Dispose();
        try { _wheel.Dismiss(); _wheel.Close(); } catch (Exception) { }
    }
}
