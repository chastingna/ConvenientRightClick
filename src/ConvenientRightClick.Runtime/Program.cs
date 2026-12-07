using System.Runtime.InteropServices;
using System.Windows;
using Application = System.Windows.Application;

namespace ConvenientRightClick.Runtime;

/// <summary>程序入口：单实例保障、开发期看门狗、生命周期接线。</summary>
public static class Program
{
    private const string MutexName = @"Global\ConvenientRightClick.Runtime.SingleInstance";

    /// <summary>看门狗时限（秒），**0 表示关闭**，这是默认值。
    ///
    /// ── 为什么默认必须是 0（2026-09-22 事故）────────────────────────────────
    /// 这里曾经默认 90，于是**运行时每次启动都会在 90 秒后无条件自杀**：
    /// 用户看到的现象就是"轮盘用着用着就退出了，疑似崩溃"。
    /// 它本来是开发期的保险（防止调试时留下劫持输入的孤儿进程），
    /// 却把"开发期保险"做成了出货默认值 —— 一个必然发生的定时退出，
    /// 比它想防的孤儿进程严重得多。
    ///
    /// 现在只有显式传 <c>--watchdog &lt;秒&gt;</c> 才会启用，出货运行时不设看门狗。</summary>
    private static int _watchdogSeconds;

    /// <summary>开发期自动唤出轮盘的物理坐标（--debug-reveal x y），null 表示不启用。</summary>
    private static int? _debugRevealX;
    private static int? _debugRevealY;

    /// <summary>开发期逐帧抓图（--debug-flash-probe &lt;目录&gt;），用于定位唤出瞬间的闪烁帧。</summary>
    private static string? _debugFlashProbeDir;

    /// <summary>开发期是否模拟真实手势（--debug-gesture）。</summary>
    private static bool _debugGesture;

    [DllImport("kernel32.dll")]
    private static extern void ExitProcess(uint exitCode);

    /// <summary>程序主入口。</summary>
    [STAThread]
    public static int Main(string[] args)                                       // 程序主入口 //
    {
        if (Array.IndexOf(args, "--no-watchdog") >= 0) _watchdogSeconds = 0;
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (args[i] == "--watchdog" && int.TryParse(args[i + 1], out int sec)) _watchdogSeconds = sec;
        }

        if (Array.IndexOf(args, "--debug-log") >= 0)
        {
            DebugLog.Enable(System.IO.Path.Combine(AppContext.BaseDirectory, "runtime-debug.log"));
        }

        // 开发期：--debug-input-trace 记录真实手势的输入事件流（与模拟手势对比用）。
        if (Array.IndexOf(args, "--debug-input-trace") >= 0)
        {
            InputTraceLog.Enable(System.IO.Path.Combine(AppContext.BaseDirectory, "input-trace.log"));
            RuntimeController.InputTrace = true;
        }

