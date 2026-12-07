using System;

namespace ConvenientRightClick.Runtime;

/// <summary>作用域判定：确认右键位置是否属于轮盘生效范围（桌面或文件资源管理器）。
///
/// 类名判定与顶层窗口归并都委托给 <see cref="Core.ExplorerFolder"/>，
/// 避免同一套"什么是桌面 / 什么是资源管理器"的规则在两处各写一遍、各自跑偏。</summary>
internal static class ScopeDetector
{
    /// <summary>取屏幕坐标下那个窗口的顶层句柄（热路径用，不碰 COM）。</summary>
    public static IntPtr RootWindow(int x, int y)                                      // 取坐标下的顶层窗口 //
        => Core.ExplorerFolder.RootWindowAt(x, y);

    /// <summary>判断屏幕坐标处是否位于受支持的作用域内。</summary>
    public static bool IsInScope(int x, int y, bool allowDesktop, bool allowExplorer)   // 判断坐标是否在作用域内 //
    {
        IntPtr root = Core.ExplorerFolder.RootWindowAt(x, y);
        return IsInScope(root, allowDesktop, allowExplorer);
    }

    /// <summary>判断窗口是否属于受支持的作用域。</summary>
    public static bool IsInScope(IntPtr hwnd, bool allowDesktop, bool allowExplorer)   // 判断窗口是否在作用域内 //
    {
        try
        {
            if (allowExplorer && Core.ExplorerFolder.IsExplorer(hwnd)) return true;
            if (allowDesktop && Core.ExplorerFolder.IsDesktop(hwnd)) return true;
            return false;
        }
        catch (Exception)
        {
            return false;
        }
    }
}
