using System.Collections.Generic;
using System.Windows;

namespace ConvenientRightClick.Uninstaller;

/// <summary>卸载确认窗口：把"将要删什么"摆给用户看，确认后才动手。</summary>
public partial class UninstallWindow : Window
{
    /// <summary>构造确认窗口。<paramref name="stoppedProcesses"/> 为已结束的进程数。</summary>
    public UninstallWindow(IReadOnlyList<string> plan, int stoppedProcesses)     // 构造卸载确认窗口 //
    {
        InitializeComponent();
        PlanList.ItemsSource = plan;
        ProcessNote.Text = stoppedProcesses > 0
            ? $"已结束正在运行的轮盘/设置程序 {stoppedProcesses} 个"
            : string.Empty;
    }

    /// <summary>取消卸载。</summary>
    private void OnCancelClick(object sender, RoutedEventArgs e)                // 取消 //
    {
        DialogResult = false;
        Close();
    }

    /// <summary>确认卸载。</summary>
    private void OnConfirmClick(object sender, RoutedEventArgs e)               // 确认删除 //
    {
        DialogResult = true;
        Close();
    }
}
