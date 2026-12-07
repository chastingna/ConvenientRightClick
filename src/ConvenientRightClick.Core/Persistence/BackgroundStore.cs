using System.IO;
using System.Windows.Media.Imaging;

namespace ConvenientRightClick.Core;

/// <summary>背景图文件的落盘位置管理。
///
/// 所有背景都存在 <c>%APPDATA%\ConvenientRightClick\backgrounds\</c> 下，配置里只记文件名。
/// 不引用用户原始路径：原图被移动、改名或删除时，引用原路径会让背景随机失效。
/// 存的是**截取后的成品**（带透明通道的 PNG），渲染端不需要再做任何变换。</summary>
public static class BackgroundStore
{
    /// <summary>仅供测试与离线工具：把背景目录重定向到临时目录。
    ///
    /// 为什么必须有这个口子：自检程序要真存一张图再走完整渲染，而默认目录是
    /// **用户的数据目录**。文件名的命名空间是「段号 + 形状指纹」，自检用的配置
    /// 完全可能撞上用户某个真实槽位的名字 —— 实测撞上过：自检把用户的图覆盖成
    /// 一张 64×64 的红方块，收尾再把它删掉。
    /// 生产代码**永远不设置**它，设为 null 即恢复默认。</summary>
    public static string? DirectoryOverride { get; set; }                       // 测试用目录重定向 //

    /// <summary>背景目录。</summary>
    public static string Directory                                              // 背景目录 //
    {
        get
        {
            string dir = DirectoryOverride ?? Path.Combine(ConfigStore.ConfigDirectory, "backgrounds");
            System.IO.Directory.CreateDirectory(dir);
            return dir;
        }
    }

