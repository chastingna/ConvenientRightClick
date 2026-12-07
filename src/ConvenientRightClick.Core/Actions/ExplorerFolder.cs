using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace ConvenientRightClick.Core;

/// <summary>「手势落在哪个文件夹」的**唯一**解析点。作用域判定与动作执行都走这里。
///
/// 三条设计约束，都是踩过坑才定下来的：
///
/// 1. **按窗口身份解析，不看前台**。原实现只检查「前台窗口是不是资源管理器」，
///    然后取枚举里的第一个窗口 —— 多开一个资源管理器就会把文件夹建到**另一个窗口**的
///    目录里（实测：光标在 A、前台也是 A，却取到了 B 的路径）。这里用 HWND 精确匹配。
/// 2. **热路径不碰 COM**。手势发生时只抓一个窗口句柄（两次 Win32 调用，微秒级）；
///    Shell 查询留到动作真正执行时按需做。首次激活 Shell COM 要 130–190 ms（实测），
///    放在接收右键松开的那条 UI 线程上就是肉眼可见的卡顿。
/// 3. **兜底只认桌面窗口**。只有句柄确实是桌面才用桌面文件夹；是资源管理器却读不出路径
///    就**报错**。原实现任何失败都退回桌面，于是「建错/没建成」被伪装成成功：
///    用户在资源管理器里看不到任何变化，只看到"没生效"。</summary>
public static class ExplorerFolder
{
    private const uint GA_ROOT = 2;

    private const string ExplorerClass = "CabinetWClass";
    private const string ExplorerClassLegacy = "ExploreWClass";
    private const string DesktopClass = "Progman";
    private const string DesktopClassAlt = "WorkerW";

