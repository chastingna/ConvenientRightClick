using System.Text.Json.Serialization;

namespace ConvenientRightClick.Core;

/// <summary>一个二级扇区的配置：绑定的动作 + 它自己那两条背景（未选中 / 选中）。
///
/// 背景与一级扇区**同一套逻辑**：按形状指纹校验，指纹对不上就不画。
/// 指纹里含二级扇区的起始角，而起始角又由父扇区的中心线决定 ——
/// 所以父扇区一换位置，子扇区的指纹立刻失效，正好对应
/// 「父扇区动了位置，子扇区的图片要清空」这条需求（见 MainViewModel.MoveSegment 的主动清空）。</summary>
public sealed class SubItemConfig
{
    /// <summary>该二级扇区绑定的动作。</summary>
    [JsonPropertyName("action")]
    public ActionConfig Action { get; set; } = ActionConfig.Empty();

    /// <summary>未选中状态下的背景图，null 表示没有。</summary>
    [JsonPropertyName("backgroundNormal")]
    public BackgroundImageConfig? BackgroundNormal { get; set; }

    /// <summary>选中状态下的背景图，null 表示没有。</summary>
    [JsonPropertyName("backgroundSelected")]
    public BackgroundImageConfig? BackgroundSelected { get; set; }

    /// <summary>按选中状态取对应的背景。</summary>
    public BackgroundImageConfig? BackgroundFor(bool selected)                  // 取该状态下的背景 //
        => selected ? BackgroundSelected : BackgroundNormal;

    /// <summary>按选中状态设置背景；传 null 表示清除。</summary>
    public void SetBackground(bool selected, BackgroundImageConfig? value)      // 设置该状态下的背景 //
    {
        if (selected) BackgroundSelected = value;
        else BackgroundNormal = value;
    }

    /// <summary>创建深拷贝。</summary>
    public SubItemConfig Clone() => new()
    {
        Action = Action.Clone(),
        BackgroundNormal = BackgroundNormal?.Clone(),
        BackgroundSelected = BackgroundSelected?.Clone(),
    };
}