    /// <summary>把文件名解析成完整路径；文件不存在时返回 null。</summary>
    public static string? Resolve(string? fileName)                             // 解析背景文件路径 //
    {
        if (string.IsNullOrWhiteSpace(fileName)) return null;
        try
        {
            // 只取文件名部分，避免配置被手改成相对路径逃出背景目录。
            string full = Path.Combine(Directory, Path.GetFileName(fileName));
            return File.Exists(full) ? full : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>加载背景图像；任何失败都返回 null（调用方据此退回材质内容）。</summary>
    public static BitmapSource? Load(string? fileName)                          // 加载背景图像 //
    {
        string? path = Resolve(fileName);
        if (path == null) return null;
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;   // 立刻读进内存，不锁定文件
            bmp.CreateOptions = BitmapCreateOptions.PreservePixelFormat;
            bmp.UriSource = new Uri(path, UriKind.Absolute);

            // 解码上限：文件里保留的是全分辨率（截取时按来源图出的图，可能上千像素），
            // 但轮盘上最多只画到几百物理像素。不设上限的话每帧都要重采样上千万像素，
            // 手势期间会明显掉帧。1024 已是被绘制尺寸的三倍以上，肉眼看不出差别。
            if (TryReadSize(path, out int w, out int h) && Math.Max(w, h) > DecodeLimit)
            {
                if (w >= h) bmp.DecodePixelWidth = DecodeLimit;
                else bmp.DecodePixelHeight = DecodeLimit;
            }

            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>解码长边上限。</summary>
    private const int DecodeLimit = 1024;

    /// <summary>只读图像头拿尺寸，不做完整解码。</summary>
    private static bool TryReadSize(string path, out int width, out int height)   // 读取图像尺寸 //
    {
        width = height = 0;
        try
        {
            var frame = BitmapFrame.Create(new Uri(path, UriKind.Absolute),
                BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
            width = frame.PixelWidth;
            height = frame.PixelHeight;
            return width > 0 && height > 0;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>把一张位图按索引存成背景文件（**同名直接覆盖**）。返回文件名，失败返回 null。
    ///
    /// 因为文件名由索引派生，「同一个形状只有一张图」是天然成立的：
    /// 重新截同一个槽位就是覆盖同名文件，不会堆出历史文件。</summary>
    public static string? Save(BitmapSource image, string? index)               // 按索引保存背景位图 //
    {
        try
        {
            string name = BackgroundFileNaming.FileNameFor(index);
            string path = Path.Combine(Directory, name);

            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(image));
            using (var fs = File.Create(path)) encoder.Save(fs);

            // 同名被覆盖，解码缓存必须失效，否则界面上还是旧图。
            Invalidate(name);
            return name;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>把旧的「槽位-时间戳」文件名迁移成「按索引派生」的名字，
    /// 并清掉条目里的遗留 `file` 字段（之后的 JSON 只留索引）。
    ///
    /// 只在设置程序启动时调用一次（运行时不该动文件）。整个 backgrounds 目录先复制一份到
    /// `_migrated-<时间>` 作为一次性保险 —— 改名是不可逆的。
    ///
    /// **返回被清掉遗留字段的条数**：为 0 时说明没有遗留，零磁盘操作（运行时每次读配置都会走这里）。
    /// 大于 0 时调用方应当保存一次配置，把 `file` 字段从 JSON 里去掉。</summary>
    public static int MigrateNames(WheelConfig config)                          // 迁移旧文件名 //
    {
        var entries = new List<BackgroundImageConfig>();
        void Add(BackgroundImageConfig? bg)
        {
            if (bg is { LegacyFileName: { Length: > 0 } }) entries.Add(bg);
        }

        Add(config.WheelBackground);
        Add(config.SettingsBackground);
        foreach (var seg in config.Segments)
        {
            Add(seg.BackgroundNormal);
            Add(seg.BackgroundSelected);
            if (seg.SubMenu is { } sub)
            {
                foreach (var item in sub.Items)
                {
                    Add(item.BackgroundNormal);
                    Add(item.BackgroundSelected);
                }
            }
        }
        if (entries.Count == 0) return 0;

        string? backup = null;
        int renamed = 0;
        foreach (var entry in entries)
        {
            string oldName = Path.GetFileName(entry.LegacyFileName!);
            string newName = entry.FileName;
            try
            {
                string oldPath = Path.Combine(Directory, oldName);
                string newPath = Path.Combine(Directory, newName);

                if (File.Exists(oldPath) && !string.Equals(oldName, newName, StringComparison.OrdinalIgnoreCase))
                {
                    // 第一次真的要改名时才做整体备份。
                    backup ??= BackupDirectory();
                    if (File.Exists(newPath))
                    {
                        // 目标已存在：保留目标（它本来就是按索引命名的），旧文件收进回收站。
                        Discard(oldName);
                    }
                    else
                    {
                        File.Move(oldPath, newPath);
                        Invalidate(oldName);
                    }
                    renamed++;
                }
            }
            catch (Exception)
            {
                // 单条失败不影响其它条。
            }
            finally
            {
                entry.LegacyFileName = null;
            }
        }

        DebugNote?.Invoke($"背景文件名迁移：备份={backup ?? "(无需备份)"} 改名={renamed} 条，清理遗留字段={entries.Count} 条");
        return entries.Count;
    }

    /// <summary>迁移前的整体备份目录；失败返回 null（此时仍继续迁移，只是少了保险）。</summary>
    private static string? BackupDirectory()                                    // 迁移前备份 //
    {
        try
        {
            string target = Path.Combine(Directory, $"_migrated-{DateTime.Now:yyyyMMddHHmmss}");
            System.IO.Directory.CreateDirectory(target);
            foreach (string file in System.IO.Directory.GetFiles(Directory, "bg-*.png"))
            {
                File.Copy(file, Path.Combine(target, Path.GetFileName(file)), overwrite: false);
            }
            return target;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>迁移过程的日志出口（由宿主程序注入，未注入则丢弃）。</summary>
    public static Action<string>? DebugNote { get; set; }

    // ── 解码缓存 ──────────────────────────────────────────────────────────────
    //
    // 渲染每帧都要取图，逐帧解码 PNG 会把帧率拖垮。文件名带时间戳、一图一名，
    // 因此按文件名缓存永远不会串味。

    private static readonly Dictionary<string, BitmapSource?> Cache =
        new(StringComparer.OrdinalIgnoreCase);
    private static readonly object Gate = new();

    /// <summary>按文件名取已解码的背景图（带缓存）。文件不存在时返回 null。</summary>
    public static BitmapSource? Get(string? fileName)                           // 取背景图（带缓存） //
    {
        if (string.IsNullOrWhiteSpace(fileName)) return null;
        lock (Gate)
        {
            if (Cache.TryGetValue(fileName, out var cached)) return cached;
            var loaded = Load(fileName);
            Cache[fileName] = loaded;
            return loaded;
        }
    }

    /// <summary>从缓存里丢掉某个文件（重新截取同名文件时用）。</summary>
    public static void Invalidate(string? fileName)                             // 让缓存失效 //
    {
        if (string.IsNullOrWhiteSpace(fileName)) return;
        lock (Gate) Cache.Remove(fileName);
    }

    /// <summary>清空解码缓存。</summary>
    public static void ClearCache()                                             // 清空缓存 //
    {
        lock (Gate) Cache.Clear();
    }

    /// <summary>弃用一个背景文件：移进 `backgrounds\.trash`，而不是直接删掉。
    ///
    /// 三个地方会调用它：替换某个槽位的图、用户手动清除、以及**形状变了自动清除**。
    /// 自动清除是用户没有直接下指令的一步，硬删的话一次误拖半径就再也找不回来了；
    /// 移进回收站让这一步可逆（回收站只留最近若干张，不会自己无限涨）。</summary>
    public static void Discard(string? fileName)                                // 弃用背景文件（进回收站） //
    {
        try
        {
            string? path = Resolve(fileName);
            if (path == null) return;
            string trash = Path.Combine(Directory, ".trash");
            System.IO.Directory.CreateDirectory(trash);
            string target = Path.Combine(trash, Path.GetFileName(path));
            if (File.Exists(target)) File.Delete(target);
            File.Move(path, target);
            Invalidate(fileName);
        }
        catch (Exception)
        {
            // 移不动不影响使用，最多留下一个原地的文件。
        }
    }

    /// <summary>收集配置里引用到的全部背景文件名。</summary>
    public static HashSet<string> CollectUsed(WheelConfig config)               // 收集被引用的背景文件 //
    {
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Add(BackgroundImageConfig? bg)
        {
            if (bg is { HasFile: true }) used.Add(Path.GetFileName(bg.FileName));
        }

        Add(config.WheelBackground);
        Add(config.SettingsBackground);
        foreach (var seg in config.Segments)
        {
            Add(seg.BackgroundNormal);
            Add(seg.BackgroundSelected);
            // 二级扇区的背景也算被引用：漏了的话清理孤儿时会把它们当垃圾收走。
            if (seg.SubMenu is { } sub)
            {
                foreach (var item in sub.Items)
                {
                    Add(item.BackgroundNormal);
                    Add(item.BackgroundSelected);
                }
            }
        }
        return used;
    }

    /// <summary>清理背景目录里不再被任何槽位引用的文件。
    ///
    /// 什么时候会留下孤儿：扇区数调小、用户直接替换了某个槽位的图。
    /// 不做这一步目录会一直涨，且用户看不出哪些文件还有用。
    ///
    /// **不直接删除，而是移进 `backgrounds\.trash`**：
    /// 「恢复默认」会把配置重置成没有任何背景，紧接着的这次清理就会把用户
    /// 刚截好的图全部抹掉，且不可恢复。移进回收站让这一步可逆
    /// （回收站只保留最近若干个文件，不会自己无限涨）。</summary>
    public static int PruneUnused(WheelConfig config)                           // 清理孤儿背景文件 //
    {
        try
        {
            var used = CollectUsed(config);
            string trash = Path.Combine(Directory, ".trash");
            int moved = 0;
            foreach (string path in System.IO.Directory.EnumerateFiles(Directory, "bg-*.png"))
            {
                if (used.Contains(Path.GetFileName(path))) continue;
                try
                {
                    System.IO.Directory.CreateDirectory(trash);
                    string target = Path.Combine(trash, Path.GetFileName(path));
                    if (File.Exists(target)) File.Delete(target);
                    File.Move(path, target);
                    moved++;
                }
                catch (Exception)
                {
                    // 移不动就留着，不影响使用。
                }
            }
            TrimTrash(trash);
            return moved;
        }
        catch (Exception)
        {
            return 0;
        }
    }

    /// <summary>回收站保留的文件个数上限。</summary>
    private const int TrashKeep = 60;

    /// <summary>回收站只留最近若干张，避免它自己无限涨。</summary>
    private static void TrimTrash(string trash)                                 // 裁剪回收站 //
    {
        try
        {
            if (!System.IO.Directory.Exists(trash)) return;
            var files = new DirectoryInfo(trash).GetFiles("bg-*.png");
            if (files.Length <= TrashKeep) return;
            Array.Sort(files, (a, b) => b.LastWriteTimeUtc.CompareTo(a.LastWriteTimeUtc));
            for (int i = TrashKeep; i < files.Length; i++)
            {
                try { files[i].Delete(); } catch (Exception) { }
            }
        }
        catch (Exception)
        {
        }
    }
}
