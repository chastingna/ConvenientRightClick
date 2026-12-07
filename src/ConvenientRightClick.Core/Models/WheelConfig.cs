using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json.Serialization;

namespace ConvenientRightClick.Core;

/// <summary>轮盘总配置，是设置程序与运行时之间唯一交换的完整状态。</summary>
public sealed class WheelConfig : INotifyPropertyChanged
{
    private int _version = 1;
    private WheelStyleConfig _style = new();
    private SegmentLayout _layout = SegmentLayout.Equal;
    private double _startAngle = -90;
    private List<SegmentConfig> _segments = new();
    private double _triggerRadius = 12;
    private double? _selectInnerRadius;          // null = 跟随 Style.InnerRadius
    private double? _selectOuterRadius;          // null = 跟随 Style.OuterRadius
    private bool _scopeDesktop = true;
    private WheelBackgroundMode _backgroundMode = WheelBackgroundMode.Whole;
    private bool _scopeExplorer = true;
    private bool _showTrayIcon = true;
    private bool _suppressMoveWhileHeld;
    private WheelLayoutKind _layoutKind = WheelLayoutKind.Annular;
    private double _arcStartAngle = -150;
    private double _arcSweepAngle = 120;
    private bool _arcUseInnerDeadZone = true;
    private SegmentStyleKind _segmentStyleKind = SegmentStyleKind.Uniform;
    private HitAreaMode _hitAreaMode = HitAreaMode.Sector;

