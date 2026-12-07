namespace ConvenientRightClick.Core;

/// <summary>一条「形状已经变了」的背景。</summary>
public sealed class StaleBackground
{
    /// <summary>功能区序号；-1 表示整盘背景。</summary>
    public int SegmentIndex { get; init; }

    /// <summary>二级扇区序号；-1 表示这条背景属于一级扇区（或整盘）。</summary>
    public int SubIndex { get; init; } = -1;

    /// <summary>是否是选中态那一条（整盘背景恒为 false）。</summary>
    public bool Selected { get; init; }

    /// <summary>背景文件名。</summary>
    public string FileName { get; init; } = string.Empty;

    /// <summary>给人看的描述，例如「功能区 3 · 未选中」。</summary>
    public string Label { get; init; } = string.Empty;
}

/// <summary>背景与当前形状的一致性审计。
///
/// 「保存并应用」时用它找出失配的背景：这些图是按旧形状截的，
/// 贴到新形状上会错位，所以要么现在删掉、要么留着但永远不显示。
/// 判定放在**保存时**而不是拖滑块时 —— 编辑过程中绝不销毁用户的裁剪成果。</summary>
public static class BackgroundAudit
{
    /// <summary>找出所有形状已变、不再匹配的背景。</summary>
    public static List<StaleBackground> FindStale(WheelConfig config)           // 找出失配的背景 //
    {
        var result = new List<StaleBackground>();
        var layout = WheelLayoutFactory.Create(config);
        var shapes = layout.Compute(config).Shapes;

        for (int i = 0; i < config.Segments.Count; i++)
        {
            for (int s = 0; s < 2; s++)
            {
                bool selected = s == 1;
                var entry = config.Segments[i].BackgroundFor(selected);
                if (entry is not { HasFile: true }) continue;

                string current = i < shapes.Length
                    ? SegmentShapeSignature.Of(config, shapes[i], selected)
                    : string.Empty;
                if (BackgroundResolver.Inspect(entry, current) != BackgroundState.ShapeChanged) continue;

                result.Add(new StaleBackground
                {
                    SegmentIndex = i,
                    Selected = selected,
                    FileName = entry.FileName,
                    Label = $"功能区 {i + 1} · {(selected ? "选中" : "未选中")}",
                });
            }

            // 二级扇区同理：指纹里含起始角，父扇区挪位置就会失配。
            if (config.Segments[i].SubMenu is { } sub)
            {
                var subShapes = i < shapes.Length
                    ? SubMenuGeometry.Compute(config, shapes[i])
                    : Array.Empty<SegmentShape>();
                for (int k = 0; k < sub.Items.Count; k++)
                {
                    for (int s = 0; s < 2; s++)
                    {
                        bool selected = s == 1;
                        var entry = sub.Items[k].BackgroundFor(selected);
                        if (entry is not { HasFile: true }) continue;

                        string current = k < subShapes.Length
                            ? SegmentShapeSignature.OfSub(config, i, subShapes[k], selected)
                            : string.Empty;
                        if (BackgroundResolver.Inspect(entry, current) != BackgroundState.ShapeChanged) continue;

                        result.Add(new StaleBackground
                        {
                            SegmentIndex = i,
                            SubIndex = k,
                            Selected = selected,
                            FileName = entry.FileName,
                            Label = $"功能区 {i + 1} · 二级 {k + 1} · {(selected ? "选中" : "未选中")}",
                        });
                    }
                }
            }
        }

        // 整盘背景同理
        var wheel = config.WheelBackground;
        if (wheel is { HasFile: true }
            && BackgroundResolver.Inspect(wheel, SegmentShapeSignature.WholeBackdrop(config))
               == BackgroundState.ShapeChanged)
        {
            result.Add(new StaleBackground
            {
                SegmentIndex = -1,
                Selected = false,
                FileName = wheel.FileName,
                Label = "轮盘背景（整盘）",
            });
        }

        return result;
    }

    /// <summary>把失配的背景**真正删掉**：条目从配置移除，文件移进回收站。
    /// 返回被清掉的条数。</summary>
    public static int RemoveStale(WheelConfig config)                           // 清除失配的背景 //
    {
        var stale = FindStale(config);
        foreach (var item in stale)
        {
            BackgroundStore.Discard(item.FileName);
            if (item.SegmentIndex < 0)
            {
                config.WheelBackground = null;
            }
            else if (item.SegmentIndex < config.Segments.Count)
            {
                var segment = config.Segments[item.SegmentIndex];
                if (item.SubIndex >= 0)
                {
                    var sub = segment.SubMenu;
                    if (sub != null && item.SubIndex < sub.Items.Count)
                    {
                        sub.Items[item.SubIndex].SetBackground(item.Selected, null);
                    }
                }
                else
                {
                    segment.SetBackground(item.Selected, null);
                }
            }
        }
        return stale.Count;
    }
}
