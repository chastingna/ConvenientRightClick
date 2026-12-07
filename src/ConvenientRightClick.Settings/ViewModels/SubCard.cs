using ConvenientRightClick.Core;

namespace ConvenientRightClick.Settings;

/// <summary>二级扇区卡片：二级面板里的一格。
///
/// 二级扇区的**全部调整**都集中在这张卡片里（绑定、以及未选中/选中两条背景），
/// 不再散到「背景」面板去 —— 二级扇区只在它父扇区展开时才存在，
/// 离开展开态没有独立的形状可言，放到背景面板里既没有轮廓可选也说不清是哪一格。</summary>
public sealed class SubCard : ObservableObject
{
    private int _index;
    private string _title = string.Empty;
    private string _summary = string.Empty;
    private string _glyph = string.Empty;
    private bool _isDropTarget;
    private string _normalText = "未设置";
    private bool _normalHasImage;
    private string _selectedText = "未设置";
    private bool _selectedHasImage;

    /// <summary>二级扇区序号，从 0 开始。</summary>
    public int Index
    {
        get => _index;
        set
        {
            if (Set(ref _index, value)) Raise(nameof(Number));
        }
    }

    /// <summary>显示用序号，从 1 开始。</summary>
    public int Number => _index + 1;

    /// <summary>卡片标题。</summary>
    public string Title
    {
        get => _title;
        set => Set(ref _title, value);
    }

    /// <summary>卡片副标题（动作类型说明）。</summary>
    public string Summary
    {
        get => _summary;
        set => Set(ref _summary, value);
    }

    /// <summary>图标字符。</summary>
    public string Glyph
    {
        get => _glyph;
        set => Set(ref _glyph, value);
    }

    /// <summary>拖动中的预设正悬停在这张卡片上。</summary>
    public bool IsDropTarget
    {
        get => _isDropTarget;
        set => Set(ref _isDropTarget, value);
    }

    /// <summary>未选中背景的状态文本。</summary>
    public string NormalText
    {
        get => _normalText;
        private set => Set(ref _normalText, value);
    }

    /// <summary>未选中背景是否已有一张图（决定「清除」按钮是否可用）。</summary>
    public bool NormalHasImage
    {
        get => _normalHasImage;
        private set => Set(ref _normalHasImage, value);
    }

    /// <summary>选中背景的状态文本。</summary>
    public string SelectedText
    {
        get => _selectedText;
        private set => Set(ref _selectedText, value);
    }

    /// <summary>选中背景是否已有一张图。</summary>
    public bool SelectedHasImage
    {
        get => _selectedHasImage;
        private set => Set(ref _selectedHasImage, value);
    }

    /// <summary>绑定一个动作，同时刷新标题与副标题。</summary>
    public void Bind(ActionConfig action)                                       // 绑定动作并刷新显示 //
    {
        Title = action.ResolveTitle();
        Glyph = action.Glyph;
        Summary = ActionCard.Describe(action);
    }

    /// <summary>用 Core 给出的状态刷新某一侧背景的显示。</summary>
    public void RefreshBackground(bool selected, BackgroundState state)          // 刷新背景状态 //
    {
        string text = state switch
        {
            BackgroundState.Ready => "已设置",
            BackgroundState.ShapeChanged => "形状已改，暂停使用",
            BackgroundState.FileMissing => "背景文件缺失",
            _ => "未设置",
        };
        bool has = state != BackgroundState.Unset;

        if (selected) { SelectedText = text; SelectedHasImage = has; }
        else { NormalText = text; NormalHasImage = has; }
    }
}
