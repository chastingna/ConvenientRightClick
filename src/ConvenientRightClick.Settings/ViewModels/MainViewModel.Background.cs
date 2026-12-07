using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ConvenientRightClick.Contracts;
using ConvenientRightClick.Core;


namespace ConvenientRightClick.Settings;

/// <summary>主界面视图模型 —— 背景：轮盘背景 / 逐功能区背景 / 设置界面背景。</summary>
public sealed partial class MainViewModel : ObservableObject
{
    // ── 背景 ──────────────────────────────────────────────────────────────────
    //
    // 「轮盘背景」与「轮盘功能区背景」**互斥**：靠 BackgroundMode 二选一。
    // 两套数据都保留，只渲染当前模式 —— 来回切换不会把已经截好的图弄丢。

    /// <summary>逐功能区的背景槽位（功能区数 × 2：未选中 / 选中）。</summary>
    public ObservableCollection<BackgroundSlot> BackgroundSlots { get; } = new();

    /// <summary>背景模式下拉索引：0 = 整个轮盘一个背景，1 = 每个功能区独立背景。</summary>
    public int BackgroundModeIndex
    {
        get => (int)_config.BackgroundMode;
        set
        {
            var mode = value == 1 ? WheelBackgroundMode.PerSegment : WheelBackgroundMode.Whole;
            if (_config.BackgroundMode == mode) return;
            _config.BackgroundMode = mode;
            Raise();
            Raise(nameof(IsWholeBackground));
            Raise(nameof(IsPerSegmentBackground));
            RefreshBackgroundSlots();
            MarkDirty();
            RedrawRequested?.Invoke();
        }
    }

    /// <summary>是否采用「整个轮盘一个背景」。</summary>
    public bool IsWholeBackground => _config.BackgroundMode == WheelBackgroundMode.Whole;

    /// <summary>是否采用「每个功能区独立背景」。</summary>
    public bool IsPerSegmentBackground => _config.BackgroundMode == WheelBackgroundMode.PerSegment;

    /// <summary>整盘背景状态文本。</summary>
    public string WheelBackgroundText => Describe(_config.WheelBackground,
        SegmentShapeSignature.WholeBackdrop(_config));

    /// <summary>设置界面背景状态文本。</summary>
    public string SettingsBackgroundText =>
        _config.SettingsBackground is { HasFile: true }
            ? (BackgroundStore.Resolve(_config.SettingsBackground.FileName) == null ? "背景文件缺失" : "已设置")
            : "未设置";

    /// <summary>设置界面背景图（供主窗口直接用作自身背景）。</summary>
    public BitmapSource? SettingsBackgroundImage =>
        _config.SettingsBackground is { HasFile: true }
            ? BackgroundStore.Get(_config.SettingsBackground.FileName)
            : null;

    /// <summary>把状态枚举翻成中文。</summary>
    private static string Describe(BackgroundImageConfig? entry, string signature)
        => BackgroundResolver.Inspect(entry, signature) switch
        {
            BackgroundState.Ready => "已设置",
            BackgroundState.ShapeChanged => "形状已改，暂停使用",
            BackgroundState.FileMissing => "背景文件缺失",
            _ => "未设置",
        };

    /// <summary>取某个背景目标的轮廓（截取窗口按它画边框）。segmentIndex 为 -1 表示整盘。</summary>
    public BackgroundOutline? OutlineFor(int segmentIndex, bool selected)       // 取背景目标轮廓 //
        => segmentIndex < 0
            ? BackgroundOutlines.ForWheelBackdrop(_config)
            : BackgroundOutlines.ForSegment(_config, segmentIndex, selected);

    /// <summary>取某个背景目标的形状指纹。</summary>
    public string SignatureFor(int segmentIndex, bool selected)                 // 取形状指纹 //
        => segmentIndex < 0
            ? SegmentShapeSignature.WholeBackdrop(_config)
            : SegmentShapeSignature.Of(_config, segmentIndex, selected);

    /// <summary>把一个槽位的现有背景文件移进回收站（替换背景时调用，避免留下孤儿文件）。</summary>
    private static void DropFile(BackgroundImageConfig? entry)                  // 弃用槽位旧文件 //
    {
        if (entry is { HasFile: true }) BackgroundStore.Discard(entry.FileName);
    }