        if (Array.IndexOf(args, "--bypass-scope") >= 0)
        {
            DebugLog.EnableScopeBypass();
        }
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (args[i] == "--force-material" && int.TryParse(args[i + 1], out int mat))
            {
                RuntimeController.MaterialOverride = Math.Clamp(mat, 0, 2);
            }
        }

        // 开发期：--debug-reveal <x> <y> 在启动后自动唤出一次轮盘（见 app.Startup）。
        for (int i = 0; i < args.Length - 2; i++)
        {
            if (args[i] == "--debug-reveal"
                && int.TryParse(args[i + 1], out int drx)
                && int.TryParse(args[i + 2], out int dry))
            {
                _debugRevealX = drx;
                _debugRevealY = dry;
            }
        }

        // 开发期：--debug-gesture <x> <y> 模拟一次真实右键拖动（按下→按住移动→越阈值→唤出）。
        for (int i = 0; i < args.Length - 2; i++)
        {
            if (args[i] == "--debug-gesture"
                && int.TryParse(args[i + 1], out int gx)
                && int.TryParse(args[i + 2], out int gy))
            {
                _debugRevealX = gx;
                _debugRevealY = gy;
                _debugGesture = true;
            }
        }

        // 开发期：--debug-flash-probe <目录> 逐帧抓屏幕，定位唤出瞬间的闪烁。
        // 支持 --debug-flash-probe=<目录>（等号形式）与 --debug-flash-probe <目录> 两种写法。
        for (int i = 0; i < args.Length; i++)
        {
            const string key = "--debug-flash-probe=";
            if (args[i].StartsWith(key, StringComparison.Ordinal))
            {
                _debugFlashProbeDir = args[i].Substring(key.Length).Trim('"');
            }
            else if (args[i] == "--debug-flash-probe" && i + 1 < args.Length)
            {
                _debugFlashProbeDir = args[i + 1];
            }
        }

        // 开发期：--debug-park-probe 让录屏线程常驻并跟随鼠标，
        // 只记录「唤出时刻」附近的帧 —— 用于录下真实手势的显示过程。
        if (Array.IndexOf(args, "--debug-park-probe") >= 0)
        {
            ConvenientRightClick.Runtime.WheelWindow.ProbeDumpAll = true;
        }

        // 数据目录先定下来：注册表里的 DATA_DIR（未设置时用 %APPDATA%\ConvenientRightClick）。
        // 运行时**只读不写、永不提权** —— 写注册表是设置程序的事。
        ConvenientRightClick.Core.DataLocation.Initialize();

        // 后台预热 Shell COM：首次激活约 130–190 ms（实测），
        // 不预热的话这笔开销会砸在第一次「新建文件夹 / 新建文件」上。
        ConvenientRightClick.Core.ExplorerFolder.WarmUp();

        // 程序文件夹被改名/搬走之后，注册表里的开机自启项会指向已不存在的旧路径，
        // 开机启动静默失败、而界面上的开关仍显示"已开启"。这里顺手修好它。
        if (ConvenientRightClick.Core.AutoStart.RepairIfBroken(out string repairNote))
        {
            ConvenientRightClick.Runtime.DebugLog.Write(repairNote);
        }

        using var mutex = new Mutex(true, MutexName, out bool createdNew);
        if (!createdNew)
        {
            // 已有实例在运行，直接退出，避免两个钩子互相抢占。
            ExitLog.Register();
            ExitLog.NoteStart(string.Join(' ', args));
            ExitLog.Note("已有一个实例在运行，本次不再启动（单实例互斥）");
            return 0;
        }

        if (_watchdogSeconds > 0) StartWatchdog(_watchdogSeconds);

        // 退出记录：自然退出与异常退出都留原因。用户报「疑似崩溃」时最怕没有证据 ——
        // 事件日志只记真正的崩溃，干净退出的进程一条都不留，只能靠猜。
        ExitLog.Register();
        ExitLog.NoteStart(string.Join(' ', args));

        var app = new Application
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown,
        };
        app.DispatcherUnhandledException += (_, e) =>
        {
            ExitLog.NoteFatal("UI 线程未处理异常", e.Exception);
            // 一次绘制/一次动作出错不该把整个运行时带走：记下来并让出这一帧。
            e.Handled = true;
        };

        RuntimeController? controller = null;
        app.Startup += (_, _) =>
        {
            controller = new RuntimeController(app);
            controller.Start();

            // 开发期：--debug-reveal <x> <y> 在启动后自动唤出轮盘一次。
            // 用途是验证「首帧位置/尺寸是否正确」「淡入是否按 FadeInMs 生效」——
            // 这两件事无法用合成右键验证：GestureStateMachine 会主动忽略注入事件
            // （OnRightDown 对 injected 直接 return false），这是防死循环的刻意设计。
            if (_debugRevealX.HasValue && _debugRevealY.HasValue)
            {
                int rx = _debugRevealX.Value, ry = _debugRevealY.Value;
                RuntimeController.DebugFlashProbeDir = _debugFlashProbeDir;
                RuntimeController.DebugRevealRepeat = Array.IndexOf(args, "--debug-reveal-repeat") >= 0;
                RuntimeController.DebugGesture = _debugGesture;
                RuntimeController.DebugGestureDefer = Array.IndexOf(args, "--debug-gesture-defer") >= 0;
                app.Dispatcher.BeginInvoke(new Action(() =>
                {
                    // --debug-gesture 走「按下→按住移动→越阈值→唤出」的真实路径；
                    // 否则只做一次直接唤出。
                    if (RuntimeController.DebugGesture) controller?.DebugGestureRun(rx, ry);
                    else controller?.DebugReveal(rx, ry);
                }), System.Windows.Threading.DispatcherPriority.Loaded);

                // 开发期：--debug-point <dx> <dy> 唤出后把指针移到「圆心 + 偏移」，
                // 用于验证选中高亮与向外扩大（不依赖真实鼠标移到扇区上）。
                for (int i = 0; i < args.Length - 2; i++)
                {
                    if (args[i] == "--debug-point"
                        && int.TryParse(args[i + 1], out int pdx)
                        && int.TryParse(args[i + 2], out int pdy))
                    {
                        var ptTimer = new System.Windows.Threading.DispatcherTimer(
                            System.Windows.Threading.DispatcherPriority.Normal, app.Dispatcher)
                        {
                            Interval = TimeSpan.FromMilliseconds(900),
                        };
                        ptTimer.Tick += (_, _) =>
                        {
                            ptTimer.Stop();
                            controller?.DebugPointAt(pdx, pdy);
                        };
                        ptTimer.Start();
                    }
                }
            }

            // 开发期：--debug-flash-probe <目录> 且**不带** --debug-gesture/--debug-reveal 时，
            // 立即启动连续抓图，由用户自己做手势 —— 这样录到的就是真实的显示过程。
            if (_debugFlashProbeDir != null && !_debugGesture && !_debugRevealX.HasValue)
            {
                RuntimeController.DebugFlashProbeDir = _debugFlashProbeDir;
                ConvenientRightClick.Runtime.WheelWindow.ProbeDumpAll = Array.IndexOf(args, "--debug-probe-all") >= 0;
                controller?.EnableContinuousProbe(true);
            }
        };
        app.Exit += (_, _) =>
        {
            controller?.Dispose();
        };

        return app.Run();
    }

    /// <summary>启动独立看门狗线程：到点无条件终止进程，杜绝残留钩子。
    ///
    /// **只在使用方显式传 `--watchdog &lt;秒&gt;` 时才会启动**（默认关闭）。
    /// 这里必须先写退出记录再 ExitProcess：`ExitProcess` 会直接结束进程，
    /// `ProcessExit` 那类兜底钩子根本不会跑，不先记就成了"没有任何原因的一次退出"。</summary>
    private static void StartWatchdog(int seconds)                              // 启动独立看门狗线程 //
    {
        // 关键教训：自动退出逻辑绝不能挂在消息循环或定时器上，
        // 一旦消息循环没跑到就永远不触发，会留下劫持输入的孤儿进程。
        var thread = new Thread(() =>
        {
            Thread.Sleep(seconds * 1000);
            ExitLog.Note($"看门狗到点（{seconds} 秒），强制结束进程");
            ExitProcess(0);
        })
        {
            IsBackground = true,
            Name = "ConvenientRightClick.Watchdog",
        };
        thread.Start();
    }
}
