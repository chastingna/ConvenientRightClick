using System.Runtime.InteropServices;

namespace ConvenientRightClick.Runtime;

/// <summary>低层鼠标钩子封装：只做坐标判定与消息吞噬，重活一律回调给主线程。</summary>
internal sealed class MouseHook : IDisposable
{
    /// <summary>标记自身注入输入的暗号，写入 dwExtraInfo 后可在钩子中识别并放行。</summary>
    private static readonly IntPtr InjectMarker = new(0x524D0001);

    private readonly NativeMethods.LowLevelMouseProc _proc;
    private IntPtr _hook = IntPtr.Zero;
    private bool _disposed;
    private bool _held;
    private int _downX;
    private int _downY;

    /// <summary>软标志的有效截止时间戳，超窗自动失效，避免标志卡死导致右键失灵。</summary>
    private long _injectGuardUntil;

    /// <summary>本次注入预期产生的事件条数，用完后立即恢复接管。</summary>
    private int _injectRemaining;

    /// <summary>软标志的有效窗口毫秒数，取足够覆盖合成点击往返的时间。</summary>
    private const int InjectGuardMs = 250;

    /// <summary>构造钩子并保存委托引用，防止回调被垃圾回收。</summary>
    public MouseHook()                                                          // 构造钩子实例 //
    {
        _proc = HookProc;
    }

    /// <summary>钩子是否已安装成功。</summary>
    public bool IsInstalled => _hook != IntPtr.Zero;

    /// <summary>是否启用接管；暂停时置为 false，右键立即恢复原生行为。</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>拖动触发阈值的平方，回调内只用乘法比较，避免开方。</summary>
    public double ThresholdSquared { get; set; } = 144;

    /// <summary>按住期间是否吞掉全部移动消息。true 更防蓝框，但会让光标失去重绘而冻住。</summary>
    public bool SuppressMoveWhileHeld { get; set; }

    /// <summary>右键按下时的回调，返回 true 表示接管本次手势并吞掉消息。</summary>
    public Func<int, int, bool>? OnTakeOver { get; set; }

    /// <summary>按住右键移动时的回调，参数为当前坐标与是否已越过触发阈值。</summary>
    public Action<int, int, bool>? OnMoveHeld { get; set; }

    /// <summary>右键松开时的回调，参数为坐标。</summary>
    public Action<int, int>? OnRelease { get; set; }

    /// <summary>安装全局低层鼠标钩子，返回是否成功。</summary>
    public bool Install()                                                       // 安装全局鼠标钩子 //
    {
        if (_hook != IntPtr.Zero) return true;
        IntPtr module = NativeMethods.GetModuleHandleW(null);
        _hook = NativeMethods.SetWindowsHookExW(NativeMethods.WH_MOUSE_LL, _proc, module, 0);
        return _hook != IntPtr.Zero;
    }

    /// <summary>卸载钩子。</summary>
    public void Uninstall()                                                     // 卸载全局鼠标钩子 //
    {
        if (_hook == IntPtr.Zero) return;
        NativeMethods.UnhookWindowsHookEx(_hook);
        _hook = IntPtr.Zero;
        _held = false;
    }

    /// <summary>右键是否处于按下状态，供兜底轮询判断。</summary>
    public bool IsHeld => _held;

    /// <summary>按下点的屏幕横坐标。</summary>
    public int DownX => _downX;

    /// <summary>按下点的屏幕纵坐标。</summary>
    public int DownY => _downY;

    /// <summary>按拖动位移判断是否已越过触发阈值，供兜底轮询使用。</summary>
    public bool HeldExceedsTrigger(int x, int y)                                // 判断是否越过触发阈值 //
        => _held && IsActive(x, y);

    /// <summary>本次按住期间是否已经记录过越过阈值，避免日志刷屏。</summary>
    private bool _activeLogged;

    /// <summary>诊断用：收到的移动消息累计数。</summary>
    private int _moveSeen;

    /// <summary>记录按下状态与坐标，由控制器在接管成功后调用。</summary>
    public void MarkHeld(int x, int y)                                          // 记录按下状态 //
    {
        _held = true;
        _downX = x;
        _downY = y;
        _activeLogged = false;
    }