    /// <summary>写入某个功能区的背景。
    /// 文件名由形状指纹派生，所以「重新截同一个功能区」就是覆盖同名文件，不会堆历史。</summary>
    public void ApplySegmentBackground(int index, bool selected, BitmapSource image)   // 写入功能区背景 //
    {
        if (index < 0 || index >= _config.Segments.Count) return;

        string shape = SegmentShapeSignature.Of(_config, index, selected);
        if (BackgroundStore.Save(image, shape) == null)
        {
            Status("背景保存失败：无法写入背景目录");
            return;
        }

        _config.Segments[index].SetBackground(selected, new BackgroundImageConfig
        {
            ShapeSignature = shape,
        });
        AfterBackgroundChanged($"功能区 {index + 1} 的{(selected ? "选中" : "未选中")}背景已设置");
    }

    /// <summary>写入整盘背景。</summary>
    public void ApplyWheelBackground(BitmapSource image)                        // 写入整盘背景 //
    {
        string shape = SegmentShapeSignature.WholeBackdrop(_config);
        if (BackgroundStore.Save(image, shape) == null)
        {
            Status("背景保存失败：无法写入背景目录");
            return;
        }
        _config.WheelBackground = new BackgroundImageConfig { ShapeSignature = shape };
        AfterBackgroundChanged("轮盘背景已设置");
    }

    /// <summary>写入设置界面背景。</summary>
    public void ApplySettingsBackground(BitmapSource image)                     // 写入设置界面背景 //
    {
        // 设置界面背景不随轮盘形状变，用一个固定索引占位。
        if (BackgroundStore.Save(image, BackgroundFileNaming.SettingsIndex) == null)
        {
            Status("背景保存失败：无法写入背景目录");
            return;
        }
        _config.SettingsBackground = new BackgroundImageConfig
        {
            ShapeSignature = BackgroundFileNaming.SettingsIndex,
        };
        AfterBackgroundChanged("设置界面背景已设置");
    }

    /// <summary>清除某个功能区的背景。</summary>
    public void ClearSegmentBackground(int index, bool selected)                // 清除功能区背景 //
    {
        if (index < 0 || index >= _config.Segments.Count) return;
        var entry = _config.Segments[index].BackgroundFor(selected);
        if (entry == null) return;
        DropFile(entry);
        _config.Segments[index].SetBackground(selected, null);
        AfterBackgroundChanged($"功能区 {index + 1} 的{(selected ? "选中" : "未选中")}背景已清除");
    }

    /// <summary>清除整盘背景。</summary>
    public void ClearWheelBackground()                                          // 清除整盘背景 //
    {
        if (_config.WheelBackground == null) return;
        DropFile(_config.WheelBackground);
        _config.WheelBackground = null;
        AfterBackgroundChanged("轮盘背景已清除");
    }

    /// <summary>清除设置界面背景。</summary>
    public void ClearSettingsBackground()                                       // 清除设置界面背景 //
    {
        if (_config.SettingsBackground == null) return;
        DropFile(_config.SettingsBackground);
        _config.SettingsBackground = null;
        AfterBackgroundChanged("设置界面背景已清除");
    }

    /// <summary>背景改动后的收尾：刷新槽位、重绘预览、写盘并通知运行时。</summary>
    private void AfterBackgroundChanged(string message)                         // 背景改动收尾 //
    {
        RefreshBackgroundSlots();
        Raise(nameof(WheelBackgroundText));
        Raise(nameof(SettingsBackgroundText));
        Raise(nameof(SettingsBackgroundImage));
        RedrawRequested?.Invoke();
        Save();
        Status(message);
    }

    /// <summary>按当前功能区数量重建背景槽位并刷新状态文本。</summary>
    public void RefreshBackgroundSlots()                                        // 刷新背景槽位 //
    {
        int want = _config.Segments.Count * 2;
        if (BackgroundSlots.Count != want)
        {
            BackgroundSlots.Clear();
            for (int i = 0; i < _config.Segments.Count; i++)
            {
                BackgroundSlots.Add(new BackgroundSlot(i, selected: false));
                BackgroundSlots.Add(new BackgroundSlot(i, selected: true));
            }
        }

        for (int i = 0; i < _config.Segments.Count; i++)
        {
            for (int s = 0; s < 2; s++)
            {
                int slotIndex = i * 2 + s;
                if (slotIndex >= BackgroundSlots.Count) break;
                bool selected = s == 1;
                BackgroundSlots[slotIndex].Refresh(BackgroundResolver.Inspect(
                    _config.Segments[i].BackgroundFor(selected),
                    SegmentShapeSignature.Of(_config, i, selected)));
            }
        }

        Raise(nameof(WheelBackgroundText));
        Raise(nameof(SettingsBackgroundText));
    }

    /// <summary>当前选中的功能卡片索引。</summary>
    public int SelectedCardIndex
    {
        get => _selectedCardIndex;
        set
        {
            if (Set(ref _selectedCardIndex, value))
            {
                SyncCardSelection();
                RefreshActionParameterState();
            }
        }
    }
}