    /// <summary>桌面文件夹：手势落在桌面时用它。</summary>
    public static string DesktopFolder { get; } =                                 // 桌面文件夹 //
        Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);

    private static readonly object ShellGate = new();
    private static object? _shell;

    [DllImport("user32.dll")]
    private static extern IntPtr WindowFromPoint(POINT point);

    [DllImport("user32.dll")]
    private static extern IntPtr GetAncestor(IntPtr hWnd, uint flags);

    [DllImport("user32.dll")]
    private static extern IntPtr GetDesktopWindow();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassNameW(IntPtr hWnd, StringBuilder text, int maxCount);

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X; public int Y; }

    /// <summary>取屏幕坐标下那个窗口的顶层句柄。**热路径只调这一个**，不碰 COM。</summary>
    public static IntPtr RootWindowAt(int x, int y)                               // 取坐标下的顶层窗口 //
    {
        IntPtr at = WindowFromPoint(new POINT { X = x, Y = y });
        return at == IntPtr.Zero ? IntPtr.Zero : GetAncestor(at, GA_ROOT);
    }

    /// <summary>句柄是不是桌面（Progman / WorkerW / 桌面窗口本身）。</summary>
    public static bool IsDesktop(IntPtr hwnd)                                     // 是否桌面窗口 //
    {
        if (hwnd == IntPtr.Zero) return false;
        if (hwnd == GetDesktopWindow()) return true;
        string cls = ClassOf(hwnd);
        return cls.Equals(DesktopClass, StringComparison.OrdinalIgnoreCase)
            || cls.Equals(DesktopClassAlt, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>句柄是不是资源管理器窗口。</summary>
    public static bool IsExplorer(IntPtr hwnd)                                    // 是否资源管理器窗口 //
    {
        if (hwnd == IntPtr.Zero) return false;
        string cls = ClassOf(hwnd);
        return cls.Equals(ExplorerClass, StringComparison.OrdinalIgnoreCase)
            || cls.Equals(ExplorerClassLegacy, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>解析句柄对应的文件夹：桌面 → 桌面文件夹；资源管理器 → 该窗口自己的目录。</summary>
    public static bool TryResolve(IntPtr rootWindow, out string folder, out string error)   // 解析手势所在文件夹 //
    {
        folder = string.Empty;
        error = string.Empty;

        if (rootWindow == IntPtr.Zero)
        {
            error = "无法确定手势所在的窗口";
            return false;
        }
        if (IsDesktop(rootWindow))
        {
            folder = DesktopFolder;
            return true;
        }
        if (!IsExplorer(rootWindow))
        {
            error = "手势不在桌面或文件资源管理器上";
            return false;
        }
        if (TryGetFolderByWindow(rootWindow, out folder)) return true;

        // 明确报错而不是悄悄换个位置建 —— 那正是原实现最坑的地方。
        error = "读不出该资源管理器窗口的当前目录";
        return false;
    }

    /// <summary>启动时在后台预热 Shell COM，把首次激活的开销从第一次手势上挪走。</summary>
    public static void WarmUp()                                                  // 后台预热 Shell COM //
    {
        var thread = new Thread(() =>
        {
            try
            {
                lock (ShellGate)
                {
                    // 只 CreateInstance 不够：真正的开销在第一次跨进程调用上，所以要摸一下。
                    _shell ??= CreateShell();
                    if (_shell != null) _ = ((dynamic)_shell).Windows();
                }
            }
            catch (Exception)
            {
                // 预热失败不影响功能，真正用到时会再试一次。
            }
        })
        {
            IsBackground = true,
            Name = "ConvenientRightClick.ShellWarmUp",
        };
        thread.Start();
    }

    /// <summary>按窗口句柄从 Shell 取该窗口的目录。**只有这里会碰 COM。**</summary>
    private static bool TryGetFolderByWindow(IntPtr window, out string folder)    // 按句柄取窗口目录 //
    {
        folder = string.Empty;
        try
        {
            lock (ShellGate)
            {
                _shell ??= CreateShell();
                if (_shell == null) return false;

                dynamic windows = ((dynamic)_shell).Windows();
                int count = windows.Count;
                long wanted = window.ToInt64();

                for (int i = 0; i < count; i++)
                {
                    dynamic win = windows.Item(i);
                    try
                    {
                        // 精确匹配句柄：多开窗口时这才是"用户操作的那个"，取第一个是错的。
                        if (Convert.ToInt64(win.HWND) != wanted) continue;
                        string url = (string?)win.LocationURL ?? string.Empty;
                        folder = UrlToPath(url);
                        return folder.Length > 0;
                    }
                    finally
                    {
                        Release(win);
                    }
                }
            }
        }
        catch (Exception)
        {
            // Shell 不可用时按失败处理，由调用方给出明确错误。
        }
        return false;
    }

    /// <summary>创建 Shell.Application 实例。</summary>
    private static object? CreateShell()                                         // 创建 Shell.Application //
    {
        try
        {
            Type? type = Type.GetTypeFromProgID("Shell.Application");
            return type == null ? null : Activator.CreateInstance(type);
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>释放单个窗口对象，避免 COM 引用一路堆到 GC 终结器才回收。</summary>
    private static void Release(object? comObject)                               // 释放 COM 对象 //
    {
        try
        {
            if (comObject != null && Marshal.IsComObject(comObject)) Marshal.ReleaseComObject(comObject);
        }
        catch (Exception)
        {
        }
    }

    /// <summary>把 file:/// 形式的 URL 还原为本地路径。</summary>
    private static string UrlToPath(string url)                                  // URL 还原为本地路径 //
    {
        if (url.StartsWith("file:///", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                return Uri.UnescapeDataString(url.Substring(8)).Replace('/', '\\');
            }
            catch (Exception)
            {
                return string.Empty;
            }
        }
        return url;
    }

    /// <summary>取窗口类名，失败时返回空串。</summary>
    private static string ClassOf(IntPtr hwnd)                                   // 取窗口类名 //
    {
        if (hwnd == IntPtr.Zero) return string.Empty;
        var sb = new StringBuilder(256);
        GetClassNameW(hwnd, sb, sb.Capacity);
        return sb.ToString();
    }
}
