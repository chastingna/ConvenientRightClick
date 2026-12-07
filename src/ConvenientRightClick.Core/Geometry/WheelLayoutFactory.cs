namespace ConvenientRightClick.Core;

/// <summary>布局工厂：把配置里的布局参数翻译为具体布局实例。
/// 新增布局只需在此登记，调用方（渲染器、运行时、设置界面）都无需改动。</summary>
public static class WheelLayoutFactory
{
    /// <summary>按配置创建布局实例。</summary>
    public static IWheelLayout Create(WheelConfig config)                       // 按配置创建布局 //
    {
        return config.LayoutKind switch
        {
            WheelLayoutKind.Arc => new ArcLayout
            {
                StartAngle = config.ArcStartAngle,
                SweepAngle = config.ArcSweepAngle,
                UseInnerDeadZone = config.ArcUseInnerDeadZone,
            },
            _ => new AnnularLayout(),
        };
    }

    /// <summary>按种类创建默认参数的布局实例，供设置界面切换预览。</summary>
    public static IWheelLayout Create(WheelLayoutKind kind)                     // 按种类创建默认布局 //
        => kind switch
        {
            WheelLayoutKind.Arc => new ArcLayout(),
            _ => new AnnularLayout(),
        };
}
