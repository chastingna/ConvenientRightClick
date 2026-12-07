using System.Windows;

namespace ConvenientRightClick.Settings;

/// <summary>通用的「确认 + 不再提醒」窗口。
///
/// 删除存档、载入存档（覆盖当前配置）都用它：两处的交互完全一样，
/// 只有标题、正文与确认按钮的文字不同，没必要各写一个窗口。</summary>
public partial class ConfirmActionWindow : Window
{
    /// <summary>用户是否勾选了「以后不再提醒」。</summary>
    public bool DontAskAgain => DontAskCheck.IsChecked == true;

    /// <summary>构造确认窗口。<paramref name="dontAskVisible"/> 为 false 时不显示「以后不再提醒」。</summary>
    public ConfirmActionWindow(string title, string message, string confirmText, bool dontAskVisible = true)   // 构造确认窗口 //
    {
        InitializeComponent();
        Title = title;
        MessageText.Text = message;
        ConfirmButton.Content = confirmText;
        // 数据目录这类一次性操作没有「以后不再提醒」的语义，勾了也没用，索性不显示。
        if (!dontAskVisible) DontAskCheck.Visibility = Visibility.Collapsed;
    }

    /// <summary>取消。</summary>
    private void OnCancelClick(object sender, RoutedEventArgs e)                // 取消 //
    {
        DialogResult = false;
        Close();
    }

    /// <summary>确认。</summary>
    private void OnConfirmClick(object sender, RoutedEventArgs e)               // 确认 //
    {
        DialogResult = true;
        Close();
    }
}
