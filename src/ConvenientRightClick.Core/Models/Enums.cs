namespace ConvenientRightClick.Core;

/// <summary>图层材质：决定「这一层画什么」。不透明度由各层自己的滑块控制，与材质正交。</summary>
public enum WheelMaterial
{
    /// <summary>系统亚克力。**本项目的浮层窗口是分层窗口（AllowsTransparency=true），
    /// DWM 系统背景材质在该架构上不可能生效**（实测调用返回失败并残留方块背景），
    /// 因此渲染时等同 <see cref="Blur"/>。保留该值只为兼容旧配置里写下的 0。</summary>
    Acrylic = 0,

    /// <summary>纯色层：用该层自己的颜色填充。</summary>
    Solid = 1,

    /// <summary>不绘制该层。</summary>
    None = 2,

    /// <summary>自绘毛玻璃：抓取该层背后画面的模糊副本，按固定权重混入层颜色，
    /// 再整体按该层不透明度合成。不依赖任何系统 API，因此任何 Windows 版本都能用。</summary>
    Blur = 3,
}

/// <summary>扇区功能的类型，决定动作执行器走哪条分支。</summary>
public enum ActionKind
{
    /// <summary>空扇区，不绑定任何功能。</summary>
    None = 0,

    /// <summary>发送组合快捷键，例如 Ctrl+C。</summary>
    Hotkey = 1,

    /// <summary>启动可执行程序，可带命令行参数。</summary>
    Launch = 2,

    /// <summary>用系统默认方式打开路径、文件或网址。</summary>
    OpenPath = 3,

    /// <summary>在指定目录打开终端。</summary>
    OpenTerminal = 4,

    /// <summary>执行系统动作，例如任务管理器、锁屏、复制路径。</summary>
    System = 5,

    /// <summary>打开轮盘设置主界面。</summary>
    OpenSettings = 6,

    // 值 7 曾是 SystemTask —— 与 System 完全等价、且从来没有产生它的预设，
    // 属于遗留重复值，已删除。**7 不再复用**：旧配置里若出现 7，
    // WheelConfig.Normalize() 会把它归一化成 System，而不是让它变成别的动作。

    /// <summary>在当前位置新建一个带指定后缀的空文件（名字 new_document，重名自动加序号）。
    /// 后缀存在 <see cref="ActionConfig.Suffix"/>。</summary>
    NewFile = 8,

    /// <summary>运行指定文件（路径存在 <see cref="ActionConfig.Target"/>）。
    /// 执行方式与 Launch 相同，单独成一种只为扇区文案规则明确。</summary>
    RunFile = 9,

    /// <summary>关闭轮盘运行时（ConvenientRightClick.Runtime.exe）。</summary>
    CloseRuntime = 10,

    /// <summary>二级目录：本扇区自己不执行动作，指向它时以它的中心线为轴向外展开一圈二级扇区。
    /// 二级扇区的绑定与几何存在 <see cref="SegmentConfig.SubMenu"/>。</summary>
    SubMenu = 11,
}

/// <summary>扇区布局方式。</summary>
public enum SegmentLayout
{
    /// <summary>按扇区数量等分圆周。</summary>
    Equal = 0,

    /// <summary>按每个扇区的权重自定义角度占比。</summary>
    Weighted = 1,
}

/// <summary>系统预定义动作，供托盘与预设功能库使用。</summary>
public enum SystemTask
{
    /// <summary>无系统动作。</summary>
    None = 0,

    /// <summary>打开任务管理器。</summary>
    TaskManager = 1,

    /// <summary>锁定当前会话。</summary>
    LockScreen = 2,

    /// <summary>复制当前资源管理器路径到剪贴板。</summary>
    CopyPath = 3,

    /// <summary>在当前位置新建文件夹。</summary>
    NewFolder = 4,

    /// <summary>打开当前目录的终端。</summary>
    OpenTerminalHere = 5,

    /// <summary>显示桌面。</summary>
    ShowDesktop = 6,

    /// <summary>打开系统设置。</summary>
    OpenSystemSettings = 7,
}
