using System;
using System.Collections.Generic;
using System.Windows;
using ConvenientRightClick.Core;

namespace ConvenientRightClick.Uninstaller;

/// <summary>用户在"程序目录不一致"窗口里选的处置方式。</summary>
public enum MismatchAction
{
    /// <summary>停止删除程序目录。</summary>
    Stop,

    /// <summary>只删本程序的文件，保留目录本身。</summary>
    DeleteListed,

    /// <summary>整目录删除。</summary>
    DeleteWhole,
}

/// <summary>程序目录与发布清单不一致时的三选项窗口。
///
/// 为什么必须问：清单只能证明"这里装过我的程序"，证明不了"目录里只有我的程序"。
/// 用户可能把发布包解压进自己的文件夹，或者在里面放了别的东西 —— 直接整删就是删别人的文件。</summary>
public partial class DirectoryMismatchWindow : Window
{
    /// <summary>用户的选择，默认「停止删除」。</summary>
    public MismatchAction Action { get; private set; } = MismatchAction.Stop;

    /// <summary>构造窗口。<paramref name="allowWholeDelete"/> 为 false 时禁用整目录删除。</summary>
    public DirectoryMismatchWindow(ManifestDiff diff, string directory, bool allowWholeDelete)   // 构造不一致处置窗口 //
    {
        InitializeComponent();

        SummaryText.Text = diff.Summary;

        var details = new List<string>();
        void AddSection(string title, List<string> items)                       // 追加一段明细 //
        {
            if (items.Count == 0) return;
            details.Add(title + "：");
            int shown = Math.Min(items.Count, 30);
            for (int i = 0; i < shown; i++) details.Add("  " + items[i]);
            if (items.Count > shown) details.Add($"  …… 另有 {items.Count - shown} 项");
        }

        AddSection("目录里没有的（清单有、磁盘没有）", diff.Missing);
        AddSection("多出来的（磁盘有、清单没有）", diff.Extra);
        AddSection("内容被改动的", diff.Changed);
        AddSection("链接（不进入，但会挡住整目录删除）", diff.ReparsePoints);
        DetailList.ItemsSource = details;
        if (details.Count == 0) details.Add("（没有可显示的明细）");

        if (allowWholeDelete)
        {
            HintText.Text = "整目录删除会把上面多出来的东西一起删掉，且不可恢复。";
        }
        else
        {
            HintText.Text = "目录里有符号链接或目录联接，整目录删除会作用到别处，因此已禁用。";
            WholeButton.IsEnabled = false;
        }

        Loaded += (_, _) => StopButton.Focus();                                 // 默认焦点放在最安全的一项 //
    }

    /// <summary>切换明细显示。</summary>
    private void OnShowDetails(object sender, RoutedEventArgs e)                // 展开或收起明细 //
    {
        DetailList.Visibility = ShowDetails.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>整目录删除。</summary>
    private void OnWholeClick(object sender, RoutedEventArgs e)                 // 选择整目录删除 //
    {
        Action = MismatchAction.DeleteWhole;
        DialogResult = true;
        Close();
    }

    /// <summary>只删本程序文件。</summary>
    private void OnListedClick(object sender, RoutedEventArgs e)                // 选择只删本程序文件 //
    {
        Action = MismatchAction.DeleteListed;
        DialogResult = true;
        Close();
    }

    /// <summary>停止删除。</summary>
    private void OnStopClick(object sender, RoutedEventArgs e)                  // 选择停止删除 //
    {
        Action = MismatchAction.Stop;
        DialogResult = false;
        Close();
    }
}