    /// <summary>属性变更事件，供设置界面绑定后即时刷新预览。</summary>
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>赋值并在值变化时触发通知。</summary>
    private void Set<T>(ref T field, T value, [CallerMemberName] string? name = null)   // 赋值并通知变更 //
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    }

    /// <summary>配置结构版本号，用于后续配置迁移。</summary>
    [JsonPropertyName("version")]
    public int Version
    {
        get => _version;
        set => Set(ref _version, value);
    }

    /// <summary>轮盘外观与几何参数。</summary>
    [JsonPropertyName("style")]
    public WheelStyleConfig Style
    {
        // 反序列化时 `"style": null` 会让后面每一处 Style.Normalize / Style.OuterRadius
        // 都抛 NRE，而 ConfigStore.Load 的 catch 会把整份配置当损坏、退回出厂默认值
        // —— 用户看到的是「我的设置全没了」。存取两端都兜住，让这个字段永不为 null。
        get => _style ??= new WheelStyleConfig();
        set => Set(ref _style, value ?? new WheelStyleConfig());
    }

    /// <summary>扇区布局方式：等分或按权重自定义。</summary>
    [JsonPropertyName("layout")]
    public SegmentLayout Layout
    {
        get => _layout;
        set => Set(ref _layout, value);
    }

    /// <summary>起始扇区的中心角度（度），-90 表示第一个扇区朝向正上方。</summary>
    [JsonPropertyName("startAngle")]
    public double StartAngle
    {
        get => _startAngle;
        set => Set(ref _startAngle, value);
    }

    /// <summary>扇区列表，元素个数即扇区数量。</summary>
    [JsonPropertyName("segments")]
    public List<SegmentConfig> Segments
    {
        // 同 Style：`"segments": null` 会让 Segments.Count 直接抛 NRE。
        get => _segments ??= new List<SegmentConfig>();
        set => Set(ref _segments, value ?? new List<SegmentConfig>());
    }

    /// <summary>轮盘布局种类：完整圆环或部分圆弧。</summary>
    [JsonPropertyName("layoutKind")]
    public WheelLayoutKind LayoutKind
    {
        get => _layoutKind;
        set => Set(ref _layoutKind, value);
    }

    /// <summary>部分圆弧布局的起始角（度），仅在 LayoutKind 为 Arc 时生效。</summary>
    [JsonPropertyName("arcStartAngle")]
    public double ArcStartAngle
    {
        get => _arcStartAngle;
        set => Set(ref _arcStartAngle, value);
    }

    /// <summary>部分圆弧布局的总扫过角（度），仅在 LayoutKind 为 Arc 时生效。</summary>
    [JsonPropertyName("arcSweepAngle")]
    public double ArcSweepAngle
    {
        get => _arcSweepAngle;
        set => Set(ref _arcSweepAngle, value);
    }

    /// <summary>部分圆弧是否保留内圈死区；false 时从圆心起成为完整扇形。</summary>
    [JsonPropertyName("arcUseInnerDeadZone")]
    public bool ArcUseInnerDeadZone
    {
        get => _arcUseInnerDeadZone;
        set => Set(ref _arcUseInnerDeadZone, value);
    }

    /// <summary>扇区配色方案：统一或相邻交替。</summary>
    [JsonPropertyName("segmentStyleKind")]
    public SegmentStyleKind SegmentStyleKind
    {
        get => _segmentStyleKind;
        set => Set(ref _segmentStyleKind, value);
    }

    /// <summary>命中判定区与 UI 形状的绑定方式：
    /// Sector 为完整扇区（保证至少包含 UI），FollowVisual 贴合绘制轮廓。</summary>
    [JsonPropertyName("hitAreaMode")]
    public HitAreaMode HitAreaMode
    {
        get => _hitAreaMode;
        set => Set(ref _hitAreaMode, value);
    }

    /// <summary>右键拖动触发阈值（像素），采样结论 12px 能清晰区分点击与拖动。
    /// 它同时是「触发区」的内边界：小于它视为点击，轮盘不出现。</summary>
    [JsonPropertyName("triggerRadius")]
    public double TriggerRadius
    {
        get => _triggerRadius;
        set => Set(ref _triggerRadius, value);
    }

    /// <summary>选中区的内边界半径（像素）：进入它以内就不选中任何扇区。
    ///
    /// 三个区域的内边界互不相同，这是刻意的：
    ///   · 扇形 UI / 底衬 —— 从 <see cref="WheelStyleConfig.InnerRadius"/> 开始绘制；
    ///   · 触发区      —— 从 <see cref="TriggerRadius"/> 开始（小于它视为点击）；
    ///   · 选中区      —— 从本值开始（小于它不选中，大于它才高亮 / 突出）。
    /// 三者共享**同一个外边界** = <see cref="WheelStyleConfig.OuterRadius"/>，
    /// 超出外边界一律不选中。
    ///
    /// null 表示「跟随内圈半径」，这样旧配置里没有这个键时行为与从前完全一致。</summary>
    [JsonPropertyName("selectInnerRadius")]
    public double? SelectInnerRadius
    {
        get => _selectInnerRadius;
        set => Set(ref _selectInnerRadius, value);
    }

    /// <summary>实际生效的选中区内边界：未显式设置时跟随绘制内圈半径。</summary>
    [JsonIgnore]
    public double EffectiveSelectInnerRadius
        => _selectInnerRadius is > 0 ? _selectInnerRadius.Value : Style.InnerRadius;

    /// <summary>选中区的外边界半径（像素）。
    ///
    /// 允许**大于**外圈半径：绘制出来的扇形在选中时还会向外长一截（选中突出），
    /// 把选中外边界放到更长处，光标落在「已经长出来、肉眼看着还在扇区里」的那一圈时
    /// 才不会反而丢掉选中。下限是当前外圈半径（选中区至少要覆盖整个轮盘），
    /// 上限与「外圈半径」滑块的上限相同。
    ///
    /// null 表示「跟随外圈半径」，旧配置的行为与从前完全一致。</summary>
    [JsonPropertyName("selectOuterRadius")]
    public double? SelectOuterRadius
    {
        get => _selectOuterRadius;
        set => Set(ref _selectOuterRadius, value);
    }

    /// <summary>实际生效的选中区外边界：未显式设置时跟随绘制外圈半径。</summary>
    [JsonIgnore]
    public double EffectiveSelectOuterRadius
        => _selectOuterRadius is > 0 ? _selectOuterRadius.Value : Style.OuterRadius;

    /// <summary>外圈半径滑块的上限，同时也是选中外半径的上限。</summary>
    public const double MaxOuterRadius = 420;

    /// <summary>背景模式：整盘一张，还是逐功能区各一张。两者**互斥**。</summary>
    [JsonPropertyName("backgroundMode")]
    public WheelBackgroundMode BackgroundMode
    {
        get => _backgroundMode;
        set => Set(ref _backgroundMode, value);
    }

    /// <summary>整盘背景图（铺在底衬位置）。仅在 <see cref="BackgroundMode"/> 为 Whole 时渲染。</summary>
    [JsonPropertyName("wheelBackground")]
    public BackgroundImageConfig? WheelBackground { get; set; }

    /// <summary>设置界面自身的背景图。</summary>
    [JsonPropertyName("settingsBackground")]
    public BackgroundImageConfig? SettingsBackground { get; set; }

    /// <summary>生效作用域：桌面。</summary>
    [JsonPropertyName("scopeDesktop")]
    public bool ScopeDesktop
    {
        get => _scopeDesktop;
        set => Set(ref _scopeDesktop, value);
    }

    /// <summary>生效作用域：文件资源管理器窗口。</summary>
    [JsonPropertyName("scopeExplorer")]
    public bool ScopeExplorer
    {
        get => _scopeExplorer;
        set => Set(ref _scopeExplorer, value);
    }

    /// <summary>是否显示托盘图标。</summary>
    [JsonPropertyName("showTrayIcon")]
    public bool ShowTrayIcon
    {
        get => _showTrayIcon;
        set => Set(ref _showTrayIcon, value);
    }

    /// <summary>按住右键期间是否吞掉全部移动消息。
    /// true  = 更激进地阻止蓝框，但光标会失去重绘而「冻住」（实测确认），
    ///         只适合确认蓝框来自移动消息的环境。
    /// false = 仅在越过触发阈值前吞掉移动消息，轮盘出现后放行，光标正常跟随。
    ///         蓝框起点是「按下」，按下已被吞，因此放行移动通常仍不会出现框。</summary>
    [JsonPropertyName("suppressMoveWhileHeld")]
    public bool SuppressMoveWhileHeld
    {
        get => _suppressMoveWhileHeld;
        set => Set(ref _suppressMoveWhileHeld, value);
    }

    /// <summary>扇区数量上限。</summary>
    public const int MaxSegments = 12;

    /// <summary>扇区数量下限。</summary>
    public const int MinSegments = 1;

    /// <summary>创建**出厂默认配置**：数值取自开发期最终调好的那一组参数，
    /// 但**功能区一律留空** —— 出厂状态不含任何预设绑定、也不含任何背景图。
    ///
    /// 为什么默认是空功能区（2026-09-22 定版要求）：
    /// 出厂配置里塞进「新建文件夹 / 复制路径 / 锁屏」这类绑定，等于替用户做了选择，
    /// 而且会和用户自己拖上去的功能混在一起分不清哪些是自带的。
    /// 现在出厂就是一张干净的轮盘，绑定全靠用户自己拖预设 —— 预设功能库里
    /// 那二十多条随时可用，拖一下的事。
    ///
    /// 注意「恢复默认」走的也是本方法，所以它同样会清空功能区。</summary>
    public static WheelConfig CreateDefault()
    {
        var cfg = new WheelConfig
        {
            Version = 1,
            StartAngle = -90,
            TriggerRadius = 25,
            SelectInnerRadius = 54,
            SelectOuterRadius = 339,
            BackgroundMode = WheelBackgroundMode.PerSegment,
            ArcStartAngle = -150,
            ArcSweepAngle = 120,
            ArcUseInnerDeadZone = true,
            LayoutKind = WheelLayoutKind.Annular,
            SegmentStyleKind = SegmentStyleKind.Uniform,
            HitAreaMode = HitAreaMode.Sector,
            Layout = SegmentLayout.Equal,
            ScopeDesktop = true,
            ScopeExplorer = true,
            ShowTrayIcon = true,
            SuppressMoveWhileHeld = false,
        };

        var style = cfg.Style;
        style.BackdropMaterial = WheelMaterial.Solid;
        style.SegmentMaterial = WheelMaterial.Solid;
        style.Opacity = 0.7;
        style.BackdropOpacity = 0.14;
        style.PrimaryColor = new ArgbColor(255, 38, 44, 58);
        style.HighlightColor = new ArgbColor(255, 64, 156, 255);
        style.TextColor = new ArgbColor(255, 240, 244, 250);
        style.OuterRadius = 167;
        style.InnerRadius = 59;
        style.StrokeWidth = 1;
        style.SelectGrowRatio = 0.05;
        style.SelectOpacity = 0.7;
        style.FadeInMs = 258;
        style.SelectTransitionMs = 286;
        style.GapDegrees = 2.7816513761467885;
        style.HideTextAboveSegments = 9;
        style.DefaultCorners.All = CornerRadius.FromAngle(19.958);

        cfg.SetSegmentCount(6);
        style.Normalize();
        cfg.Normalize();
        return cfg;
    }

    /// <summary>创建该配置的深拷贝，用于草稿编辑与快照比较。</summary>
    public WheelConfig Clone()
    {
        var copy = new WheelConfig
        {
            Version = Version,
            Style = Style.Clone(),
            Layout = Layout,
            StartAngle = StartAngle,
            TriggerRadius = TriggerRadius,
            SelectInnerRadius = SelectInnerRadius,
            SelectOuterRadius = SelectOuterRadius,
            ScopeDesktop = ScopeDesktop,
            BackgroundMode = BackgroundMode,
            WheelBackground = WheelBackground?.Clone(),
            SettingsBackground = SettingsBackground?.Clone(),
            ScopeExplorer = ScopeExplorer,
            ShowTrayIcon = ShowTrayIcon,
            SuppressMoveWhileHeld = SuppressMoveWhileHeld,
            LayoutKind = LayoutKind,
            ArcStartAngle = ArcStartAngle,
            ArcSweepAngle = ArcSweepAngle,
            ArcUseInnerDeadZone = ArcUseInnerDeadZone,
            SegmentStyleKind = SegmentStyleKind,
            HitAreaMode = HitAreaMode,
            Segments = new List<SegmentConfig>(Segments.Count),
        };
        foreach (var seg in Segments) copy.Segments.Add(seg.Clone());
        return copy;
    }

    /// <summary>把扇区数量调整到指定值，新增扇区为空动作，多余扇区被截断。</summary>
    public void SetSegmentCount(int count)                                // 增减扇区并保持配置合法 //
    {
        count = Math.Clamp(count, MinSegments, MaxSegments);
        while (Segments.Count < count) Segments.Add(new SegmentConfig());
        while (Segments.Count > count) Segments.RemoveAt(Segments.Count - 1);
    }

    /// <summary>把全部参数收敛到合法区间，读盘与界面提交后都必须调用。
    /// px 类参数一律取整（详见 <see cref="WheelStyleConfig.Normalize"/>）。
    /// **返回是否真的改动过**，调用方据此决定要不要把结果写回磁盘。</summary>
    public bool Normalize()                                               // 收敛全部参数到合法区间 //
    {
        // 数组里出现 null 元素（手改文件、旧版本写坏的配置）时，下面每一处
        // seg.Normalize() / seg.Action 都会抛 NRE，整份配置就被当成损坏了。
        // 就地补成空扇区，并让调用方把修好的结果写回磁盘 —— 自愈而不是丢弃。
        bool repaired = false;
        for (int i = 0; i < Segments.Count; i++)
        {
            if (Segments[i] is null)
            {
                Segments[i] = new SegmentConfig();
                repaired = true;
            }
        }

        bool changed = Style.Normalize() || repaired;

        double oldTrigger = TriggerRadius;
        var oldInner = _selectInnerRadius;
        var oldOuter = _selectOuterRadius;
        double oldSweep = ArcSweepAngle;

        TriggerRadius = Math.Round(Math.Clamp(TriggerRadius, 4, 40));
        // 选中内边界必须严格大于触发半径（否则触发区内就会开始选中），且不超过外半径。
        if (_selectInnerRadius is > 0)
        {
            double min = TriggerRadius + 1;
            double max = Math.Max(min, Style.OuterRadius);
            _selectInnerRadius = Math.Round(Math.Clamp(_selectInnerRadius.Value, min, max));
        }
        // 选中外边界不得小于外圈半径（选中区至少要覆盖整个轮盘），也不得超过滑块上限。
        if (_selectOuterRadius is > 0)
        {
            double min = Style.OuterRadius;
            double max = Math.Max(min, MaxOuterRadius);
            _selectOuterRadius = Math.Round(Math.Clamp(_selectOuterRadius.Value, min, max));
        }
        ArcSweepAngle = Math.Clamp(ArcSweepAngle, 10, 360);
        SetSegmentCount(Segments.Count);
        foreach (var seg in Segments)
        {
            if (seg.Weight <= 0 || double.IsNaN(seg.Weight)) seg.Weight = 1.0;

            // 遗留值迁移：kind=7 曾经是与 System 等价的 SystemTask，该枚举值已删除。
            // 旧配置里若出现 7，必须显式归一化成 System —— 否则它会落到 NewFile(8) 前面
            // 的未知分支上，动作直接失效。
            if ((int)seg.Action.Kind == 7)
            {
                seg.Action.Kind = ActionKind.System;
                changed = true;
            }

            // 语义修正：指向「桌面文件夹」的 OpenPath 一律改成「显示桌面」。
            //
            // 起因：预设库里曾经同时有「桌面」（用资源管理器打开桌面文件夹）和
            // 「显示桌面」（最小化全部窗口）—— 两个名字几乎一样的条目做完全不同的事，
            // 实测用户就把扇区绑成了"打开桌面资源管理器"，而他想要的显然是**看桌面**。
            // 预设库里那一条已经删掉，这里把已经绑进配置的也一并纠正过来。
            if (seg.Action.Kind == ActionKind.OpenPath && IsDesktopFolder(seg.Action.Target))
            {
                seg.Action.Kind = ActionKind.System;
                seg.Action.SystemTask = SystemTask.ShowDesktop;
                if (string.IsNullOrWhiteSpace(seg.Action.Title)) seg.Action.Title = "显示桌面";
                changed = true;
            }

            // 二级目录：几何参数与动作数量都要收敛。
            // 「二级内圈不得小于一级外圈」在这里落地 —— 一级外圈刚被 Style.Normalize 调过，
            // 所以顺序不能与上面互换。
            if (seg.Action.Kind == ActionKind.SubMenu && seg.SubMenu is { } sub)
            {
                if (sub.Normalize(this)) changed = true;
            }
        }

        if (oldTrigger != TriggerRadius || oldInner != _selectInnerRadius
            || oldOuter != _selectOuterRadius || oldSweep != ArcSweepAngle)
        {
            changed = true;
        }
        return changed;
    }

    /// <summary>判断一个路径是否算「桌面」文件夹。环境变量先展开再比，大小写不敏感。
    ///
    /// 要认两种：**真实的桌面目录**与 **`%USERPROFILE%\Desktop`**。
    /// 桌面是可以被重定向的（实测有机器把桌面挪到了 D 盘），
    /// 这时两者并不是同一个路径，而预设库里写的恰恰是后者 ——
    /// 只认前者会漏掉迁移，只认后者会认错地方。</summary>
    private static bool IsDesktopFolder(string? target)                         // 是否是桌面文件夹 //
    {
        if (string.IsNullOrWhiteSpace(target)) return false;

        string expand(string s)
        {
            try { return Environment.ExpandEnvironmentVariables(s).Trim().TrimEnd('\\', '/'); }
            catch (Exception) { return s.Trim().TrimEnd('\\', '/'); }
        }

        string path = expand(target);
        if (path.Length == 0) return false;

        string real = expand(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
        string conventional = expand(@"%USERPROFILE%\Desktop");
        return string.Equals(path, real, StringComparison.OrdinalIgnoreCase)
            || string.Equals(path, conventional, StringComparison.OrdinalIgnoreCase);
    }
}
