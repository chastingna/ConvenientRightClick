using System.Collections.ObjectModel;
using System.Windows.Media.Imaging;
using ConvenientRightClick.Core;

namespace ConvenientRightClick.Settings;

/// <summary>主界面视图模型 —— **二级扇区**：几何参数与二级动作绑定。
///
/// 面板只在「扇区绑定」里选中的是二级目录时出现（位置在扇区绑定右侧），
/// 常态不占地方。几何参数直接落在 <see cref="SubMenuConfig"/> 上，改完立刻重绘预览。</summary>
public sealed partial class MainViewModel : ObservableObject
{
    /// <summary>当前选中的扇区配置；没选中时为 null。</summary>
    private SegmentConfig? SelectedSegment                                         // 选中的扇区配置 //
        => _selectedCardIndex >= 0 && _selectedCardIndex < _config.Segments.Count
            ? _config.Segments[_selectedCardIndex]
            : null;

    /// <summary>当前选中扇区的二级配置；不是二级目录时为 null。</summary>
    private SubMenuConfig? SelectedSubMenu                                        // 选中的二级配置 //
        => SelectedSegment is { } seg && seg.Action.Kind == ActionKind.SubMenu ? seg.SubMenu : null;

    /// <summary>是否显示二级扇区面板。</summary>
    public bool ShowSubMenuPanel => SelectedSubMenu != null;                       // 是否显示二级面板 //

    /// <summary>二级面板标题，带上扇区序号。</summary>
    public string SubMenuHeader => _selectedCardIndex >= 0                         // 二级面板标题 //
        ? $"扇区 {_selectedCardIndex + 1} 的二级扇区"
        : "二级扇区";

    /// <summary>二级扇区卡片列表，供拖放绑定与背景设置使用。</summary>
    public ObservableCollection<SubCard> SubCards { get; } = new();                 // 二级扇区卡片 //

    // ── 几何参数 ──────────────────────────────────────────────────────────────

    /// <summary>二级扇区数量。</summary>
    public double SubCount                                                         // 二级扇区数量 //
    {
        get => SelectedSubMenu?.Count ?? 0;
        set
        {
            var sub = SelectedSubMenu;
            if (sub == null) return;
            int v = (int)Math.Round(Math.Clamp(value, SubMenuConfig.MinCount, SubMenuConfig.MaxCount));
            if (sub.Count == v) return;
            sub.Count = v;
            sub.EnsureItemCount();
            CommitSubEdit(rebuildCards: true);
        }
    }

    /// <summary>单个二级扇区的角度（度）。</summary>
    public double SubAngle                                                          // 二级扇区角度 //
    {
        get => SelectedSubMenu?.SectorAngle ?? 0;
        set
        {
            var sub = SelectedSubMenu;
            if (sub == null) return;
            double v = Math.Round(Math.Clamp(value, SubMenuConfig.MinSectorAngle, SubMenuConfig.MaxSectorAngle) * 10) / 10.0;
            if (Math.Abs(sub.SectorAngle - v) < 1e-9) return;
            sub.SectorAngle = v;
            CommitSubEdit();
        }
    }

    /// <summary>二级内圈半径。</summary>
    public double SubInnerRadius                                                   // 二级内圈半径 //
    {
        get => SelectedSubMenu?.InnerRadius ?? 0;
        set
        {
            var sub = SelectedSubMenu;
            if (sub == null) return;
            double v = Math.Round(Math.Clamp(value, SubInnerRadiusMinimum, SubInnerRadiusMaximum));
            if (Math.Abs(sub.InnerRadius - v) < 1e-9) return;
            sub.InnerRadius = v;
            // 内圈一挪，外圈的下限跟着挪；贴太近就一起往外推，避免出现负厚度。
            if (sub.OuterRadius < v + SubMenuConfig.MinThickness)
            {
                sub.OuterRadius = Math.Min(SubMenuConfig.MaxOuterRadius, v + SubMenuConfig.MinThickness);
            }
            CommitSubEdit();
        }
    }

