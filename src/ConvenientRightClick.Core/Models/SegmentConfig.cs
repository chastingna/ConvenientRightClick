using System.Text.Json.Serialization;

namespace ConvenientRightClick.Core;

/// <summary>单个扇区的配置：角度占比权重与绑定的动作。</summary>
public sealed class SegmentConfig
{
    /// <summary>加权布局下的占比权重，等分布局下被忽略。</summary>
    [JsonPropertyName("weight")]
    public double Weight { get; set; } = 1.0;

    /// <summary>该扇区绑定的动作，默认为空动作。</summary>
    [JsonPropertyName("action")]
    public ActionConfig Action
    {
        // `"action": null` 会让下游每一处 Action.Kind / Action.Clone（含下面 SubMenu
        // 的懒创建判断）抛 NRE，进而让整份配置被当成损坏、退回出厂默认值。
        // 存取两端兜住，这个字段就永不为 null。
        get => _action ??= ActionConfig.Empty();
        set => _action = value ?? ActionConfig.Empty();
    }

    /// <summary>动作的存储字段。</summary>
    private ActionConfig _action = ActionConfig.Empty();

    /// <summary>该扇区的视觉覆盖项，null 表示完全跟随全局样式。</summary>
    [JsonPropertyName("visual")]
    public SegmentVisualOverride? Visual { get; set; }

    /// <summary>该扇区专属的四角圆角设置，null 或全零时使用全局默认。</summary>
    [JsonPropertyName("corners")]
    public CornerStyle? Corners { get; set; }

    /// <summary>未选中状态下的背景图，null 表示没有。</summary>
    [JsonPropertyName("backgroundNormal")]
    public BackgroundImageConfig? BackgroundNormal { get; set; }

    /// <summary>选中状态下的背景图，null 表示没有（此时选中态退回材质内容）。</summary>
    [JsonPropertyName("backgroundSelected")]
    public BackgroundImageConfig? BackgroundSelected { get; set; }

    /// <summary>该扇区的二级目录配置。
    ///
    /// **只在 <see cref="ActionConfig.Kind"/> 为 <see cref="ActionKind.SubMenu"/> 时存在** ——
    /// 取值时按需创建，避免「把动作改成二级目录之后忘了建配置」这类漏网。
    /// 反过来说：动作不是二级目录时本属性恒为 null，不写进配置文件。</summary>
    [JsonPropertyName("subMenu")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public SubMenuConfig? SubMenu
    {
        get
        {
            if (_subMenu == null && Action.Kind == ActionKind.SubMenu)
            {
                _subMenu = new SubMenuConfig();
            }
            // 懒创建出来的配置还没对齐过动作数量，这里补上：
            // 让「Items.Count == Count」在**任何**取到配置的地方都成立，
            // 免得调用方先摸 Items 再 Normalize 时踩到越界。
            _subMenu?.EnsureItemCount();
            return _subMenu;
        }
        set => _subMenu = value;
    }

    /// <summary>二级配置的存储字段。</summary>
    private SubMenuConfig? _subMenu;

    /// <summary>按选中状态取对应的背景。</summary>
    public BackgroundImageConfig? BackgroundFor(bool selected)                  // 取该状态下的背景 //
        => selected ? BackgroundSelected : BackgroundNormal;

    /// <summary>按选中状态设置背景；传 null 表示清除。</summary>
    public void SetBackground(bool selected, BackgroundImageConfig? value)      // 设置该状态下的背景 //
    {
        if (selected) BackgroundSelected = value;
        else BackgroundNormal = value;
    }

    /// <summary>创建该扇区的深拷贝，供设置界面草稿与提交隔离。</summary>
    public SegmentConfig Clone() => new()
    {
        Weight = Weight,
        Action = Action.Clone(),
        Visual = Visual?.Clone(),
        Corners = Corners?.Clone(),
        BackgroundNormal = BackgroundNormal?.Clone(),
        BackgroundSelected = BackgroundSelected?.Clone(),
        SubMenu = SubMenu?.Clone(),
    };
}
