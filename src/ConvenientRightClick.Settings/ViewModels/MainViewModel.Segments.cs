using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ConvenientRightClick.Contracts;
using ConvenientRightClick.Core;


namespace ConvenientRightClick.Settings;

/// <summary>主界面视图模型 —— 功能区绑定：预设应用、清空、排序、卡片与跨度重建。</summary>
public sealed partial class MainViewModel : ObservableObject
{
    /// <summary>当前配置的分区表。</summary>
    public SegmentSpan[] Spans => _spans;

    /// <summary>把预设应用到当前选中的扇区。</summary>
    public void ApplyPreset(PresetCard preset, int segmentIndex)                // 把预设应用到指定扇区 //
    {
        if (segmentIndex < 0 || segmentIndex >= _config.Segments.Count) return;
        SetSegmentAction(segmentIndex, preset.CreateAction());
        Segments[segmentIndex].Action = _config.Segments[segmentIndex].Action;
        SelectedCardIndex = segmentIndex;
        Status("已绑定「" + preset.Name + "」到扇区 " + (segmentIndex + 1));
        MarkDirty();
    }

    /// <summary>把某个扇区上的功能清空。</summary>
    public void ClearSegment(int segmentIndex)                                  // 清空指定扇区的绑定 //
    {
        if (segmentIndex < 0 || segmentIndex >= _config.Segments.Count) return;
        SetSegmentAction(segmentIndex, ActionConfig.Empty());
        Segments[segmentIndex].Action = _config.Segments[segmentIndex].Action;
        Status("已清除扇区 " + (segmentIndex + 1));
        MarkDirty();
    }

    /// <summary>清空全部扇区绑定。</summary>
    public void ClearAllSegments()                                              // 清空全部扇区绑定 //
    {
        for (int i = 0; i < _config.Segments.Count; i++)
        {
            SetSegmentAction(i, ActionConfig.Empty());
            Segments[i].Action = _config.Segments[i].Action;
        }
        Status("已清除全部扇区");
        MarkDirty();
    }

    /// <summary>给某个扇区换动作，并处理二级配置的去留。
    ///
    /// 动作不再是二级目录时，把二级配置连同它的背景文件一起丢掉。
    /// 留着的话会两头不讨好：那些背景文件不再被**任何**地方引用（会被
    /// <see cref="BackgroundStore.PruneUnused"/> 收进回收站），
    /// 而重新绑回二级扇区时条目又会"复活"成一堆缺文件的空壳。</summary>
    private void SetSegmentAction(int index, ActionConfig action)               // 换动作并处理二级配置 //
    {
        var segment = _config.Segments[index];
        if (action.Kind != ActionKind.SubMenu && segment.SubMenu is { } old)
        {
            foreach (string file in old.ClearItemBackgrounds()) BackgroundStore.Discard(file);
            segment.SubMenu = null;
        }
        segment.Action = action;
    }

    /// <summary>把扇区上已有的功能移动到另一个扇区，实现拖动排序与互换。
    ///
    /// **一级**：只换动作，背景留在各自那一格 —— 需求「移动功能而不是动 UI，
    /// 图片可以不用动，只是提示文字和功能更换」。
    ///
    /// **二级**：二级配置必须跟着父扇区一起搬（它挂在 SegmentConfig 上，
    /// 不搬的话「二级目录」这个动作到了新槽位、子扇区却全留在旧槽位）；
    /// 搬完把搬动过的那些父扇区下的**子扇区图片全部清空**，但**功能保留** ——
    /// 子扇区在屏幕上的角度由父扇区中心线决定，父扇区一挪，旧图必然错位。
    /// 子扇区的相对顺序不动，所以「左中右」会跟着父扇区变成「上中下」。</summary>
    public void MoveSegment(int from, int to)                                   // 移动扇区绑定 //
    {
        if (from == to) return;
        if (from < 0 || to < 0 || from >= _config.Segments.Count || to >= _config.Segments.Count) return;

        // 先取二级配置：它在 SegmentConfig 上，得跟着动作一起搬。
        var subFrom = _config.Segments[from].SubMenu;
        var subTo = _config.Segments[to].SubMenu;

        var temp = _config.Segments[from].Action;
        _config.Segments[from].Action = _config.Segments[to].Action;
        _config.Segments[to].Action = temp;

        _config.Segments[from].SubMenu = subTo;
        _config.Segments[to].SubMenu = subFrom;

        int cleared = ClearSubBackgroundsOf(from) + ClearSubBackgroundsOf(to);
        Segments[from].Action = _config.Segments[from].Action;
        Segments[to].Action = _config.Segments[to].Action;

        Status(cleared > 0
            ? $"已交换扇区 {from + 1} 与 {to + 1}；父扇区位置变了，清空 {cleared} 张二级背景（功能保留）"
            : $"已交换扇区 {from + 1} 与 {to + 1}");
        MarkDirty();
        RefreshSubMenuState();
    }