    /// <summary>二级外圈半径。</summary>
    public double SubOuterRadius                                                   // 二级外圈半径 //
    {
        get => SelectedSubMenu?.OuterRadius ?? 0;
        set
        {
            var sub = SelectedSubMenu;
            if (sub == null) return;
            double v = Math.Round(Math.Clamp(value, SubOuterRadiusMinimum, SubOuterRadiusMaximum));
            if (Math.Abs(sub.OuterRadius - v) < 1e-9) return;
            sub.OuterRadius = v;
            CommitSubEdit();
        }
    }

    /// <summary>二级圆角弧度 A（度）。</summary>
    public double SubCornerAngle                                                   // 二级圆角弧度 //
    {
        get => SelectedSubMenu?.CornerAngle ?? 0;
        set
        {
            var sub = SelectedSubMenu;
            if (sub == null) return;
            double v = Math.Round(Math.Clamp(value, 0, SubMenuConfig.MaxCornerAngle) * 10) / 10.0;
            if (Math.Abs(sub.CornerAngle - v) < 1e-9) return;
            sub.CornerAngle = v;
            CommitSubEdit();
        }
    }

    /// <summary>二级圆角是否跟随父扇区。</summary>
    public bool SubCornerFollowsParent                                             // 二级圆角是否跟随一级 //
    {
        get => SelectedSubMenu?.CornerFollowsParent ?? true;
        set
        {
            var sub = SelectedSubMenu;
            if (sub == null || sub.CornerFollowsParent == value) return;
            sub.CornerFollowsParent = value;
            CommitSubEdit();
        }
    }

    /// <summary>二级圆角参数是否可编辑（关掉「跟随」之后才可调）。</summary>
    public bool SubCornerEditable => !SubCornerFollowsParent;                      // 二级圆角可否编辑 //

    // ── 取值范围 ──────────────────────────────────────────────────────────────

    /// <summary>二级内圈半径下限：**一级外圈半径**。二级环不能压在一级扇区上。</summary>
    public double SubInnerRadiusMinimum => _config.Style.OuterRadius;              // 二级内圈下限 //

    /// <summary>二级内圈半径上限。</summary>
    public double SubInnerRadiusMaximum
        => Math.Max(SubInnerRadiusMinimum, SubMenuConfig.MaxOuterRadius - SubMenuConfig.MinThickness);

    /// <summary>二级外圈半径下限：至少比内圈厚一圈。</summary>
    public double SubOuterRadiusMinimum
        => Math.Max(_config.Style.OuterRadius,
                    (SelectedSubMenu?.InnerRadius ?? SubInnerRadiusMinimum) + SubMenuConfig.MinThickness);

    /// <summary>二级外圈半径上限。</summary>
    public double SubOuterRadiusMaximum => Math.Max(SubOuterRadiusMinimum, SubMenuConfig.MaxOuterRadius);

    /// <summary>二级数量上限（供滑块）。</summary>
    public double SubCountMaximum => SubMenuConfig.MaxCount;                       // 二级数量上限 //

    /// <summary>二级角度的上下限（供滑块）。</summary>
    public double SubAngleMinimum => SubMenuConfig.MinSectorAngle;                 // 二级角度下限 //

    /// <summary>二级角度上限。</summary>
    public double SubAngleMaximum => SubMenuConfig.MaxSectorAngle;                 // 二级角度上限 //

    // ── 展示文本 ──────────────────────────────────────────────────────────────

    /// <summary>数量展示文本。</summary>
    public string SubCountText => (SelectedSubMenu?.Count ?? 0) + " 个";           // 数量展示文本 //

    /// <summary>角度展示文本。</summary>
    public string SubAngleText => (SelectedSubMenu?.SectorAngle ?? 0).ToString("0.###") + "°";   // 角度展示文本 //

    /// <summary>总张角展示文本：数量 × 单个角度。</summary>
    public string SubSweepText                                                     // 总张角展示文本 //
        => SelectedSubMenu is { } sub ? $"总张角 {sub.TotalSweep:0.###}°" : string.Empty;

    /// <summary>内圈半径展示文本。</summary>
    public string SubInnerText => Math.Round(SelectedSubMenu?.InnerRadius ?? 0) + " px";   // 内圈展示文本 //

    /// <summary>外圈半径展示文本。</summary>
    public string SubOuterText => Math.Round(SelectedSubMenu?.OuterRadius ?? 0) + " px";   // 外圈展示文本 //