    /// <summary>清除按下状态，通常在暂停或异常恢复时调用。</summary>
    public void ClearHeld()                                                     // 清除按下状态 //
    {
        _held = false;
    }

    /// <summary>补发一次合成右键单击，让原生菜单照常弹出。</summary>
    public void SendSyntheticRightClick(int screenX, int screenY)               // 补发合成右键单击 //
    {
        // 三层免疫的第一层（主防线）：先把状态机复位，合成点击到达时状态为 IDLE，
        // 不会被当成一次新的用户手势。
        _held = false;

        // 菜单弹在光标当前位置，若沿用按下点，用户轻微移动后松开会出现菜单位置与预期不符。
        NativeMethods.SetCursorPos(screenX, screenY);

        var inputs = new NativeMethods.INPUT[2];
        inputs[0].type = NativeMethods.INPUT_MOUSE;
        inputs[0].mi.dwFlags = NativeMethods.MOUSEEVENTF_RIGHTDOWN;
        inputs[0].mi.dwExtraInfo = InjectMarker;

        inputs[1].type = NativeMethods.INPUT_MOUSE;
        inputs[1].mi.dwFlags = NativeMethods.MOUSEEVENTF_RIGHTUP;
        inputs[1].mi.dwExtraInfo = InjectMarker;

        // 第二层与第三层：精确数出本次注入会产生的事件条数。
        // 不能整体关闭接管 —— 那样第三方注入的输入也会绕过作用域判定；
        // 只对本次注入产生的这些事件免疫，用完立刻恢复。
        Interlocked.Exchange(ref _injectRemaining, inputs.Length);
        Interlocked.Exchange(ref _injectGuardUntil, Environment.TickCount64 + InjectGuardMs);
        try
        {
            NativeMethods.SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<NativeMethods.INPUT>());
        }
        finally
        {
            Interlocked.Exchange(ref _injectGuardUntil, Environment.TickCount64 + InjectGuardMs);
        }
    }

    /// <summary>判断当前事件是否属于自身注入，三层判据任一命中即认定。</summary>
    private bool IsSelfInjected(IntPtr extraInfo, uint flags)                   // 判断是否为自身注入事件 //
    {
        // 第二层：自定义暗号。
        if (extraInfo == InjectMarker) return true;

        // 第三层：只免疫本次注入预期产生的事件条数，窗口期内自动失效。
        if (Volatile.Read(ref _injectRemaining) > 0
            && Environment.TickCount64 <= Interlocked.Read(ref _injectGuardUntil))
        {
            Interlocked.Decrement(ref _injectRemaining);
            return true;
        }
        return false;
    }

    /// <summary>事件是否由任意进程注入（官方文档保证的 LLMHF_INJECTED 标志）。</summary>
    public static bool IsInjectedEvent(uint flags)                              // 判断事件是否为注入事件 //
        => (flags & NativeMethods.LLMHF_INJECTED) != 0;

    /// <summary>钩子回调：任何分支都必须极快返回，耗时过长会被系统静默摘除。
    ///
    /// 外面这层 try/catch 不是摆设：回调由 user32 经 P/Invoke 调用，托管异常穿过
    /// P/Invoke 边界会让进程**直接终止**，`DispatcherUnhandledException` 根本收不到 ——
    /// 表现就是「轮盘用着用着突然退出了」，而 runtime.log 里连一行原因都没有。
    /// 吞掉异常并放行，是最坏情况下唯一可接受的行为。</summary>
    private IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam)             // 钩子回调（必须极快） //
    {
        try
        {
            return HookProcCore(nCode, wParam, lParam);
        }
        catch (Exception ex)
        {
            // 只记一条，且不再做任何可能二次抛异常的事。
            try { DebugLog.Write("钩子回调异常已吞掉：" + ex.GetType().Name + " " + ex.Message); }
            catch (Exception) { }
            return NativeMethods.CallNextHookEx(_hook, nCode, wParam, lParam);
        }
    }

    /// <summary>钩子回调的主体逻辑。</summary>
    private IntPtr HookProcCore(int nCode, IntPtr wParam, IntPtr lParam)        // 钩子回调主体 //
    {
        if (nCode != NativeMethods.HC_ACTION)
            return NativeMethods.CallNextHookEx(_hook, nCode, wParam, lParam);

        var data = Marshal.PtrToStructure<NativeMethods.MSLLHOOKSTRUCT>(lParam);

        if (DebugLog.Enabled)
        {
            // 纯旁观记录，不改变任何判定结果。
            DebugLog.Write($"钩子 msg=0x{wParam.ToInt32():X4} ({data.pt.X},{data.pt.Y}) " +
                           $"held={_held} inj={(data.flags & NativeMethods.LLMHF_INJECTED) != 0} " +
                           $"mark={(data.dwExtraInfo == InjectMarker)}");
        }

        // 自身注入的输入直接放行，否则会形成自我触发的死循环。
        if (IsSelfInjected(data.dwExtraInfo, data.flags))
            return NativeMethods.CallNextHookEx(_hook, nCode, wParam, lParam);

        if (!Enabled)
            return NativeMethods.CallNextHookEx(_hook, nCode, wParam, lParam);

        int msg = wParam.ToInt32();
        switch (msg)
        {
            case NativeMethods.WM_RBUTTONDOWN:
            {
                bool takeOver = OnTakeOver?.Invoke(data.pt.X, data.pt.Y) ?? false;
                if (takeOver)
                {
                    MarkHeld(data.pt.X, data.pt.Y);
                    // 吞掉按下：任何监听鼠标的程序都收不到按下，无从开始画框。
                    return new IntPtr(1);
                }
                break;
            }

            case NativeMethods.WM_MOUSEMOVE:
            {
                if (DebugLog.Enabled)
                {
                    _moveSeen++;
                    if (_moveSeen % 5 == 1)
                    {
                        DebugLog.Write($"钩子移动 第{_moveSeen}次 ({data.pt.X},{data.pt.Y}) held={_held} " +
                                       $"suppress={SuppressMoveWhileHeld} 已越阈值={_activeLogged}");
                    }
                }
                if (!_held) break;
                bool active = IsActive(data.pt.X, data.pt.Y);
                if (active && !_activeLogged)
                {
                    double dx = data.pt.X - _downX, dy = data.pt.Y - _downY;
                    DebugLog.Write($"首次越阈值 ({data.pt.X},{data.pt.Y}) 位移={Math.Sqrt(dx * dx + dy * dy):F1} " +
                                   $"阈值={Math.Sqrt(ThresholdSquared):F0}");
                    _activeLogged = true;
                }
                OnMoveHeld?.Invoke(data.pt.X, data.pt.Y, active);

                // 吞掉移动消息会同时阻止「蓝框」和「光标重绘」：
                // 光标的屏幕重绘依赖移动消息流转，全吞会让光标冻在唤出点，
                // 而唤出点正是圆心（死区），结果任何扇区都选不中 —— 这是实测踩到的坑。
                // 因此默认只在越阈值前吞（阻止框的开始），轮盘出现后放行让光标跟随。
                return SuppressMoveWhileHeld ? new IntPtr(1)
                                             : NativeMethods.CallNextHookEx(_hook, nCode, wParam, lParam);
            }

            case NativeMethods.WM_RBUTTONUP:
            {
                if (!_held) break;
                _held = false;
                OnRelease?.Invoke(data.pt.X, data.pt.Y);
                // 吞掉真实松开，避免与补发的合成点击重复触发。
                return new IntPtr(1);
            }
        }

        return NativeMethods.CallNextHookEx(_hook, nCode, wParam, lParam);
    }

    /// <summary>判断当前坐标是否已越过触发阈值，回调内只做乘法比较。</summary>
    private bool IsActive(int x, int y)                                         // 判断是否越过触发阈值 //
    {
        double dx = x - _downX;
        double dy = y - _downY;
        return dx * dx + dy * dy > ThresholdSquared;
    }

    /// <summary>释放资源并卸载钩子。</summary>
    public void Dispose()                                                       // 释放钩子资源 //
    {
        if (_disposed) return;
        _disposed = true;
        Uninstall();
    }
}
