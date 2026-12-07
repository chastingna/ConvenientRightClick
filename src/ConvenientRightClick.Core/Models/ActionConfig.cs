using System.Text.Json.Serialization;

namespace ConvenientRightClick.Core;

/// <summary>单个扇区绑定的动作配置，是配置文件中唯一描述"做什么"的模型。</summary>
public sealed class ActionConfig
{
    /// <summary>动作类型，决定执行器分支。</summary>
    [JsonPropertyName("kind")]
    public ActionKind Kind { get; set; } = ActionKind.None;

    /// <summary>扇区上显示的短标题，为空时由执行器推导。</summary>
    [JsonPropertyName("title")]
    public string Title { get; set; } = string.Empty;

    /// <summary>快捷键文本，格式如 Ctrl+Shift+Esc。</summary>
    [JsonPropertyName("hotkey")]
    public string Hotkey { get; set; } = string.Empty;

    /// <summary>目标路径、网址或程序路径。</summary>
    [JsonPropertyName("target")]
    public string Target { get; set; } = string.Empty;

    /// <summary>启动程序时附加的命令行参数。</summary>
    [JsonPropertyName("arguments")]
    public string Arguments { get; set; } = string.Empty;

    /// <summary>系统预定义动作标识。</summary>
    [JsonPropertyName("systemTask")]
    public SystemTask SystemTask { get; set; } = SystemTask.None;

    /// <summary>图标文本，取一个字符或 Emoji 作为扇区图形标识。</summary>
    [JsonPropertyName("glyph")]
    public string Glyph { get; set; } = string.Empty;

    /// <summary>「新建文件」的文件后缀，形如 <c>.txt</c>。
    /// 输入 <c>txt</c> 或 <c>.txt</c> 都接受：文件名保证恰好一个前导点，
    /// 扇区文案里则去掉前导点（<c>.txt</c> → 新建txt文件）。</summary>
    [JsonPropertyName("suffix")]
    public string Suffix { get; set; } = ".txt";

    /// <summary>判断该动作是否有实际内容，空动作不参与渲染高亮。</summary>
    [JsonIgnore]
    public bool HasContent => Kind != ActionKind.None && !string.IsNullOrWhiteSpace(ResolveTitle());

    /// <summary>取得用于显示与提示的标题，缺省时按动作类型给出兜底文本。</summary>
    public string ResolveTitle()
    {
        if (!string.IsNullOrWhiteSpace(Title)) return Title;
        return Kind switch
        {
            ActionKind.Hotkey => Hotkey,
            ActionKind.Launch => System.IO.Path.GetFileNameWithoutExtension(Target),
            ActionKind.RunFile => RunFileTitle(Target),
            ActionKind.NewFile => "新建" + NewFileNaming.DisplaySuffix(Suffix) + "文件",
            ActionKind.CloseRuntime => "关闭轮盘",
            ActionKind.OpenPath => OpenPathTitle(Target),
            ActionKind.OpenTerminal => "终端",
            ActionKind.System => SystemTask.ToString(),
            ActionKind.OpenSettings => "轮盘设置",
            ActionKind.SubMenu => "二级目录",
            _ => string.Empty,
        };
    }

    /// <summary>「运行文件」的扇区文案：运行 + 文件名（含后缀）。</summary>
    private static string RunFileTitle(string target)                           // 运行文件的扇区文案 //
    {
        string name = System.IO.Path.GetFileName(target);
        return string.IsNullOrWhiteSpace(name) ? "运行文件" : "运行" + name;
    }

    /// <summary>「打开文件夹」的扇区文案：只取最后一个文件夹名，过长由渲染层省略。</summary>
    private static string OpenPathTitle(string target)                          // 打开文件夹的扇区文案 //
        => string.IsNullOrWhiteSpace(target) ? "打开文件夹" : LastSegment(target);

    /// <summary>取路径的末级名称；根路径（如 <c>C:\</c>）退化为根本身。</summary>
    public static string LastSegment(string path)                               // 取路径末级名称 //
    {
        if (string.IsNullOrWhiteSpace(path)) return string.Empty;
        string trimmed = path.Trim().Trim('"')
            .TrimEnd(System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar);
        string name = System.IO.Path.GetFileName(trimmed);
        if (!string.IsNullOrEmpty(name)) return name;
        // "C:\" 去掉尾部反斜杠后只剩 "C:"，GetFileName 给空串，这里退回根。
        return System.IO.Path.GetPathRoot(trimmed) is { Length: > 0 } root ? root : trimmed;
    }

    /// <summary>创建该动作的深拷贝，供设置界面编辑草稿使用。</summary>
    public ActionConfig Clone() => new()
    {
        Kind = Kind,
        Title = Title,
        Hotkey = Hotkey,
        Target = Target,
        Arguments = Arguments,
        SystemTask = SystemTask,
        Glyph = Glyph,
        Suffix = Suffix,
    };

    /// <summary>生成一个空动作，作为扇区默认值。</summary>
    public static ActionConfig Empty() => new();
}
