using System.IO;
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ConvenientRightClick.Core;

/// <summary>存档区里的一条存档。</summary>
public sealed class ArchiveItem
{
    /// <summary>稳定标识，同时是包文件名（不含扩展名）。**改名不动它**。</summary>
    [JsonPropertyName("id")]
    public string Id { get; set; } = string.Empty;

    /// <summary>用户可见名，默认是创建时刻 <c>YYYY-MM-DD-HH-MM-SS</c>。</summary>
    [JsonPropertyName("name")]
    public string Name { get; set; } = string.Empty;

    /// <summary>创建时间。</summary>
    [JsonPropertyName("created")]
    public DateTime Created { get; set; }

    /// <summary>创建时的功能区数量（长条上要显示）。</summary>
    [JsonPropertyName("segmentCount")]
    public int SegmentCount { get; set; }

    /// <summary>是否收藏（收藏的置顶、且不可删除）。</summary>
    [JsonPropertyName("favorite")]
    public bool Favorite { get; set; }

    /// <summary>组内排序序号。</summary>
    [JsonPropertyName("order")]
    public int Order { get; set; }

    /// <summary>包文件的字节数（由实际文件填充，不写进 json）。</summary>
    [JsonIgnore]
    public long SizeBytes { get; set; }

    /// <summary>包文件是否还在（被手工删掉时用来提示）。</summary>
    [JsonIgnore]
    public bool Exists { get; set; } = true;
}

