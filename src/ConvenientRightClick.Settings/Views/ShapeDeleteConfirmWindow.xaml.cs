using System.Windows;
using ConvenientRightClick.Core;

namespace ConvenientRightClick.Settings;

/// <summary>「保存并应用会删除背景图」的确认窗口。
///
/// 取消的语义是**中止本次保存**：什么都不写。用户可以先去存档/导出，
/// 再回来改参数 —— 而不是「照常保存但把图留着」，那样又回到需要手动清理的状态。</summary>
public partial class ShapeDeleteConfirmWindow : Window
{
    /// <summary>用户是否勾选了「以后不再提醒」。</summary>
    public bool DontAskAgain => DontAskCheck.IsChecked == true;

    /// <summary>构造确认窗口。</summary>
    public ShapeDeleteConfirmWindow(IReadOnlyList<StaleBackground> items)        // 构造确认窗口 //
    {
        InitializeComponent();
        ItemList.ItemsSource = items;
        Title = $"保存前确认 · 将删除 {items.Count} 张背景图";
    }

    /// <summary>取消：中止本次保存。</summary>
    private void OnCancelClick(object sender, RoutedEventArgs e)                // 取消保存 //
    {
        DialogResult = false;
        Close();
    }

    /// <summary>确认：删除并保存。</summary>
    private void OnConfirmClick(object sender, RoutedEventArgs e)               // 确认删除并保存 //
    {
        DialogResult = true;
        Close();
    }
}
