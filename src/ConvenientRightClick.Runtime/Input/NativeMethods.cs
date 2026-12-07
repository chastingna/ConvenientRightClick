using System.Runtime.InteropServices;

namespace ConvenientRightClick.Runtime;

/// <summary>运行时需要的原生 API 声明集中地，便于审查与替换。</summary>
internal static class NativeMethods
{
    // ---------- 低层鼠标钩子 ----------

    internal const int WH_MOUSE_LL = 14;
    internal const int HC_ACTION = 0;
    internal const int WM_MOUSEMOVE = 0x0200;
    internal const int WM_RBUTTONDOWN = 0x0204;
    internal const int WM_RBUTTONUP = 0x0205;

    /// <summary>MSLLHOOKSTRUCT.flags 的注入标志，官方文档明确保证可用。</summary>
    internal const uint LLMHF_INJECTED = 0x00000001;

    /// <summary>由低完整性级别进程注入的标志。</summary>
    internal const uint LLMHF_LOWER_IL_INJECTED = 0x00000002;

    /// <summary>低层鼠标钩子回调原型。</summary>
    internal delegate IntPtr LowLevelMouseProc(int nCode, IntPtr wParam, IntPtr lParam);

    /// <summary>低层鼠标钩子结构，pt 为屏幕物理坐标。</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct MSLLHOOKSTRUCT
    {
        /// <summary>屏幕坐标（物理像素）。</summary>
        public POINT pt;

        /// <summary>鼠标数据，滚轮为滚动量。</summary>
        public uint mouseData;

        /// <summary>事件标志。</summary>
        public uint flags;

        /// <summary>事件时间戳。</summary>
        public uint time;

        /// <summary>附加信息，用于识别自身注入的输入。</summary>
        public IntPtr dwExtraInfo;
    }

    /// <summary>点坐标结构。</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct POINT
    {
        /// <summary>横坐标。</summary>
        public int X;

        /// <summary>纵坐标。</summary>
        public int Y;
    }

    /// <summary>安装钩子，返回钩子句柄。</summary>
    [DllImport("user32.dll", SetLastError = true)]
    internal static extern IntPtr SetWindowsHookExW(int idHook, LowLevelMouseProc lpfn, IntPtr hMod, uint dwThreadId);

    /// <summary>卸载钩子。</summary>
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool UnhookWindowsHookEx(IntPtr hhk);

    /// <summary>取得模块句柄，安装钩子时需要传入本模块句柄。</summary>
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    internal static extern IntPtr GetModuleHandleW(string? lpModuleName);

    /// <summary>把消息交给下一个钩子。</summary>
    [DllImport("user32.dll")]
    internal static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    // ---------- 输入注入 ----------

    internal const int INPUT_MOUSE = 0;
    internal const uint MOUSEEVENTF_RIGHTDOWN = 0x0008;
    internal const uint MOUSEEVENTF_RIGHTUP = 0x0010;
    internal const uint MOUSEEVENTF_MOVE = 0x0001;
    internal const uint MOUSEEVENTF_ABSOLUTE = 0x8000;

    /// <summary>鼠标输入结构。</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct MOUSEINPUT
    {
        /// <summary>绝对或相对坐标 X。</summary>
        public int dx;

        /// <summary>绝对或相对坐标 Y。</summary>
        public int dy;

        /// <summary>滚轮数据。</summary>
        public uint mouseData;

        /// <summary>事件标志。</summary>
        public uint dwFlags;

        /// <summary>时间戳。</summary>
        public uint time;

        /// <summary>附加信息，用于标记自身注入。</summary>
        public IntPtr dwExtraInfo;
    }

    /// <summary>INPUT 结构的鼠标分支投影，标记签名必须与 Win32 完全一致。</summary>
    [StructLayout(LayoutKind.Explicit, Size = 40)]
    internal struct INPUT
    {
        /// <summary>输入类型。</summary>
        [FieldOffset(0)] public int type;

        /// <summary>鼠标输入联合体成员。</summary>
        [FieldOffset(8)] public MOUSEINPUT mi;
    }

    /// <summary>注入输入事件，返回成功注入的条数。</summary>
    [DllImport("user32.dll", SetLastError = true)]
    internal static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

    /// <summary>取得当前光标屏幕坐标。</summary>
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool GetCursorPos(out POINT pt);

    /// <summary>把光标移动到指定屏幕坐标，补发合成点击前用于对齐位置。</summary>
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool SetCursorPos(int x, int y);

    // ---------- 窗口扩展样式 ----------

