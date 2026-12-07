using System.Text.Json.Serialization;

namespace ConvenientRightClick.Core;

/// <summary>背景的两种模式。**互斥**：轮盘背景与逐功能区背景不能同时生效。</summary>
public enum WheelBackgroundMode
{
    /// <summary>整个轮盘一张背景，铺在底衬位置。</summary>
    Whole = 0,

    /// <summary>每个功能区各自一张（未选中 / 选中各一条）。</summary>
    PerSegment = 1,
}

/// <summary>一条背景的引用。
///
/// **形状指纹就是图片的唯一索引**：文件名由它派生（见 <see cref="BackgroundFileNaming"/>），
/// 所以「同形状 ⇔ 同名」。想让同一个形状换一张裁剪内容，只要把同名文件换掉即可；
/// 想同时保留两种裁剪，就做成两个存档（存档自带图片，见存档与配置包计划）。
///
/// 只记自己目录下的文件名、不记用户原始路径：原图可能被移动/改名/删除，
/// 引用原路径会让背景随机失效。文件是**截取后的成品**（带透明通道），不是原图。
///
/// 渲染前重算指纹并比对，不一致就不画这张背景。</summary>
public sealed class BackgroundImageConfig
{
    /// <summary>该背景的**索引**：功能区背景是形状指纹，整盘背景是 <c>whole:…</c>，
    /// 设置界面背景是 <c>settings</c>（它不随轮盘形状变）。
    /// 文件名完全由它派生，所以配置里不需要再记文件名。</summary>
    [JsonPropertyName("shape")]
    public string ShapeSignature { get; set; } = string.Empty;

    /// <summary>旧版遗留的文件名。**只用于迁移旧文件**：
    /// 迁移完成后置空，写盘时就不会再输出 `file` 字段 ——
    /// 这样 JSON 里只剩索引，索引与文件不可能不一致。</summary>
    [JsonPropertyName("file")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? LegacyFileName { get; set; }

    /// <summary>实际使用的文件名。由索引派生，因此**不可能与索引不一致**。</summary>
    [JsonIgnore]
    public string FileName => BackgroundFileNaming.FileNameFor(ShapeSignature);

    /// <summary>是否指向一张具体的图。</summary>
    [JsonIgnore]
    public bool HasFile => !string.IsNullOrWhiteSpace(ShapeSignature);

    /// <summary>深拷贝。</summary>
    public BackgroundImageConfig Clone() => new()
    {
        ShapeSignature = ShapeSignature,
        LegacyFileName = LegacyFileName,
    };
}
