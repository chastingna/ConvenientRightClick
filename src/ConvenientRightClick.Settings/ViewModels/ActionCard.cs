using ConvenientRightClick.Core;

namespace ConvenientRightClick.Settings;

/// <summary>功能卡片：描述一个扇区的绑定状态，供列表与拖拽绑定使用。</summary>
public sealed class ActionCard : ObservableObject
{
    private int _index;
    private bool _isSelected;
    private string _title = string.Empty;
    private string _glyph = string.Empty;
    private string _summary = string.Empty;
    private ActionConfig _action = ActionConfig.Empty();
    private double _weight = 1.0;
    private bool _weightEnabled;

    /// <summary>权重被修改时的回调（由 ViewModel 注入，用于写回配置并刷新预览）。</summary>
    public Action<double>? WeightCommitted { get; set; }

    /// <summary>扇区角度占比权重。仅在「按权重自定义角度占比」开启时生效。
    /// 角度按各段权重成比例分配：某段角度 = 360° × 该段权重 / 权重之和。
    /// 所有段权重相同时各段角度相等，因此**默认全为 1 时勾选开关看不出任何区别**。</summary>
    public double Weight
    {
        get => _weight;
        set
        {
            double v = Math.Clamp(double.IsNaN(value) ? 1.0 : value, 0.1, 10.0);
            if (Set(ref _weight, v)) WeightCommitted?.Invoke(v);
        }
    }

    /// <summary>权重输入框是否可用（由「按权重自定义角度占比」开关控制）。</summary>
    public bool WeightEnabled
    {
        get => _weightEnabled;
        set => Set(ref _weightEnabled, value);
    }

    /// <summary>该卡片对应的扇区序号，从 1 开始显示。</summary>
    public int Number => _index + 1;

    /// <summary>扇区索引，从 0 开始。</summary>
    public int Index
    {
        get => _index;
        set
        {
            if (Set(ref _index, value)) Raise(nameof(Number));
        }
    }

    /// <summary>该卡片是否被选中，用于高亮当前编辑目标。</summary>
    public bool IsSelected
    {
        get => _isSelected;
        set => Set(ref _isSelected, value);
    }

    private bool _isDropTarget;

    /// <summary>拖动中的预设正悬停在这张卡片上（用于高亮落点）。</summary>
    public bool IsDropTarget
    {
        get => _isDropTarget;
        set => Set(ref _isDropTarget, value);
    }

    /// <summary>卡片标题。</summary>
    public string Title
    {
        get => _title;
        set => Set(ref _title, value);
    }

    /// <summary>卡片图标字符。</summary>
    public string Glyph
    {
        get => _glyph;
        set => Set(ref _glyph, value);
    }

    /// <summary>卡片副标题，说明动作类型与参数。</summary>
    public string Summary
    {
        get => _summary;
        set => Set(ref _summary, value);
    }

    /// <summary>绑定的动作配置，赋值后自动刷新标题与副标题。</summary>
    public ActionConfig Action
    {
        get => _action;
        set
        {
            _action = value;
            Title = value.ResolveTitle();
            Glyph = value.Glyph;
            Summary = Describe(value);
            Raise();
        }
    }

    /// <summary>生成动作的可读描述，用于卡片副标题。</summary>
    public static string Describe(ActionConfig action)                          // 生成动作可读描述 //
    {
        return action.Kind switch
        {
            ActionKind.Hotkey => string.IsNullOrWhiteSpace(action.Hotkey) ? "快捷键 未设置" : "快捷键 " + action.Hotkey,
            ActionKind.Launch => "程序 " + Shorten(action.Target),
            ActionKind.RunFile => "运行 " + (string.IsNullOrWhiteSpace(action.Target) ? "未选择文件" : Shorten(action.Target)),
            ActionKind.NewFile => "新建文件 " + NewFileNaming.CandidateName(action.Suffix, 0),
            ActionKind.CloseRuntime => "关闭轮盘运行时",
            ActionKind.OpenPath => "路径 " + Shorten(action.Target),
            ActionKind.OpenTerminal => "打开终端",
            ActionKind.System => "系统 " + SystemTaskName(action.SystemTask),
            ActionKind.OpenSettings => "打开轮盘设置",
            ActionKind.SubMenu => "二级目录 点击查看二级扇区",
            _ => "未绑定",
        };
    }

    /// <summary>系统任务的中文名称。</summary>
    public static string SystemTaskName(SystemTask task)                        // 取得系统任务名称 //
    {
        return task switch
        {
            SystemTask.TaskManager => "任务管理器",
            SystemTask.LockScreen => "锁屏",
            SystemTask.CopyPath => "复制路径",
            SystemTask.NewFolder => "新建文件夹",
            SystemTask.OpenTerminalHere => "此目录打开终端",
            SystemTask.ShowDesktop => "显示桌面",
            SystemTask.OpenSystemSettings => "系统设置",
            _ => "无",
        };
    }

    /// <summary>截断过长的路径文本，保留尾部以便辨识。</summary>
    private static string Shorten(string text)                                  // 截断过长路径文本 //
    {
        if (string.IsNullOrWhiteSpace(text)) return "未指定";
        return text.Length <= 34 ? text : "…" + text[^32..];
    }
}
