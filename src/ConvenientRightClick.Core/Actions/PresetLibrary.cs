namespace ConvenientRightClick.Core;

/// <summary>预设功能库条目，供设置界面一键放置到扇区。</summary>
public sealed class PresetAction
{
    /// <summary>预设名称，直接作为扇区标题。</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>图标字符。</summary>
    public string Glyph { get; init; } = string.Empty;

    /// <summary>该预设对应的动作模板。</summary>
    public ActionConfig Action { get; init; } = ActionConfig.Empty();

    /// <summary>创建该预设的动作副本，避免多处共享同一实例。</summary>
    public ActionConfig CreateAction() => Action.Clone();
}

/// <summary>内置常用动作库，设置界面从这里取用，用户无需手填参数。</summary>
public static class PresetLibrary
{
    /// <summary>返回内置预设动作清单。</summary>
    public static IReadOnlyList<PresetAction> All { get; } = Build();           // 返回内置预设清单 //

    /// <summary>构造内置预设清单。</summary>
    private static PresetAction[] Build()                                       // 构造内置预设清单 //
    {
        return new[]
        {
            // 自定义快捷键放第一位：它是唯一「必须自己配」的通用动作，
            // 排在后面时第一屏看不到，用户会以为预设库里根本没有快捷键这个功能。
            // 扇区标题就是录下来的组合（Ctrl+Shift+K 之类），所以标题必须动态算。
            MakeDynamic("自定义快捷键", "⌨", new ActionConfig { Kind = ActionKind.Hotkey }),

            // 二级扇区：拖到扇区后该扇区变成容器，指向它时以它的中心线为轴向外展开一圈。
            // 它自己不执行动作，所以不放在「动态标题」那一组。
            Make("二级扇区", "▸", new ActionConfig { Kind = ActionKind.SubMenu }),

            Make("新建文件夹", "＋", new ActionConfig { Kind = ActionKind.System, SystemTask = SystemTask.NewFolder }),
            Make("在终端中打开", ">_", new ActionConfig { Kind = ActionKind.System, SystemTask = SystemTask.OpenTerminalHere }),
            Make("复制路径", "⧉", new ActionConfig { Kind = ActionKind.System, SystemTask = SystemTask.CopyPath }),
            Make("任务管理器", "☰", new ActionConfig { Kind = ActionKind.System, SystemTask = SystemTask.TaskManager }),
            Make("锁屏", "🔒", new ActionConfig { Kind = ActionKind.System, SystemTask = SystemTask.LockScreen }),
            Make("显示桌面", "▭", new ActionConfig { Kind = ActionKind.System, SystemTask = SystemTask.ShowDesktop }),
            Make("系统设置", "⚙", new ActionConfig { Kind = ActionKind.System, SystemTask = SystemTask.OpenSystemSettings }),
            Make("轮盘设置", "◉", new ActionConfig { Kind = ActionKind.OpenSettings }),

            // 带参数的四项：标题不写死，由 ResolveTitle 按参数算（后缀 / 文件名 / 文件夹名）。
            MakeDynamic("新建文件", "▤", new ActionConfig { Kind = ActionKind.NewFile, Suffix = ".txt" }),
            MakeDynamic("运行文件", "▶", new ActionConfig { Kind = ActionKind.RunFile }),
            Make("关闭轮盘", "⏻", new ActionConfig { Kind = ActionKind.CloseRuntime }),
            MakeDynamic("打开文件夹", "🗀", new ActionConfig { Kind = ActionKind.OpenPath }),

            Make("复制", "C", new ActionConfig { Kind = ActionKind.Hotkey, Hotkey = "Ctrl+C" }),
            Make("粘贴", "V", new ActionConfig { Kind = ActionKind.Hotkey, Hotkey = "Ctrl+V" }),
            Make("剪切", "X", new ActionConfig { Kind = ActionKind.Hotkey, Hotkey = "Ctrl+X" }),
            Make("撤销", "↶", new ActionConfig { Kind = ActionKind.Hotkey, Hotkey = "Ctrl+Z" }),
            Make("全选", "A", new ActionConfig { Kind = ActionKind.Hotkey, Hotkey = "Ctrl+A" }),
            Make("关闭窗口", "✕", new ActionConfig { Kind = ActionKind.Hotkey, Hotkey = "Alt+F4" }),
            Make("资源管理器", "🗀", new ActionConfig { Kind = ActionKind.Launch, Target = "explorer.exe" }),
            Make("记事本", "✎", new ActionConfig { Kind = ActionKind.Launch, Target = "notepad.exe" }),
            Make("计算器", "=", new ActionConfig { Kind = ActionKind.Launch, Target = "calc.exe" }),
            Make("画图", "🖌", new ActionConfig { Kind = ActionKind.Launch, Target = "mspaint.exe" }),
            // 「桌面」这一条**删掉**了：它原来是「用资源管理器打开桌面文件夹」，
            // 而同一个库里还有「显示桌面」（最小化全部窗口）。两个名字几乎一样的条目
            // 做的是完全不同的事，用起来必然混 —— 实测用户就绑错成了打开资源管理器。
            // 「桌面」这个功能的含义只能是**看桌面**，那条由「显示桌面」承担。
            Make("下载", "⤓", new ActionConfig { Kind = ActionKind.OpenPath, Target = "%USERPROFILE%\\Downloads" }),
        };
    }

    /// <summary>构造单条预设，自动把名称写入动作标题。</summary>
    private static PresetAction Make(string name, string glyph, ActionConfig action)   // 构造单条预设 //
    {
        action.Title = name;
        action.Glyph = glyph;
        return new PresetAction { Name = name, Glyph = glyph, Action = action };
    }

    /// <summary>构造**标题动态**的预设：不写死 Title，让 ResolveTitle 按参数算
    /// （新建文件要带后缀、运行文件要带文件名、打开文件夹要带末级文件夹名）。
    /// 预设列表里显示的名称仍用 <paramref name="name"/>。</summary>
    private static PresetAction MakeDynamic(string name, string glyph, ActionConfig action)   // 构造动态标题预设 //
    {
        action.Title = string.Empty;
        action.Glyph = glyph;
        return new PresetAction { Name = name, Glyph = glyph, Action = action };
    }
}