    /// <summary>二级圆角展示文本。</summary>
    public string SubCornerText => (SelectedSubMenu?.CornerAngle ?? 0).ToString("0.###") + "°";   // 二级圆角展示文本 //

    // ── 动作绑定 ──────────────────────────────────────────────────────────────

    /// <summary>把预设绑定到某个二级扇区。</summary>
    public void ApplyPresetToSub(PresetCard preset, int subIndex)                   // 绑定二级扇区动作 //
    {
        var sub = SelectedSubMenu;
        if (sub == null || subIndex < 0 || subIndex >= sub.Items.Count) return;

        var action = preset.CreateAction();
        // 二级扇区不能再套二级扇区：只有一层，父扇区才是容器。
        // 放进去会变成一个运行时无动作可执行的死格子，所以在这里挡掉。
        if (action.Kind == ActionKind.SubMenu)
        {
            Status("二级扇区不能再套二级扇区，只能放到一级扇区上");
            return;
        }

        // 换动作只换文字与功能，**图片不动** —— 与一级扇区「移动功能不动 UI」同一条规则。
        sub.Items[subIndex].Action = action;
        SyncSubCard(subIndex);
        RefreshSubCardBackgrounds();
        Status($"已绑定「{preset.Name}」到二级扇区 {subIndex + 1}");
        MarkDirty();
        RedrawRequested?.Invoke();
    }

    /// <summary>清空某个二级扇区的绑定。</summary>
    public void ClearSub(int subIndex)                                             // 清空二级扇区动作 //
    {
        var sub = SelectedSubMenu;
        if (sub == null || subIndex < 0 || subIndex >= sub.Items.Count) return;
        sub.Items[subIndex].Action = ActionConfig.Empty();
        SyncSubCard(subIndex);
        RefreshSubCardBackgrounds();
        Status($"已清除二级扇区 {subIndex + 1}");
        MarkDirty();
        RedrawRequested?.Invoke();
    }

    // 二级卡片之间**不互换**：二级卡片自己没有拖拽启动代码（拖不动），
    // 而扇区卡片用的是同一个拖放格式 —— 允许互换只会把一级索引当成二级索引用。
    // 想调整顺序就重新拖一个预设上去，成本更低也不会拖错。

    // ── 二级扇区的背景（与一级同一套逻辑，只是入口在这里）────────────────────

    /// <summary>取某个二级扇区的几何；父扇区或索引不合法时返回 null。</summary>
    public SegmentShape? SubShapeOf(int parentIndex, int subIndex)                  // 取二级扇区几何 //
    {
        if (parentIndex < 0 || parentIndex >= _config.Segments.Count) return null;
        var layout = WheelLayoutFactory.Create(_config);
        var result = layout.Compute(_config);
        if (parentIndex >= result.Shapes.Length) return null;
        var parentShape = result.Shapes[parentIndex];
        if (!parentShape.IsActive) return null;

        var shapes = SubMenuGeometry.Compute(_config, parentShape);
        return subIndex >= 0 && subIndex < shapes.Length ? shapes[subIndex] : null;
    }

    /// <summary>取某个二级扇区的形状指纹。</summary>
    public string SubSignatureFor(int parentIndex, int subIndex, bool selected)     // 取二级指纹 //
    {
        var shape = SubShapeOf(parentIndex, subIndex);
        return shape.HasValue
            ? SegmentShapeSignature.OfSub(_config, parentIndex, shape.Value, selected)
            : string.Empty;
    }

    /// <summary>取某个二级扇区背景的轮廓（截取窗口按它画边框）。</summary>
    public BackgroundOutline? SubOutlineFor(int parentIndex, int subIndex, bool selected)   // 取二级背景轮廓 //
    {
        var shape = SubShapeOf(parentIndex, subIndex);
        return shape.HasValue
            ? BackgroundOutlines.ForSubShape(_config, parentIndex, shape.Value, selected)
            : null;
    }

