using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;

namespace ConvenientRightClick.Settings;

/// <summary>设置程序应用类，主窗口由 App.xaml 的 StartupUri 启动。
///
/// 带**单实例保护**：没有它的话可以同时开好几个设置窗口，
/// 而每个窗口在启动时各自载入一份配置快照、保存时又把**整份**配置写回去 ——
/// 于是「在 A 窗口改好并保存 → 在 B 窗口随便点一下」就会把 A 的改动整份覆盖掉，
/// 表现就是「改了设置，过一会儿又变回以前的样子」。
/// 背景相关的操作还会**自动保存**，让这种覆盖更容易发生。
///
/// 运行时（ConvenientRightClick.Runtime）本来就有同样的互斥体，这里补齐设置程序这一侧。</summary>
public partial class App : Application
{
    private const string MutexName = @"Global\ConvenientRightClick.Settings.SingleInstance";

    private Mutex? _mutex;

    /// <summary>启动时抢占互斥体；已被占用则把已有窗口提到前台并立刻退出。</summary>
    protected override void OnStartup(StartupEventArgs e)                       // 启动时保证单实例 //
    {
        _mutex = new Mutex(true, MutexName, out bool createdNew);
        if (!createdNew)
        {
            ActivateExistingWindow();
            Shutdown();
            return;
        }

        base.OnStartup(e);
    }

    /// <summary>把已经在运行的那个设置窗口提到前台。</summary>
    private static void ActivateExistingWindow()                                // 前置已有窗口 //
    {
        try
        {
            int self = Environment.ProcessId;
            foreach (var process in Process.GetProcessesByName("ConvenientRightClick.Settings"))
            {
                if (process.Id == self || process.MainWindowHandle == IntPtr.Zero) continue;
                ShowWindow(process.MainWindowHandle, SW_RESTORE);
                SetForegroundWindow(process.MainWindowHandle);
                return;
            }
        }
        catch (Exception)
        {
            // 拿不到就算了：退而求其次只是「没能自动前置」，不影响单实例本身。
        }
    }

    private const int SW_RESTORE = 9;

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    /// <summary>退出时释放互斥体。</summary>
    protected override void OnExit(ExitEventArgs e)                             // 退出时释放互斥体 //
    {
        _mutex?.Dispose();
        _mutex = null;
        base.OnExit(e);
    }
}