    /// <summary>清空某个扇区下全部二级扇区的背景条目与文件；返回清掉的张数。
    /// **只清图片** —— 子扇区的功能与相对顺序都原样保留。</summary>
    private int ClearSubBackgroundsOf(int index)                                // 清空该扇区的二级背景 //
    {
        if (index < 0 || index >= _config.Segments.Count) return 0;
        var segment = _config.Segments[index];
        if (segment.Action.Kind != ActionKind.SubMenu) return 0;

        var sub = segment.SubMenu;
        if (sub == null) return 0;

        var files = sub.ClearItemBackgrounds();
        foreach (string file in files) BackgroundStore.Discard(file);
        return files.Count;
    }

    /// <summary>即将因形状改变而被删除的背景（供界面弹确认框）。</summary>
    public IReadOnlyList<StaleBackground> FindStaleBackgrounds()                // 找出将失效的背景 //
        => BackgroundAudit.FindStale(_config);

    /// <summary>保存配置并尝试通知运行时热重载。
    ///
    /// <paramref name="removeStaleBackgrounds"/> 为 true 时，先把形状已变的背景清掉
    /// （条目移除 + 文件进回收站）。界面会在弹确认框、用户点「确认」之后才这样调用；
    /// 点「取消」则根本不会走到这里 —— 取消 = 中止本次保存。</summary>
    public void Save(bool removeStaleBackgrounds = false)                       // 保存配置并通知运行时 //
    {
        int removed = 0;
        if (removeStaleBackgrounds) removed = BackgroundAudit.RemoveStale(_config);

        _config.Normalize();
        if (!ConfigStore.TrySave(_config))
        {
            Status("保存失败：无法写入配置文件");
            return;
        }

        bool delivered = IpcClient.NotifyReload();
        // 顺手清掉不再被任何槽位引用的背景文件（扇区数调小、替换背景都会留下孤儿）。
        // CollectUsed 会把两种模式的槽位都算上，因此不会误删「另一套」的图。
        BackgroundStore.PruneUnused(_config);

        if (removed > 0) RefreshBackgroundSlots();
        RedrawRequested?.Invoke();
        Status(delivered
            ? (removed > 0 ? $"已保存并删除 {removed} 张失效背景，运行时已热重载" : "已保存，运行时已热重载")
            : (removed > 0 ? $"已保存并删除 {removed} 张失效背景（运行时未运行）" : "已保存（运行时未运行，启动后自动生效）"));
        RefreshRuntimeStatus();
    }

    /// <summary>恢复默认配置并立即保存。</summary>
    public void ResetToDefault()                                                // 恢复默认配置 //
    {
        _config = WheelConfig.CreateDefault();
        RebuildCards();
        RebuildSpans();
        RefreshBackgroundSlots();
        WatchConfig();
        Raise(nameof(Config));
        RaiseAllStyle();
        MarkDirty();
        Save();
        Status("已恢复默认配置");
    }

    /// <summary>查询并刷新运行时连接状态。</summary>
    public void RefreshRuntimeStatus()                                          // 刷新运行时连接状态 //
    {
        var status = IpcClient.QueryStatus(400);
        if (status == null)
        {
            RuntimeText = "未运行";
            return;
        }
        RuntimeText = status.Paused ? "已暂停" : "接管中";
        if (!string.IsNullOrWhiteSpace(status.Material))
        {
            RuntimeText += " · " + status.Material;
        }
    }
}
