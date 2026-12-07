using ConvenientRightClick.Core;

namespace ConvenientRightClick.Settings;

/// <summary>预设功能库条目视图模型，支持从列表拖拽到轮盘预览完成绑定。</summary>
public sealed class PresetCard
{
    /// <summary>预设名称。</summary>
    public string Name { get; init; } = string.Empty;

    /// <summary>预设图标字符。</summary>
    public string Glyph { get; init; } = string.Empty;

    /// <summary>预设的动作模板。</summary>
    public ActionConfig Action { get; init; } = ActionConfig.Empty();

    /// <summary>生成动作副本，避免多个扇区共享同一实例。</summary>
    public ActionConfig CreateAction() => Action.Clone();

    /// <summary>由预设条目构造视图模型。</summary>
    public static PresetCard From(PresetAction preset)                          // 由预设条目构造视图模型 //
        => new() { Name = preset.Name, Glyph = preset.Glyph, Action = preset.Action };
}