/// <summary>存档区：把「当前配置 + 它用到的背景图」打成一个包，并可列出 / 改名 / 收藏 / 删除 / 排序。
///
/// 目录结构：
/// <code>
/// %APPDATA%\ConvenientRightClick\archive\
/// ├─ index.json                ← 元数据（名 / 时间 / 收藏 / 顺序）
/// └─ 20260920213005-ab12.rmpkg ← 包本体（zip：config.json + meta.json + backgrounds\）
/// </code>
///
/// 元数据放独立 json 而不是包内：改名 / 收藏 / 排序只改一个小文件，
/// 不必重写几十 MB 的压缩包。包内另存一份 `meta.json`，
/// 这样**导出给别人之后，那个包仍然自带它的名字与时间**。</summary>
public static class ArchiveStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    private static readonly object Gate = new();

    /// <summary>包扩展名（本质是 zip，方便与普通 zip 区分）。</summary>
    public const string PackageExtension = ".rmpkg";

    /// <summary>存档目录。</summary>
    public static string ArchiveDirectory                                      // 存档目录 //
    {
        get
        {
            string dir = Path.Combine(ConfigStore.ConfigDirectory, "archive");
            System.IO.Directory.CreateDirectory(dir);
            return dir;
        }
    }

    private static string IndexPath => Path.Combine(ArchiveDirectory, "index.json");

    /// <summary>包文件完整路径。</summary>
    public static string PackagePath(string id) => Path.Combine(ArchiveDirectory, id + PackageExtension);

    // ── 索引读写 ──────────────────────────────────────────────────────────────

    private sealed class IndexFile
    {
        [JsonPropertyName("version")] public int Version { get; set; } = 1;
        [JsonPropertyName("items")] public List<ArchiveItem> Items { get; set; } = new();
    }

    private static IndexFile ReadIndex()                                        // 读索引 //
    {
        try
        {
            if (File.Exists(IndexPath))
            {
                var index = JsonSerializer.Deserialize<IndexFile>(File.ReadAllText(IndexPath), Options);
                if (index != null) return index;
            }
        }
        catch (Exception)
        {
            // 索引损坏就当作空 —— 包文件还在，用户至少能看到"包丢了记录"而不是程序起不来。
        }
        return new IndexFile();
    }

    private static bool WriteIndex(IndexFile index)                             // 写索引（原子写） //
    {
        try
        {
            string json = JsonSerializer.Serialize(index, Options);
            string tmp = IndexPath + ".tmp";
            File.WriteAllText(tmp, json);
            if (File.Exists(IndexPath)) File.Replace(tmp, IndexPath, null);
            else File.Move(tmp, IndexPath);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>列出全部存档：收藏在前、各组内按 order 排；同时补上文件大小与是否还在。</summary>
    public static List<ArchiveItem> List()                                      // 列出全部存档 //
    {
        lock (Gate)
        {
            var index = ReadIndex();
            foreach (var item in index.Items)
            {
                string path = PackagePath(item.Id);
                var info = new FileInfo(path);
                item.Exists = info.Exists;
                item.SizeBytes = info.Exists ? info.Length : 0;
            }

            return index.Items
                .OrderByDescending(i => i.Favorite)
                .ThenBy(i => i.Order)
                .ThenByDescending(i => i.Created)
                .ToList();
        }
    }

    // ── 创建 ──────────────────────────────────────────────────────────────────

    /// <summary>把当前配置打包成一条存档。名字为空时用 <c>YYYY-MM-DD-HH-MM-SS</c>。</summary>
    public static ArchiveItem? Create(WheelConfig config, string? name = null)   // 打包当前配置 //
    {
        lock (Gate)
        {
            try
            {
                var index = ReadIndex();
                string id = DateTime.Now.ToString("yyyyMMddHHmmss") + "-" +
                            Guid.NewGuid().ToString("N")[..4];
                string display = UniqueName(index, string.IsNullOrWhiteSpace(name)
                    ? DateTime.Now.ToString("yyyy-MM-dd-HH-mm-ss")
                    : name.Trim());

                string package = PackagePath(id);
                var used = BackgroundStore.CollectUsed(config);

                using (var zip = ZipFile.Open(package, ZipArchiveMode.Create))
                {
                    WriteEntry(zip, "config.json", JsonSerializer.Serialize(config, Options));
                    WriteEntry(zip, "meta.json", JsonSerializer.Serialize(new ArchiveMeta
                    {
                        Name = display,
                        Created = DateTime.Now,
                        SegmentCount = config.Segments.Count,
                    }, Options));

                    foreach (string file in used)
                    {
                        string? source = BackgroundStore.Resolve(file);
                        if (source != null) zip.CreateEntryFromFile(source, "backgrounds/" + file);
                    }
                }

                var item = new ArchiveItem
                {
                    Id = id,
                    Name = display,
                    Created = DateTime.Now,
                    SegmentCount = config.Segments.Count,
                    Favorite = false,
                    Order = NextOrder(index, favorite: false),
                };
                index.Items.Add(item);
                WriteIndex(index);
                return item;
            }
            catch (Exception)
            {
                return null;
            }
        }

        // 包内 meta：导出给别人之后，那个包仍然自带名字与时间。
        static void WriteEntry(ZipArchive zip, string name, string content)
        {
            var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
            using var stream = entry.Open();
            using var writer = new StreamWriter(stream);
            writer.Write(content);
        }
    }

    /// <summary>包内元数据。</summary>
    private sealed class ArchiveMeta
    {
        [JsonPropertyName("name")] public string Name { get; set; } = string.Empty;
        [JsonPropertyName("created")] public DateTime Created { get; set; }
        [JsonPropertyName("segmentCount")] public int SegmentCount { get; set; }
    }

    /// <summary>同名时自动加 -2 / -3。</summary>
    private static string UniqueName(IndexFile index, string wanted)             // 生成不重名的名字 //
    {
        var taken = new HashSet<string>(index.Items.Select(i => i.Name), StringComparer.OrdinalIgnoreCase);
        if (!taken.Contains(wanted)) return wanted;
        for (int i = 2; i < 1000; i++)
        {
            string candidate = $"{wanted}-{i}";
            if (!taken.Contains(candidate)) return candidate;
        }
        return wanted + "-" + Guid.NewGuid().ToString("N")[..4];
    }

    /// <summary>取某一组的下一个排序号。</summary>
    private static int NextOrder(IndexFile index, bool favorite)                 // 取下一个排序号 //
        => index.Items.Where(i => i.Favorite == favorite).Select(i => i.Order + 1).DefaultIfEmpty(0).Max();

    // ── 元数据操作 ────────────────────────────────────────────────────────────

    /// <summary>改名。</summary>
    public static bool Rename(string id, string newName)                        // 存档改名 //
    {
        lock (Gate)
        {
            var index = ReadIndex();
            var item = index.Items.FirstOrDefault(i => i.Id == id);
            if (item == null || string.IsNullOrWhiteSpace(newName)) return false;
            item.Name = UniqueName(index, newName.Trim());
            return WriteIndex(index);
        }
    }

    /// <summary>设置收藏。</summary>
    public static bool SetFavorite(string id, bool favorite)                    // 设置收藏 //
    {
        lock (Gate)
        {
            var index = ReadIndex();
            var item = index.Items.FirstOrDefault(i => i.Id == id);
            if (item == null || item.Favorite == favorite) return false;
            item.Favorite = favorite;
            item.Order = NextOrder(index, favorite);
            return WriteIndex(index);
        }
    }

    /// <summary>删除一条存档（收藏的拒绝删除）。</summary>
    public static bool Delete(string id)                                        // 删除存档 //
    {
        lock (Gate)
        {
            var index = ReadIndex();
            var item = index.Items.FirstOrDefault(i => i.Id == id);
            if (item == null || item.Favorite) return false;      // 收藏不可删
            index.Items.Remove(item);
            WriteIndex(index);
            try
            {
                string path = PackagePath(id);
                if (File.Exists(path)) File.Delete(path);
            }
            catch (Exception)
            {
                // 包删不掉不影响记录已移除
            }
            return true;
        }
    }

    /// <summary>按给定顺序重排（收藏组在前、非收藏组在后，由调用方保证）。</summary>
    public static bool Reorder(IReadOnlyList<string> orderedIds)                // 重排存档 //
    {
        lock (Gate)
        {
            var index = ReadIndex();
            var map = index.Items.ToDictionary(i => i.Id);
            for (int i = 0; i < orderedIds.Count; i++)
            {
                if (map.TryGetValue(orderedIds[i], out var item)) item.Order = i;
            }
            return WriteIndex(index);
        }
    }

    // ── 导出 / 导入 ───────────────────────────────────────────────────────────

    /// <summary>把一条存档另存到指定路径。</summary>
    public static bool Export(string id, string targetPath)                     // 导出存档 //
    {
        try
        {
            string source = PackagePath(id);
            if (!File.Exists(source)) return false;
            File.Copy(source, targetPath, overwrite: true);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>把一个包放进存档区（**不动当前配置**）。包内 meta.json 里的名字会被沿用。</summary>
    public static ArchiveItem? Import(string packagePath)                       // 导入存档包 //
    {
        lock (Gate)
        {
            try
            {
                if (!File.Exists(packagePath)) return null;
                var index = ReadIndex();

                string id = DateTime.Now.ToString("yyyyMMddHHmmss") + "-" +
                            Guid.NewGuid().ToString("N")[..4];

                string name = Path.GetFileNameWithoutExtension(packagePath);
                DateTime created = DateTime.Now;
                int segments = 0;
                using (var zip = ZipFile.OpenRead(packagePath))
                {
                    var meta = zip.GetEntry("meta.json");
                    if (meta != null)
                    {
                        using var stream = meta.Open();
                        using var reader = new StreamReader(stream);
                        var parsed = JsonSerializer.Deserialize<ArchiveMeta>(reader.ReadToEnd(), Options);
                        if (parsed != null)
                        {
                            if (!string.IsNullOrWhiteSpace(parsed.Name)) name = parsed.Name;
                            created = parsed.Created;
                            segments = parsed.SegmentCount;
                        }
                    }
                }

                File.Copy(packagePath, PackagePath(id), overwrite: false);

                var item = new ArchiveItem
                {
                    Id = id,
                    Name = UniqueName(index, name),
                    Created = created,
                    SegmentCount = segments,
                    Favorite = false,
                    Order = NextOrder(index, favorite: false),
                };
                index.Items.Add(item);
                WriteIndex(index);
                return item;
            }
            catch (Exception)
            {
                return null;
            }
        }
    }

    // ── 载入（覆盖当前配置）────────────────────────────────────────────────────

    /// <summary>载入前备份的目录。</summary>
    public static string BackupDirectory                                        // 备份目录 //
        => Path.Combine(ConfigStore.ConfigDirectory, "_backup");

    /// <summary>保留最近几份「载入前」备份。</summary>
    private const int BackupsToKeep = 5;

    /// <summary>用存档包里的配置与背景图**覆盖**当前配置与背景目录。
    ///
    /// 覆盖前会把当前那套整份备份到 `_backup\载入前-<时间>\`（只留最近 <see cref="BackupsToKeep"/> 份）。
    /// 覆盖是整份替换，不是合并：包里的背景目录直接顶替当前的，因此「一个形状一张图」不会被两套冲在一起。
    ///
    /// 返回载入后的配置；失败时 <paramref name="error"/> 给出原因。</summary>
    public static WheelConfig? LoadInto(string id, out string error)            // 载入存档并覆盖 //
    {
        error = string.Empty;
        string package = PackagePath(id);
        if (!File.Exists(package)) { error = "包文件不存在（可能已被手工删除）"; return null; }

        string temp = Path.Combine(Path.GetTempPath(), "ConvenientRightClick-load-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            ZipFile.ExtractToDirectory(package, temp);

            string configPath = Path.Combine(temp, "config.json");
            if (!File.Exists(configPath)) { error = "包里没有 config.json，不是有效的存档包"; return null; }

            var loaded = JsonSerializer.Deserialize<WheelConfig>(File.ReadAllText(configPath), Options);
            if (loaded == null) { error = "包里的 config.json 无法解析"; return null; }
            loaded.Normalize();

            BackupCurrent();

            // 整份顶替背景目录：先撤掉当前生效的图（已经在备份里了），再铺开包里的。
            string dest = BackgroundStore.Directory;
            foreach (string file in System.IO.Directory.GetFiles(dest, "bg-*.png"))
            {
                try { File.Delete(file); } catch (Exception) { }
            }
            string from = Path.Combine(temp, "backgrounds");
            if (System.IO.Directory.Exists(from))
            {
                foreach (string file in System.IO.Directory.GetFiles(from))
                {
                    File.Copy(file, Path.Combine(dest, Path.GetFileName(file)), overwrite: true);
                }
            }

            if (!ConfigStore.TrySave(loaded)) { error = "配置写入失败"; return null; }

            // 解码缓存必须清掉：文件名相同但内容已经是另一套了。
            BackgroundStore.ClearCache();
            return loaded;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return null;
        }
        finally
        {
            try { if (System.IO.Directory.Exists(temp)) System.IO.Directory.Delete(temp, true); } catch (Exception) { }
        }
    }

    /// <summary>把当前的配置与背景图整份备份一份。</summary>
    private static void BackupCurrent()                                         // 备份当前配置与背景 //
    {
        try
        {
            string dir = Path.Combine(BackupDirectory, "载入前-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"));
            System.IO.Directory.CreateDirectory(dir);

            if (File.Exists(ConfigStore.ConfigPath))
            {
                File.Copy(ConfigStore.ConfigPath, Path.Combine(dir, "config.json"), overwrite: true);
            }
            string bg = BackgroundStore.Directory;
            foreach (string file in System.IO.Directory.GetFiles(bg, "bg-*.png"))
            {
                File.Copy(file, Path.Combine(dir, Path.GetFileName(file)), overwrite: true);
            }

            PruneBackups();
        }
        catch (Exception)
        {
            // 备份失败不阻断载入：它是保险，不是前置条件。
        }
    }

    /// <summary>只留最近几份备份，避免它自己无限涨。</summary>
    private static void PruneBackups()                                          // 裁剪备份目录 //
    {
        try
        {
            if (!System.IO.Directory.Exists(BackupDirectory)) return;
            var dirs = new DirectoryInfo(BackupDirectory).GetDirectories("载入前-*");
            if (dirs.Length <= BackupsToKeep) return;
            Array.Sort(dirs, (a, b) => b.LastWriteTimeUtc.CompareTo(a.LastWriteTimeUtc));
            for (int i = BackupsToKeep; i < dirs.Length; i++)
            {
                try { dirs[i].Delete(true); } catch (Exception) { }
            }
        }
        catch (Exception)
        {
        }
    }
}
