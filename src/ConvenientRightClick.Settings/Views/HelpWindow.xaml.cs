using System.Windows;

namespace ConvenientRightClick.Settings;

/// <summary>说明窗口：集中解释各个细节功能与其他内容。
///
/// 底色与「轮盘设置」主窗口一致（#1B1D23），并沿用同一套面板样式，
/// 两个窗口并排时不会出现色差。
/// 内容目前为空，后续把说明段落加到 XAML 里的 ContentPanel 中即可。</summary>
public partial class HelpWindow : Window
{
    /// <summary>构造说明窗口。</summary>
    public HelpWindow()                                                         // 构造说明窗口 //
    {
        InitializeComponent();
    }
}
