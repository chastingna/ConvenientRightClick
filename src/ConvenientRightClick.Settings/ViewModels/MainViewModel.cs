using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ConvenientRightClick.Contracts;
using ConvenientRightClick.Core;


namespace ConvenientRightClick.Settings;

/// <summary>主界面视图模型：承载轮盘样式、功能区绑定、实时预览与保存逻辑。
///
/// 按职责拆成多个 partial 文件，本文件放**共用状态、构造、配置读写、状态栏与预览动画**：
///   MainViewModel.Archive.cs / .Background.cs / .ActionParameters.cs
///   MainViewModel.Style.cs / .Segments.cs / .Settings.cs</summary>
public sealed partial class MainViewModel : ObservableObject
{
    private readonly DispatcherTimer _animation;

    private WheelConfig _config;
    private WheelVisualState _visual = new();
    private SegmentSpan[] _spans = Array.Empty<SegmentSpan>();
    private int _selectedSection;
    private int _selectedCardIndex;
    private string _statusText = string.Empty;
    private string _runtimeText = "未连接";
    private readonly AppPreferences _prefs = PreferencesStore.Load();
    private long _lastTick;
    private long _lastNotify;

    /// <summary>构造视图模型，载入配置并启动预览动画。</summary>
    public MainViewModel()                                                      // 构造主界面视图模型 //
    {
        _config = ConfigStore.Load(out bool normalized);
        _config.Normalize();

        // 旧文件名迁移：把 bg-<槽位>-<时间戳>.png 改成按形状索引派生的名字，
        // 并清掉条目里的遗留 file 字段。没有遗留时零开销。
        BackgroundStore.DebugNote = Status;
        bool migrated = BackgroundStore.MigrateNames(_config) > 0;

        // 取整结果与迁移结果必须落盘，否则界面上是整数、文件里还是 167.188，
        // 导出配置时会带着小数跑到别的机器上。
        if (normalized || migrated) ConfigStore.TrySave(_config);

        Segments = new ObservableCollection<ActionCard>();
        Presets = new ObservableCollection<PresetCard>(
            PresetLibrary.All.Select(PresetCard.From));

        SaveCommand = new RelayCommand(_ => Save());
        ResetCommand = new RelayCommand(_ => ResetToDefault());
        ResetSegmentCommand = new RelayCommand(_ => ClearSegment(SelectedCardIndex));
        ClearAllCommand = new RelayCommand(_ => ClearAllSegments());
        OpenRuntimeCommand = new RelayCommand(_ => LaunchRuntime());

        RebuildCards();
        RebuildSpans();
        RefreshBackgroundSlots();
        WatchConfig();
        // 启动时把二级面板与预览的二级展开态算一次：选中索引是默认值 0，
        // 没有任何 setter 被调用过，不主动同步的话预览不会画出二级环。
        RefreshSubMenuState();

        _animation = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(16),
        };
        _animation.Tick += OnAnimationTick;
        _lastTick = Environment.TickCount64;
        _animation.Start();
    }

    /// <summary>预览需要重绘时触发。</summary>
    public event Action? RedrawRequested;

    /// <summary>状态栏文本变化时触发。</summary>
    public event Action<string>? StatusChanged;

    /// <summary>当前配置对象，直接绑定到「轮盘样式」面板。</summary>
    public WheelConfig Config => _config;

    /// <summary>预览使用的动画状态。</summary>
    public WheelVisualState Visual => _visual;

    /// <summary>功能卡片集合，与扇区一一对应。</summary>
    public ObservableCollection<ActionCard> Segments { get; }

    /// <summary>预设功能库。</summary>
    public ObservableCollection<PresetCard> Presets { get; }

    /// <summary>保存配置到磁盘并通知运行时热重载。</summary>
    public ICommand SaveCommand { get; }

    /// <summary>恢复默认配置。</summary>
    public ICommand ResetCommand { get; }

    /// <summary>清除当前选中扇区的绑定。</summary>
    public ICommand ResetSegmentCommand { get; }

    /// <summary>清除全部扇区绑定。</summary>
    public ICommand ClearAllCommand { get; }

    /// <summary>启动运行时（若未运行）。</summary>
    public ICommand OpenRuntimeCommand { get; }

    /// <summary>左侧功能区选中项：0 为轮盘样式，1 为轮盘功能区，2 为背景。</summary>
    public int SelectedSection
    {
        get => _selectedSection;
        set
        {
            if (Set(ref _selectedSection, value))
            {
                Raise(nameof(IsStyleSection));
                Raise(nameof(IsSegmentSection));
                Raise(nameof(IsBackgroundSection));
                Raise(nameof(IsConfigSection));
                Raise(nameof(IsOptionsSection));
                // 进入背景面板时刷新各槽位状态：形状是否改过只有现算才知道。
                if (value == 2) RefreshBackgroundSlots();
                // 进入配置面板时重新读一遍存档区。
                if (value == 3) RefreshArchives();
            }
        }
    }

    /// <summary>当前是否处于「轮盘样式」功能区。</summary>
    public bool IsStyleSection => _selectedSection == 0;

    /// <summary>当前是否处于「轮盘功能区」。</summary>
    public bool IsSegmentSection => _selectedSection == 1;

    /// <summary>当前是否处于「背景」功能区。</summary>
    public bool IsBackgroundSection => _selectedSection == 2;

    /// <summary>当前是否处于「配置」功能区。</summary>
    public bool IsConfigSection => _selectedSection == 3;

    /// <summary>当前是否处于「设置」功能区。</summary>
    public bool IsOptionsSection => _selectedSection == 4;

    /// <summary>状态栏文本。</summary>
    public string StatusText
    {
        get => _statusText;
        private set => Set(ref _statusText, value);
    }

    /// <summary>运行时连接状态文本。</summary>
    public string RuntimeText
    {
        get => _runtimeText;
        private set => Set(ref _runtimeText, value);
    }

    /// <summary>重建功能卡片集合，保持与扇区数量同步。</summary>
    private void RebuildCards()                                                 // 重建功能卡片集合 //
    {
        Segments.Clear();
        for (int i = 0; i < _config.Segments.Count; i++)
        {
            int index = i;   // 闭包捕获
            Segments.Add(new ActionCard
            {
                Index = i,
                Action = _config.Segments[i].Action,
                IsSelected = i == _selectedCardIndex,
                WeightEnabled = IsWeighted,
                WeightCommitted = v => OnCardWeightChanged(index, v),
            });
            // 注意：Weight 需在 WeightCommitted 之后赋值，否则回调会写到尚未就位的索引上。
            Segments[^1].Weight = _config.Segments[i].Weight;
        }
        if (_selectedCardIndex >= Segments.Count) SelectedCardIndex = Segments.Count - 1;
    }

    /// <summary>卡片权重被修改：写回配置并刷新角度分配与预览。</summary>
    private void OnCardWeightChanged(int index, double weight)                  // 写回卡片权重 //
    {
        if (index < 0 || index >= _config.Segments.Count) return;
        _config.Segments[index].Weight = weight;
        RebuildSpans();          // 角度按权重重新分配
        MarkDirty();
        RedrawRequested?.Invoke();
        RaiseAllStyle();
    }

    /// <summary>重算分区表并复位动画状态。</summary>
    private void RebuildSpans()                                                 // 重算分区表 //
    {
        _spans = RadialGeometry.ComputeSpans(_config);
        _visual = new WheelVisualState();
        _visual.Reset(_config.Segments.Count, appear: false);
        _visual.SetRevealedImmediately();
    }

    /// <summary>同步卡片的选中高亮。</summary>
    private void SyncCardSelection()                                            // 同步卡片选中高亮 //
    {
        for (int i = 0; i < Segments.Count; i++) Segments[i].IsSelected = i == _selectedCardIndex;
    }

    /// <summary>订阅配置对象的属性变化，让预览随参数即时重绘。</summary>
    private void WatchConfig()                                                  // 订阅配置变化以即时重绘 //
    {
        _config.PropertyChanged -= OnConfigChanged;
        _config.PropertyChanged += OnConfigChanged;
        _config.Style.PropertyChanged -= OnConfigChanged;
        _config.Style.PropertyChanged += OnConfigChanged;
        // 记下当前外圈半径作为增量基准：换了一份配置之后，上一次的旧值毫无意义。
        _lastOuterRadius = _config.Style.OuterRadius;
    }

    /// <summary>配置任意字段变化时重算几何并请求重绘。</summary>
    private void OnConfigChanged(object? sender, PropertyChangedEventArgs e)     // 配置变化时请求重绘 //
    {
        // 一级外圈半径一变，所有二级扇区的内外半径跟着**同一个增量**平移：
        // 需求「一级外半径加减多少，二级内外半径同样加减多少」。
        // 记着上一次的值是因为这里只拿得到新值，增量要自己算。
        if (e.PropertyName == nameof(WheelStyleConfig.OuterRadius))
        {
            double now = _config.Style.OuterRadius;
            double delta = now - _lastOuterRadius;
            _lastOuterRadius = now;
            if (Math.Abs(delta) > 1e-9) ShiftSubRadii(delta);
        }

        // 外圈半径调小可能把选中内半径顶到外侧、或让选中外半径落到外圈以内 —— 实时收敛。
        // 环带宽度为负时会让整个轮盘都选不中，必须在改参数的那一刻就挡掉。
        if (_config.SelectInnerRadius is > 0)
        {
            double lo = _config.TriggerRadius + 1;
            double hi = Math.Max(lo, _config.Style.OuterRadius);
            double clamped = Math.Clamp(_config.SelectInnerRadius.Value, lo, hi);
            if (Math.Abs(clamped - _config.SelectInnerRadius.Value) > 1e-9)
            {
                _config.SelectInnerRadius = clamped;   // 会再次触发本方法，但第二次已合法
            }
        }
        if (_config.SelectOuterRadius is > 0)
        {
            double lo = _config.Style.OuterRadius;
            double hi = Math.Max(lo, WheelConfig.MaxOuterRadius);
            double clamped = Math.Clamp(_config.SelectOuterRadius.Value, lo, hi);
            if (Math.Abs(clamped - _config.SelectOuterRadius.Value) > 1e-9)
            {
                _config.SelectOuterRadius = clamped;   // 同上：第二次进来已合法
            }
        }
        double triggerMax = Math.Max(4, Math.Min(40, _config.EffectiveSelectInnerRadius - 1));
        if (_config.TriggerRadius > triggerMax) _config.TriggerRadius = triggerMax;

        _spans = RadialGeometry.ComputeSpans(_config);
        // 几何长度变化（扇区增减）时重建动画数组，否则保持现有进度。
        _visual.Reset(_config.Segments.Count, appear: false);

        // 形状一变，背景的指纹就可能失效 —— 只有正在看背景面板时才重算，
        // 否则每拖一下滑块都要算十几次布局。
        if (IsBackgroundSection) RefreshBackgroundSlots();

        RaiseAllStyle();
        MarkDirty();
        RedrawRequested?.Invoke();
    }

    /// <summary>上一次看到的一级外圈半径，用来算增量传给二级扇区。</summary>
    private double _lastOuterRadius;                                            // 一级外圈半径的上次值 //

    /// <summary>把一级外圈半径的增量平移给所有二级扇区。</summary>
    private void ShiftSubRadii(double delta)                                    // 把外圈增量传给二级 //
    {
        foreach (var segment in _config.Segments)
        {
            if (segment.Action.Kind != ActionKind.SubMenu) continue;
            segment.SubMenu?.ShiftRadii(delta);
        }
        if (ShowSubMenuPanel) RefreshSubMenuState();
    }

    /// <summary>广播样式相关属性的变更通知，刷新滑块的数值文本。</summary>
    private void RaiseAllStyle()                                                // 广播样式属性变更 //
    {
        foreach (var name in new[]
        {
            "OpacityText", "BackdropOpacityText", "OuterText", "InnerText", "StrokeText",
            "GrowText", "SelectOpacityText",
            "GapText", "FadeInText", "TransitionText", "PrimaryHex", "HighlightHex", "TextHex",
            "BackdropMaterialIndex", "SegmentMaterialIndex", "InnerMaximum",
            "SegmentCountText", "SegmentCount", "IsWeighted",
            "TriggerRadius", "TriggerRadiusText", "TriggerRadiusMaximum",
            "SelectInnerRadius", "SelectInnerRadiusText",
            "SelectInnerRadiusMinimum", "SelectInnerRadiusMaximum",
            "SelectOuterRadius", "SelectOuterRadiusText",
            "SelectOuterRadiusMinimum", "SelectOuterRadiusMaximum",
            "ScopeDesktop", "ScopeExplorer", "ShowTrayIcon",
            "LayoutKindIndex", "ArcSweepAngle", "ArcSweepText", "ArcStartAngle", "ArcStartText",
            "ArcUseInnerDeadZone", "IsArcLayout", "SegmentStyleIndex", "SelectedSegmentFillHex",
            "CornerAngle", "CornerAngleMax", "CornerAngleText", "CornerUnlocked", "CornerLocked",
            "CornerLockedHint",
        })
        {
            Raise(name);
        }
    }

    /// <summary>把当前参数标记为已修改，状态栏提示需要保存。</summary>
    private void MarkDirty()                                                    // 标记配置已修改 //
    {
        if (Environment.TickCount64 - _lastNotify < 400) return;
        _lastNotify = Environment.TickCount64;
        Status("参数已修改，保存后运行时生效");
    }

    /// <summary>更新状态栏文本。</summary>
    private void Status(string text)                                            // 更新状态栏文本 //
    {
        StatusText = text;
        StatusChanged?.Invoke(text);
    }

    /// <summary>启动运行时程序（若配置文件路径下存在）。</summary>
    private void LaunchRuntime()                                                // 启动运行时程序 //
    {
        if (IpcClient.IsRuntimeRunning())
        {
            Status("运行时已在运行");
            return;
        }
        try
        {
            string path = Path.Combine(AppContext.BaseDirectory, "ConvenientRightClick.Runtime.exe");
            if (!File.Exists(path))
            {
                Status("未找到 ConvenientRightClick.Runtime.exe");
                return;
            }
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = path,
                UseShellExecute = true,
            });
            Status("已启动运行时");
        }
        catch (Exception ex)
        {
            Status("启动失败：" + ex.Message);
        }
    }

    /// <summary>动画帧回调：推进选中态过渡并请求重绘。</summary>
    private void OnAnimationTick(object? sender, EventArgs e)                   // 动画帧回调 //
    {
        long now = Environment.TickCount64;
        double dt = Math.Max(1, now - _lastTick);
        _lastTick = now;
        _visual.Advance(_config, dt);
        RedrawRequested?.Invoke();
    }
}