    internal const int GWL_EXSTYLE = -20;
    internal const int WS_EX_TRANSPARENT = 0x00000020;
    internal const int WS_EX_LAYERED = 0x00080000;
    internal const int WS_EX_TOOLWINDOW = 0x00000080;
    internal const int WS_EX_NOACTIVATE = 0x08000000;

    /// <summary>32 位下的扩展样式读取。</summary>
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW", SetLastError = true)]
    private static extern int GetWindowLong32W(IntPtr hWnd, int nIndex);

    /// <summary>32 位下的扩展样式写入。</summary>
    [DllImport("user32.dll", EntryPoint = "SetWindowLongW", SetLastError = true)]
    private static extern int SetWindowLong32W(IntPtr hWnd, int nIndex, int dwNewLong);

    /// <summary>64 位下的扩展样式读取。</summary>
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr GetWindowLongPtr64W(IntPtr hWnd, int nIndex);

    /// <summary>64 位下的扩展样式写入。</summary>
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr SetWindowLongPtr64W(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    /// <summary>读取窗口扩展样式，自动适配 32/64 位。</summary>
    internal static int GetWindowExStyle(IntPtr hWnd)                           // 读取窗口扩展样式 //
    {
        // 注意：user32 在 32 位下没有 GetWindowLongPtrW 导出，必须分支调用。
        return IntPtr.Size == 8
            ? (int)GetWindowLongPtr64W(hWnd, GWL_EXSTYLE).ToInt64()
            : GetWindowLong32W(hWnd, GWL_EXSTYLE);
    }

    /// <summary>追加窗口扩展样式，返回是否成功。</summary>
    internal static bool AddWindowExStyle(IntPtr hWnd, int style)               // 追加窗口扩展样式 //
    {
        if (hWnd == IntPtr.Zero) return false;
        int current = GetWindowExStyle(hWnd);
        if ((current & style) == style) return true;
        int updated = current | style;
        if (IntPtr.Size == 8)
        {
            SetWindowLongPtr64W(hWnd, GWL_EXSTYLE, new IntPtr(updated));
        }
        else
        {
            SetWindowLong32W(hWnd, GWL_EXSTYLE, updated);
        }
        return (GetWindowExStyle(hWnd) & style) == style;
    }

    // ---------- 窗口与命中 ----------

    /// <summary>取得指定点所在窗口。</summary>
    [DllImport("user32.dll")]
    internal static extern IntPtr WindowFromPoint(POINT pt);

    /// <summary>取得某个窗口所在显示器的 DPI（96 = 100%，192 = 200%）。Win10 1607+。</summary>
    [DllImport("user32.dll")]
    internal static extern uint GetDpiForWindow(IntPtr hwnd);

    /// <summary>取得窗口类名。</summary>
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    internal static extern int GetClassNameW(IntPtr hWnd, System.Text.StringBuilder text, int maxCount);

    /// <summary>取得桌面窗口句柄。</summary>
    [DllImport("user32.dll")]
    internal static extern IntPtr GetDesktopWindow();
    /// <summary>取得窗口根拥有者，用于把子窗口归并到顶层窗口。</summary>
    [DllImport("user32.dll")]
    internal static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);

    /// <summary>取得窗口所属监视器。</summary>
    [DllImport("user32.dll")]
    internal static extern IntPtr MonitorFromPoint(POINT pt, uint dwFlags);

    internal const uint GA_ROOT = 2;
    internal const uint MONITOR_DEFAULTTONEAREST = 2;

    // ---------- 监视器与 DPI ----------

    /// <summary>监视器信息结构，rcMonitor 与 rcWork 为物理像素。</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct MONITORINFO
    {
        /// <summary>结构大小，调用前必须赋值。</summary>
        public int cbSize;

        /// <summary>监视器完整矩形。</summary>
        public RECT rcMonitor;

        /// <summary>监视器工作区矩形。</summary>
        public RECT rcWork;

        /// <summary>监视器标志。</summary>
        public uint dwFlags;
    }

    /// <summary>矩形结构。</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct RECT
    {
        /// <summary>左边界。</summary>
        public int Left;

        /// <summary>上边界。</summary>
        public int Top;

        /// <summary>右边界。</summary>
        public int Right;

        /// <summary>下边界。</summary>
        public int Bottom;
    }

    /// <summary>取得监视器信息。</summary>
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool GetMonitorInfoW(IntPtr hMonitor, ref MONITORINFO lpmi);