    /// <summary>写入某个二级扇区的背景。</summary>
    public void ApplySubBackground(int parentIndex, int subIndex, bool selected, BitmapSource image)   // 写入二级背景 //
    {
        var sub = SubMenuOf(parentIndex);
        if (sub == null || subIndex < 0 || subIndex >= sub.Items.Count) return;

        string shape = SubSignatureFor(parentIndex, subIndex, selected);
        if (string.IsNullOrEmpty(shape))
        {
            Status("二级扇区当前没有可用形状，无法设置背景");
            return;
        }
        if (BackgroundStore.Save(image, shape) == null)
        {
            Status("背景保存失败：无法写入背景目录");
            return;
        }

        DropFile(sub.Items[subIndex].BackgroundFor(selected));
        sub.Items[subIndex].SetBackground(selected, new BackgroundImageConfig { ShapeSignature = shape });
        AfterSubBackgroundChanged($"二级 {subIndex + 1} 的{(selected ? "选中" : "未选中")}背景已设置");
    }

    /// <summary>清除某个二级扇区的背景。</summary>
    public void ClearSubBackground(int parentIndex, int subIndex, bool selected)    // 清除二级背景 //
    {
        var sub = SubMenuOf(parentIndex);
        if (sub == null || subIndex < 0 || subIndex >= sub.Items.Count) return;
        var entry = sub.Items[subIndex].BackgroundFor(selected);
        if (entry == null) return;

        DropFile(entry);
        sub.Items[subIndex].SetBackground(selected, null);
        AfterSubBackgroundChanged($"二级 {subIndex + 1} 的{(selected ? "选中" : "未选中")}背景已清除");
    }

    /// <summary>取指定父扇区的二级配置；不是二级目录时返回 null。</summary>
    private SubMenuConfig? SubMenuOf(int parentIndex)                               // 取指定父扇区的二级配置 //
        => parentIndex >= 0 && parentIndex < _config.Segments.Count
           && _config.Segments[parentIndex].Action.Kind == ActionKind.SubMenu
            ? _config.Segments[parentIndex].SubMenu
            : null;

    /// <summary>二级背景改动后的收尾：刷新卡片、重绘并写盘（与一级背景同样的收尾流程）。</summary>
    private void AfterSubBackgroundChanged(string message)                          // 二级背景改动收尾 //
    {
        RefreshSubCardBackgrounds();
        RedrawRequested?.Invoke();
        Save();
        Status(message);
    }

    /// <summary>按当前配置刷新每张二级卡片的背景状态文本。</summary>
    public void RefreshSubCardBackgrounds()                                         // 刷新二级卡片背景状态 //
    {
        if (SubCards.Count == 0) return;
        for (int i = 0; i < SubCards.Count; i++)
        {
            SubCards[i].RefreshBackground(false,
                BackgroundResolver.Inspect(SubEntryOf(i, false), SubSignatureFor(_selectedCardIndex, i, false)));
            SubCards[i].RefreshBackground(true,
                BackgroundResolver.Inspect(SubEntryOf(i, true), SubSignatureFor(_selectedCardIndex, i, true)));
        }
    }

    /// <summary>取某个二级扇区某一侧的背景条目。</summary>
    private BackgroundImageConfig? SubEntryOf(int subIndex, bool selected)         // 取二级背景条目 //
    {
        var sub = SelectedSubMenu;
        if (sub == null || subIndex < 0 || subIndex >= sub.Items.Count) return null;
        return sub.Items[subIndex].BackgroundFor(selected);
    }

    /// <summary>把卡片列表同步到当前二级配置；父扇区或数量变了就整体重建。</summary>
    private void RefreshSubMenuCards()                                             // 同步二级卡片列表 //
    {
        var sub = SelectedSubMenu;
        if (sub == null)
        {
            if (SubCards.Count > 0) SubCards.Clear();
            _subCardsParent = -1;
            return;
        }

        // 每次显示面板都把参数收敛一遍。懒创建出来的配置半径是 0；
        // 而「清空后又重新绑回二级扇区」时留着的是旧半径 ——
        // 期间一级外圈可能已经变过（那时它不是二级目录，增量不会同步给它），
        // 所以内圈有可能已经小于一级外圈，必须在这里拉回来。
        sub.Normalize(_config);
        sub.EnsureItemCount();

        // 数量或父扇区变了：整体重建（卡片索引即二级索引，重建最省心）。
        if (SubCards.Count != sub.Items.Count || _subCardsParent != _selectedCardIndex)
        {
            SubCards.Clear();
            for (int i = 0; i < sub.Items.Count; i++)
            {
                var card = new SubCard { Index = i };
                card.Bind(sub.Items[i].Action);
                SubCards.Add(card);
            }
            _subCardsParent = _selectedCardIndex;
            RefreshSubCardBackgrounds();
            return;
        }

        for (int i = 0; i < SubCards.Count; i++) SyncSubCard(i);
        RefreshSubCardBackgrounds();
    }

