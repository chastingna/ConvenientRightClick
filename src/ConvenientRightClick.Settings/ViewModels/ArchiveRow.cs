using ConvenientRightClick.Core;

namespace ConvenientRightClick.Settings;

/// <summary>存档列表里的一条（界面用）。</summary>
public sealed class ArchiveRow : ObservableObject
{
    /// <summary>由存档条目构造。</summary>
    public ArchiveRow(ArchiveItem item)                                         // 构造存档长条 //
    {
        Id = item.Id;
        Source = item;
        Name = item.Name;
        Created = item.Created;
        SegmentCount = item.SegmentCount;
        Favorite = item.Favorite;
        SizeBytes = item.SizeBytes;
        Exists = item.Exists;
    }

    /// <summary>存档标识。</summary>
    public string Id { get; }

    /// <summary>原始条目。</summary>
    public ArchiveItem Source { get; }

    private string _name = string.Empty;
    private bool _favorite;
    private bool _editing;
    private bool _dragging;

    /// <summary>存档名（可改名）。</summary>
    public string Name
    {
        get => _name;
        set => Set(ref _name, value);
    }

    /// <summary>创建时间。</summary>
    public DateTime Created { get; }

    /// <summary>功能区数量。</summary>
    public int SegmentCount { get; }

    /// <summary>包体积（字节）。</summary>
    public long SizeBytes { get; }

    /// <summary>包文件是否还在。</summary>
    public bool Exists { get; }

    /// <summary>是否收藏。</summary>
    public bool Favorite
    {
        get => _favorite;
        set
        {
            if (Set(ref _favorite, value))
            {
                Raise(nameof(StarGlyph));
                Raise(nameof(TrashEnabled));
            }
        }
    }

    /// <summary>是否处于改名编辑态。</summary>
    public bool Editing
    {
        get => _editing;
        set => Set(ref _editing, value);
    }

    /// <summary>是否正在被拖动排序（用于显示拖拽态）。</summary>
    public bool Dragging
    {
        get => _dragging;
        set => Set(ref _dragging, value);
    }

    /// <summary>星标字符。</summary>
    public string StarGlyph => _favorite ? "★" : "☆";

    /// <summary>收藏的不能删除（垃圾桶变淡且不可点）。</summary>
    public bool TrashEnabled => !_favorite;

    /// <summary>时间展示文本。</summary>
    public string CreatedText => Created.ToString("yyyy-MM-dd HH:mm:ss");

    /// <summary>功能区数量展示文本。</summary>
    public string SegmentText => Exists ? $"{SegmentCount} 扇区" : "包已丢失";

    /// <summary>体积展示文本：小于 1 MB 用 KB，否则用 MB。</summary>
    public string SizeText
    {
        get
        {
            if (!Exists) return "—";
            double kb = SizeBytes / 1024.0;
            return kb < 1024 ? $"{kb:0} KB" : $"{kb / 1024.0:0.##} MB";
        }
    }
}