    /// <summary>取得指定监视器的 DPI，失败表示系统不支持该 API。</summary>
    [DllImport("shcore.dll")]
    internal static extern int GetDpiForMonitor(IntPtr hmonitor, int dpiType, out uint dpiX, out uint dpiY);

    internal const int MDT_EFFECTIVE_DPI = 0;

    // ---------- 窗口合成属性（未公开 API，用于 Win10 与 Win11 早期版本）----------

    /// <summary>把系统背景材质应用到窗口，返回是否调用成功。</summary>
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool SetWindowCompositionAttribute(IntPtr hwnd, ref WINDOWCOMPOSITIONATTRIBDATA data);

    internal const int WCA_ACCENT_POLICY = 19;

    /// <summary>强调策略类型。</summary>
    internal enum AccentState
    {
        /// <summary>禁用任何特效。</summary>
        Disabled = 0,

        /// <summary>渐变着色。</summary>
        Gradient = 1,

        /// <summary>透明渐变。</summary>
        TransparentGradient = 2,

        /// <summary>模糊（Win10 1803 及以上可用）。</summary>
        BlurBehind = 3,

        /// <summary>亚克力模糊（Win10 1803 及以上可用，部分版本效果不佳）。</summary>
        AcrylicBlurBehind = 4,

        /// <summary>宿主背景，由 DWM 接管。</summary>
        HostBackdrop = 5,
    }

    /// <summary>强调策略结构。</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct ACCENTPOLICY
    {
        /// <summary>策略类型。</summary>
        public int AccentState;

        /// <summary>策略标志。</summary>
        public int AccentFlags;

        /// <summary>着色颜色，格式为 ABGR。</summary>
        public int GradientColor;

        /// <summary>动画 id。</summary>
        public int AnimationId;
    }

    /// <summary>合成属性数据信封。</summary>
    [StructLayout(LayoutKind.Sequential)]
    internal struct WINDOWCOMPOSITIONATTRIBDATA
    {
        /// <summary>属性标识。</summary>
        public int Attribute;

        /// <summary>属性数据指针。</summary>
        public IntPtr Data;

        /// <summary>数据字节长度。</summary>
        public int SizeOfData;
    }

    // ---------- DWM ----------

    /// <summary>设置 DWM 窗口属性。</summary>
    [DllImport("dwmapi.dll")]
    internal static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

    /// <summary>启用或关闭窗口的圆角（Win11）。</summary>
    internal const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;

    /// <summary>设置窗口背景材质类型（Win11 22621 及以上）。</summary>
    internal const int DWMWA_SYSTEMBACKDROP_TYPE = 38;

    /// <summary>DWM 背景材质类型。</summary>
    internal enum DwmSystemBackdropType
    {
        /// <summary>自动。</summary>
        Auto = 0,

        /// <summary>无。</summary>
        None = 1,

        /// <summary>主窗口云母。</summary>
        MainWindow = 2,

        /// <summary>临时窗口亚克力。</summary>
        TransientWindow = 3,

        /// <summary>标签页云母。</summary>
        TabbedWindow = 4,
    }

    /// <summary>设置窗口位置与 Z 序。</summary>
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool SetWindowPos(IntPtr hWnd, IntPtr hWndInsertAfter, int X, int Y, int cx, int cy, uint uFlags);

    /// <summary>读取窗口在屏幕上的真实矩形（物理像素）。
    /// 用于把 WPF 的 Left/Top 同步为实际位置 —— PositionAt 走的是 Win32 物理定位，
    /// 若不同步，UpdatePointer 里 screenX/scale − Left 的换算会整体偏一倍。</summary>
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    /// <summary>设置窗口的显示状态。</summary>
    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    /// <summary>查询窗口当前是否可见（WS_VISIBLE）。</summary>
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool IsWindowVisible(IntPtr hWnd);

    /// <summary>隐藏窗口。</summary>
    internal const int SW_HIDE = 0;

    /// <summary>显示窗口但不激活它。</summary>
    internal const int SW_SHOWNOACTIVATE = 4;

    /// <summary>窗口 Z 序常量：置顶。</summary>
    internal static readonly IntPtr HWND_TOPMOST = new(-1);

    // ---------- 光标 ----------

    /// <summary>设置光标形状。</summary>
    [DllImport("user32.dll")]
    internal static extern IntPtr SetCursor(IntPtr hCursor);

    /// <summary>加载系统光标。</summary>
    [DllImport("user32.dll")]
    internal static extern IntPtr LoadCursorW(IntPtr hInstance, IntPtr lpCursorName);

    internal static readonly IntPtr IDC_ARROW = new(32512);
}