    /// <summary>二级卡片列表当前对应的父扇区索引，用于判断要不要重建。</summary>
    private int _subCardsParent = -1;                                              // 二级卡片的父扇区 //

    /// <summary>把某一格的动作重新同步一次，让卡片重算标题与副标题。</summary>
    private void SyncSubCard(int index)                                            // 刷新二级卡片显示 //
    {
        var sub = SelectedSubMenu;
        if (sub == null || index < 0 || index >= SubCards.Count) return;
        if (index >= sub.Items.Count) return;
        SubCards[index].Index = index;
        SubCards[index].Bind(sub.Items[index].Action);
    }

    /// <summary>二级参数改完：刷新界面、标记已修改并请求重绘。</summary>
    private void CommitSubEdit(bool rebuildCards = false)                          // 提交二级参数修改 //
    {
        if (rebuildCards) RefreshSubMenuCards();
        RefreshSubMenuState();
        MarkDirty();
        RedrawRequested?.Invoke();
    }

    /// <summary>通知二级面板相关的属性刷新。</summary>
    public void RefreshSubMenuState()                                              // 刷新二级面板状态 //
    {
        RefreshSubMenuCards();
        Raise(nameof(ShowSubMenuPanel));
        Raise(nameof(SubMenuHeader));
        Raise(nameof(SubCount));
        Raise(nameof(SubCountText));
        Raise(nameof(SubAngle));
        Raise(nameof(SubAngleText));
        Raise(nameof(SubSweepText));
        Raise(nameof(SubInnerRadius));
        Raise(nameof(SubInnerText));
        Raise(nameof(SubInnerRadiusMinimum));
        Raise(nameof(SubInnerRadiusMaximum));
        Raise(nameof(SubOuterRadius));
        Raise(nameof(SubOuterText));
        Raise(nameof(SubOuterRadiusMinimum));
        Raise(nameof(SubOuterRadiusMaximum));
        Raise(nameof(SubCornerAngle));
        Raise(nameof(SubCornerText));
        Raise(nameof(SubCornerFollowsParent));
        Raise(nameof(SubCornerEditable));
        // 预览要跟着展开/收起二级环：选中的是二级目录时，让预览把它当展开态。
        SyncPreviewSubMenu();
    }

    /// <summary>把预览的「当前展开的二级目录」同步为正在编辑的那个扇区。
    /// 预览渲染二级环的依据就是视觉状态的选中索引，和运行时是同一套。
    ///
    /// 只在真的变了的时候改一次并请求重绘：这个方法会跟着选中/改参数频繁调用，
    /// 每次都动状态会让悬停高亮被反复压掉、还会白重绘。</summary>
    private void SyncPreviewSubMenu()                                              // 同步预览的二级展开态 //
    {
        int want = ShowSubMenuPanel ? _selectedCardIndex : -1;
        if (want == _forcedPreviewParent) return;

        _forcedPreviewParent = want;
        if (want >= 0) _visual.SetSelected(want);
        else if (_visual.SelectedIndex >= 0) _visual.SetSelected(-1);   // 换走二级目录时收起二级环

        RedrawRequested?.Invoke();
    }

    /// <summary>上一次强制给预览的展开父扇区，-1 表示没有强制。</summary>
    private int _forcedPreviewParent = -1;                                         // 预览强制展开的父扇区 //

    /// <summary>预览悬停时用的展开父扇区：没悬停任何扇区时保持在正在编辑的二级目录上，
    /// 这样鼠标划过空白处不会让二级环忽隐忽现。</summary>
    public int PreviewExpandedParent(int hovered)                                  // 预览展开的父扇区 //
        => hovered >= 0 ? hovered : (ShowSubMenuPanel ? _selectedCardIndex : -1);
}
