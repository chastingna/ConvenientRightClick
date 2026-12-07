using System.Text.Json.Serialization;

namespace ConvenientRightClick.Contracts;

/// <summary>命名管道的固定名称与超时约定，两侧共享，避免字符串写错。</summary>
public static class IpcConstants
{
    /// <summary>设置程序与运行时共用的命名管道名称。</summary>
    public const string PipeName = "ConvenientRightClick.Ipc.v1";

    /// <summary>单次请求-应答的超时毫秒数。</summary>
    public const int TimeoutMs = 1500;
}

/// <summary>消息种类枚举，序列化后作为 JSON 的 kind 字段。</summary>
public enum IpcMessageKind
{
    /// <summary>设置程序通知运行时重新读取配置。</summary>
    ReloadConfig = 0,

    /// <summary>设置程序查询运行时是否在线及状态。</summary>
    QueryStatus = 1,

    /// <summary>运行时回复的状态应答。</summary>
    StatusReply = 2,

    /// <summary>设置程序请求运行时暂停或恢复轮盘。</summary>
    SetPaused = 3,

    /// <summary>通用确认应答。</summary>
    Ack = 4,
}

/// <summary>IPC 请求与应答的统一信封，kind 决定有效负载字段。</summary>
public sealed class IpcMessage
{
    /// <summary>消息种类，决定本消息携带哪些有效负载。</summary>
    [JsonPropertyName("kind")]
    public IpcMessageKind Kind { get; set; }

    /// <summary>请求方生成的关联 id，应答原样回填，便于匹配。</summary>
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    /// <summary>SetPaused 请求的目标状态：true 表示暂停轮盘。</summary>
    [JsonPropertyName("paused")]
    public bool Paused { get; set; }

    /// <summary>StatusReply 中报告运行时是否已挂载钩子。</summary>
    [JsonPropertyName("hookActive")]
    public bool HookActive { get; set; }

    /// <summary>StatusReply 中报告当前生效的材质降级层级名称。</summary>
    [JsonPropertyName("material")]
    public string Material { get; set; } = string.Empty;

    /// <summary>StatusReply 中报告运行时读取到的配置修改时间戳。</summary>
    [JsonPropertyName("configStamp")]
    public long ConfigStamp { get; set; }

    /// <summary>附加的可读说明，通常用于 Ack 携带错误信息。</summary>
    [JsonPropertyName("note")]
    public string Note { get; set; } = string.Empty;
}
