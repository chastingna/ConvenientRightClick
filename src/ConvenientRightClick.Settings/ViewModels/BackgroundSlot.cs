using ConvenientRightClick.Core;

namespace ConvenientRightClick.Settings;

/// <summary>背景面板里的一个槽位：某个功能区在某个状态下的背景。
///
/// 槽位是**只读的描述**：真正的数据在配置里，本对象只负责把状态文本呈现出来。
/// 界面上的「选图 / 清除」由 MainWindow 的代码后置处理，
/// 因为它需要窗口句柄来弹文件对话框与截取窗口。</summary>
public sealed class BackgroundSlot : ObservableObject
{
    /// <summary>构造槽位。</summary>
    public BackgroundSlot(int segmentIndex, bool selected)                      // 构造背景槽位 //
    {
        SegmentIndex = segmentIndex;
        Selected = selected;
    }

    /// <summary>功能区序号，从 0 开始。</summary>
    public int SegmentIndex { get; }

    /// <summary>是否是「选中态」的那一条。</summary>
    public bool Selected { get; }

    /// <summary>槽位标题。</summary>
    public string Title => $"功能区 {SegmentIndex + 1} · " + (Selected ? "选中" : "未选中");

    /// <summary>背景文件名（供生成存储键）。</summary>
    public string SlotKey => $"seg{SegmentIndex + 1}-{(Selected ? "sel" : "nor")}";

    private string _stateText = "未设置";
    private bool _hasImage;

    /// <summary>状态文本：未设置 / 已设置 / 形状已改 / 文件缺失。</summary>
    public string StateText
    {
        get => _stateText;
        private set => Set(ref _stateText, value);
    }

    /// <summary>是否已有一张图（决定「清除」按钮是否可用）。</summary>
    public bool HasImage
    {
        get => _hasImage;
        private set => Set(ref _hasImage, value);
    }

    /// <summary>按 Core 给出的状态刷新显示。</summary>
    public void Refresh(BackgroundState state)                                  // 刷新槽位状态 //
    {
        StateText = state switch
        {
            BackgroundState.Ready => "已设置",
            BackgroundState.ShapeChanged => "形状已改，暂停使用",
            BackgroundState.FileMissing => "背景文件缺失",
            _ => "未设置",
        };
        HasImage = state != BackgroundState.Unset;
    }
}
