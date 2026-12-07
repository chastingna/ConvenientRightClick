namespace ConvenientRightClick.Core;

/// <summary>扇区样式解析器工厂。新增配色方案只需在此登记。</summary>
public static class SegmentStyleFactory
{
    /// <summary>按配置创建样式解析器。</summary>
    public static ISegmentStyleResolver Create(WheelConfig config)              // 按配置创建样式解析器 //
    {
        return config.SegmentStyleKind switch
        {
            SegmentStyleKind.Alternating => new AlternatingStyleResolver(),
            _ => new UniformStyleResolver(),
        };
    }
}
