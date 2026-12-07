using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ConvenientRightClick.Contracts;
using ConvenientRightClick.Core;


namespace ConvenientRightClick.Settings;

/// <summary>主界面视图模型 —— 存档区：存档包列表、创建/改名/收藏/排序/载入。</summary>
public sealed partial class MainViewModel : ObservableObject
{
    // ── 存档区（P5）────────────────────────────────────────────────────────────
    //
    // 存档 = 一个 .rmpkg 包（内含 config.json + meta.json + backgrounds\）。
    // 元数据（名/时间/收藏/顺序）另存 archive\index.json，改名收藏排序不必重写大包。

    /// <summary>存档列表（收藏在前）。</summary>
    public ObservableCollection<ArchiveRow> Archives { get; } = new();

    /// <summary>存档区是否为空（列表里的占位提示用它）。</summary>
    public bool IsArchiveEmpty => Archives.Count == 0;

    private bool _canArchive = true;

    /// <summary>「存档」按钮是否可用 —— 点击后置灰 2 秒防连点。</summary>
    public bool CanArchive
    {
        get => _canArchive;
        private set => Set(ref _canArchive, value);
    }

    /// <summary>重新读取存档列表。</summary>
    public void RefreshArchives()                                               // 刷新存档列表 //
    {
        Archives.Clear();
        foreach (var item in ArchiveStore.List()) Archives.Add(new ArchiveRow(item));
        Raise(nameof(IsArchiveEmpty));
    }

    /// <summary>把当前配置存成一条存档，并做 2 秒按钮防连点。</summary>
    public void CreateArchive()                                                 // 存档当前配置 //
    {
        if (!CanArchive) return;

        // 先禁用按钮再干活：打包要复制几十 MB，期间再点是纯粹的浪费。
        CanArchive = false;
        var timer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(2),
        };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            CanArchive = true;
        };
        timer.Start();

        // 打包时用的是当前内存里的配置（可能还没保存），所以先落盘一次，保证包与配置一致。
        _config.Normalize();
        ConfigStore.TrySave(_config);

        var item = ArchiveStore.Create(_config);
        if (item == null)
        {
            Status("存档失败：无法写入存档区");
            return;
        }

        RefreshArchives();
        Status($"已存档：{item.Name}（{Archives.Count} 条）");
    }

    /// <summary>删除一条存档。</summary>
    public void DeleteArchive(ArchiveRow row)                                   // 删除存档 //
    {
        if (row.Favorite)
        {
            Status("收藏的存档不能删除，先取消收藏");
            return;
        }
        if (!ArchiveStore.Delete(row.Id))
        {
            Status("删除存档失败");
            return;
        }
        RefreshArchives();
        Status($"已删除存档：{row.Name}");
    }

    /// <summary>重命名一条存档。</summary>
    public void RenameArchive(ArchiveRow row, string newName)                   // 重命名存档 //
    {
        if (string.IsNullOrWhiteSpace(newName) || newName.Trim() == row.Name) return;
        if (!ArchiveStore.Rename(row.Id, newName))
        {
            Status("重命名失败");
            return;
        }
        RefreshArchives();
        Status($"存档已重命名为：{newName.Trim()}");
    }

    /// <summary>切换收藏。</summary>
    public void ToggleArchiveFavorite(ArchiveRow row)                           // 切换收藏 //
    {
        if (!ArchiveStore.SetFavorite(row.Id, !row.Favorite))
        {
            Status("收藏状态修改失败");
            return;
        }
        RefreshArchives();
        Status(row.Favorite ? $"已取消收藏：{row.Name}" : $"已收藏：{row.Name}（收藏后不可删除）");
    }

    /// <summary>按给定顺序保存排序（收藏组在前）。</summary>
    public void ReorderArchives(IReadOnlyList<string> orderedIds)               // 保存存档排序 //
    {
        if (!ArchiveStore.Reorder(orderedIds)) Status("排序保存失败");
    }

    /// <summary>载入一条存档：用它包里的配置与背景图**覆盖**当前设置。
    ///
    /// 覆盖是整份替换（配置 + 背景目录），覆盖前 ArchiveStore 会把当前那套备份到
    /// `_backup\载入前-&lt;时间&gt;\`。载入后要把整份内存状态重建一遍：
    /// 卡片、分区表、背景槽位、动画、以及预览的绑定。</summary>
    public bool LoadArchive(ArchiveRow row)                                     // 载入存档并覆盖 //
    {
        var loaded = ArchiveStore.LoadInto(row.Id, out string error);
        if (loaded == null)
        {
            Status($"载入失败：{error}");
            return false;
        }

        _config = loaded;
        RebuildCards();
        RebuildSpans();
        RefreshBackgroundSlots();
        RefreshArchives();
        WatchConfig();

        // 通知界面换掉整份配置（预览的依赖属性是绑在 Config 对象上的）。
        Raise(nameof(Config));
        Raise(nameof(SettingsBackgroundImage));
        RaiseAllStyle();
        RedrawRequested?.Invoke();

        // 让运行时也换成这一套。
        bool delivered = IpcClient.NotifyReload();
        Status(delivered
            ? $"已载入「{row.Name}」，运行时已热重载（覆盖前的配置已备份）"
            : $"已载入「{row.Name}」（运行时未运行，覆盖前的配置已备份）");
        RefreshRuntimeStatus();
        return true;
    }
}
