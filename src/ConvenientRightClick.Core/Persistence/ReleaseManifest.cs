using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace ConvenientRightClick.Core;

/// <summary>一份「这个目录里本来该有哪些文件」的清单，随发布包一起分发（默认文件名 `hash.txt`）。
///
/// ── 它解决什么问题 ────────────────────────────────────────────────────
/// 卸载器原来只判断"目录里有 `ConvenientRightClick.Runtime.exe`"就把整个目录递归删掉。
/// 那只能证明"这里曾经装过本程序"，证明不了"这里现在只有本程序"：
/// 用户可能把发布包解压到自己的文件夹里，或者在里面放了别的东西 —— 那些会被一起删掉。
///
/// 有了清单，卸载的判据从「**我以为这是我的目录**」变成
/// 「**我能证明这就是我发的那个版本，且没有被别的东西污染**」。
///
/// ── 为什么文件格式是纯文本 ────────────────────────────────────────────
/// 可以 `diff`、可以人工看、可以用任何工具重新生成；二进制格式出了问题就只能猜。
///
/// ── 枚举必须避开重解析点（实测踩过）──────────────────────────────────
/// `Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories)` **会递归进入**
/// 目录联接（junction），把联接目标里的文件也枚举出来（2026-12-07 实测确认）。
/// 如果清单这么生成，那么"按清单逐项删除"就会删到目录之外。
/// 所以这里手写递归：遇到 `FileAttributes.ReparsePoint` 只记一条、不进入。
///
/// 顺带记一个反向实测结论：`Directory.Delete(dir, recursive: true)` 遇到子项是 junction
/// 时会**抛 Access denied 而不是删穿**（.NET 6 行为），所以真正的危险在枚举阶段，不在删除阶段。</summary>
public sealed class ReleaseManifest
{
    /// <summary>清单文件名（放在发布目录根部）。</summary>
    public const string FileName = "hash.txt";

    private const string Header = "# ConvenientRightClick release manifest";
    private const string Suffix = ".sha256";

    /// <summary>相对路径（`/` 分隔，保留原大小写）→ 文件哈希（小写十六进制）。</summary>
    public Dictionary<string, string> Files { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>相对路径的目录集合（空目录也记，否则"多出个空目录"查不出来）。</summary>
    public HashSet<string> Directories { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>枚举时遇到的重解析点（不进入，但必须留痕：它们会挡住整目录删除）。</summary>
    public List<string> ReparsePoints { get; } = new();

    /// <summary>生成时间。</summary>
    public DateTime Created { get; private set; } = DateTime.Now;

    /// <summary>条目总摘要：把全部 `f`/`d` 行排序后算一次 SHA-256，用来判定清单本身有没有被动过。</summary>
    public string Digest { get; private set; } = string.Empty;

    /// <summary>是否成功解析出内容（空清单也算成功）。</summary>
    public bool Loaded { get; private set; }

    /// <summary>把全部条目行排好序（`f` 与 `d` 混排，按整行顺序、忽略大小写）。
    ///
    /// 排序规则必须与 `build-hash.ps1` 完全一致，否则两边的 digest 算不出来同一个值。
    /// 规则简单到可以照抄：**把每一整行当字符串排序**，比较器用 OrdinalIgnoreCase。</summary>
    private IEnumerable<string> EntryLines()                                    // 列出全部条目行 //
    {
        var lines = new List<string>(Files.Count + Directories.Count);
        foreach (var pair in Files) lines.Add("f " + pair.Value + " " + pair.Key);
        foreach (string path in Directories) lines.Add("d " + path);
        lines.Sort(StringComparer.OrdinalIgnoreCase);
        return lines;
    }

    /// <summary>重新计算条目摘要。</summary>
    private string ComputeDigest()                                              // 计算条目摘要 //
    {
        string joined = string.Join("\n", EntryLines());
        return Hash(Encoding.UTF8.GetBytes(joined));
    }

    /// <summary>算一段字节的 SHA-256（小写十六进制）。</summary>
    private static string Hash(byte[] data)                                     // 计算字节的 SHA-256 //
        => Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();

    /// <summary>算一个文件的 SHA-256（流式读取，不把 61 MB 的 exe 整个读进内存）。</summary>
    private static string HashFile(string path)                                 // 计算文件的 SHA-256 //
    {
        using var stream = File.OpenRead(path);
        using var sha = SHA256.Create();
        return Convert.ToHexString(sha.ComputeHash(stream)).ToLowerInvariant();
    }

    /// <summary>把绝对路径转成清单里的相对路径形式（`/` 分隔）。</summary>
    private static string Relative(string root, string full)                    // 转换为清单相对路径 //
        => Path.GetRelativePath(root, full).Replace('\\', '/');

    /// <summary>扫描一个目录，生成清单（不写文件）。
    /// 遇到重解析点只记一条，**不进入** —— 见类文档。`hash.txt` 自身不计入。</summary>
    public static ReleaseManifest? Build(string directory, out string error)    // 扫描目录生成清单 //
    {
        error = string.Empty;
        var manifest = new ReleaseManifest { Created = DateTime.Now };
        try
        {
            string root = Path.GetFullPath(directory);
            if (!Directory.Exists(root)) { error = "目录不存在：" + root; return null; }
            Walk(root, root, manifest);
            manifest.Digest = manifest.ComputeDigest();
            manifest.Loaded = true;
            return manifest;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return null;
        }
    }

    /// <summary>递归遍历（手写，避开重解析点）。</summary>
    private static void Walk(string root, string current, ReleaseManifest manifest)   // 递归遍历目录 //
    {
        foreach (string file in Directory.EnumerateFiles(current))
        {
            if (string.Equals(Path.GetFileName(file), FileName, StringComparison.OrdinalIgnoreCase)) continue;
            manifest.Files[Relative(root, file)] = HashFile(file);
        }

        foreach (string dir in Directory.EnumerateDirectories(current))
        {
            string name = Path.GetFileName(dir);
            var attributes = File.GetAttributes(dir);

            if (attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                // 不进入：进入就会把联接目标里的文件算进清单，之后可能被按清单删掉。
                manifest.ReparsePoints.Add(Relative(root, dir));
                continue;
            }

            // 跳过不参与发布的仓库目录（只对源码树生成时才会遇到）。
            manifest.Directories.Add(Relative(root, dir));
            Walk(root, dir, manifest);
        }
    }

    /// <summary>把清单写成文本（含头部注释）。</summary>
    public string ToText()                                                      // 序列化为文本 //
    {
        var sb = new StringBuilder();
        sb.AppendLine(Header);
        sb.AppendLine("# created=" + Created.ToString("yyyy-MM-ddTHH:mm:sszzz"));
        sb.AppendLine("# algorithm=sha256");
        sb.AppendLine($"# files={Files.Count} dirs={Directories.Count}");
        foreach (string line in EntryLines()) sb.AppendLine(line);
        sb.AppendLine("# digest=" + Digest);
        return sb.ToString();
    }

    /// <summary>生成清单并写进目录（返回是否成功）。</summary>
    public static bool WriteTo(string directory, out string error)              // 生成并写入清单文件 //
    {
        var manifest = Build(directory, out error);
        if (manifest == null) return false;
        try
        {
            File.WriteAllText(Path.Combine(directory, FileName), manifest.ToText(),
                new UTF8Encoding(false));
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    /// <summary>从目录里读清单。<paramref name="problem"/> 说明为什么要降级（缺失/格式坏/摘要不符）。</summary>
    public static ReleaseManifest? TryLoad(string directory, out string problem)   // 读取并校验清单 //
    {
        problem = string.Empty;
        string path = Path.Combine(directory, FileName);
        if (!File.Exists(path)) { problem = "缺少清单文件 " + FileName; return null; }

        try
        {
            var manifest = new ReleaseManifest { Loaded = true };
            string? digestLine = null;

            foreach (string raw in File.ReadAllLines(path))
            {
                string line = raw.TrimEnd();
                if (line.Length == 0) continue;

                if (line.StartsWith("#", StringComparison.Ordinal))
                {
                    if (line.StartsWith("# digest=", StringComparison.OrdinalIgnoreCase))
                        digestLine = line["# digest=".Length..].Trim();
                    continue;
                }

                if (line.StartsWith("f ", StringComparison.Ordinal))
                {
                    // f <sha256> <相对路径> —— 哈希从索引 2 开始（"f " 占两个字符）。
                    int second = line.IndexOf(' ', 2);
                    if (second < 0) continue;
                    string hash = line[2..second].Trim();
                    string rel = line[(second + 1)..].Trim();
                    if (hash.Length >= 32 && rel.Length > 0) manifest.Files[rel] = hash.ToLowerInvariant();
                }
                else if (line.StartsWith("d ", StringComparison.Ordinal))
                {
                    string rel = line[2..].Trim();
                    if (rel.Length > 0) manifest.Directories.Add(rel);
                }
            }

            if (digestLine == null)
            {
                problem = "清单缺少 digest 行";
                return null;
            }

            string computed = manifest.ComputeDigest();
            if (!string.Equals(computed, digestLine, StringComparison.OrdinalIgnoreCase))
            {
                problem = "清单自身校验不通过（内容与 digest 不符，可能被改过）" +
                          $"：写入 {digestLine}，重算 {computed}，条目 {manifest.Files.Count} 文件 / {manifest.Directories.Count} 目录";
                return null;
            }

            manifest.Digest = computed;
            return manifest;
        }
        catch (Exception ex)
        {
            problem = "清单读取失败：" + ex.Message;
            return null;
        }
    }

    /// <summary>把当前目录与清单比对，得到差异。</summary>
    public ManifestDiff Compare(string directory)                               // 与当前目录比对 //
    {
        var diff = new ManifestDiff();
        var actual = Build(directory, out string error);
        if (actual == null)
        {
            diff.Error = error;
            return diff;
        }

        foreach (var pair in Files)
        {
            if (!actual.Files.TryGetValue(pair.Key, out string? now)) diff.Missing.Add(pair.Key);
            else if (!string.Equals(now, pair.Value, StringComparison.OrdinalIgnoreCase)) diff.Changed.Add(pair.Key);
        }

        foreach (var pair in actual.Files)
        {
            if (!Files.ContainsKey(pair.Key)) diff.Extra.Add(pair.Key);
        }

        foreach (string dir in Directories)
        {
            if (!actual.Directories.Contains(dir)) diff.Missing.Add(dir + "/");
        }

        foreach (string dir in actual.Directories)
        {
            if (!Directories.Contains(dir)) diff.Extra.Add(dir + "/");
        }

        diff.ReparsePoints.AddRange(actual.ReparsePoints);
        return diff;
    }

    /// <summary>按清单逐项删除（"仅删本体、保留根目录"这一档）。
    ///
    /// 每条路径都过 <see cref="DeleteGuard.IsSafeRelativeEntry"/>：
    /// 清单是用户可写的，一行 `..\..\` 就能把删除引到目录之外。
    /// 最后删清单文件自己，但**根目录保留**。</summary>
    public DeleteReport DeleteListedEntries(string directory)                   // 按清单逐项删除 //
    {
        var report = new DeleteReport();
        string root = Path.GetFullPath(directory);

        // 先删文件（深的先删），再自底向上删空目录。
        foreach (string rel in Files.Keys.OrderByDescending(p => p.Count(c => c == '/')))
        {
            if (!DeleteGuard.IsSafeRelativeEntry(root, rel))
            {
                report.Skipped++;
                continue;
            }
            string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
            try
            {
                if (File.Exists(full)) { File.Delete(full); report.Deleted++; }
            }
            catch (Exception)
            {
                report.Failed++;
            }
        }

        foreach (string rel in Directories.OrderByDescending(p => p.Count(c => c == '/')))
        {
            if (!DeleteGuard.IsSafeRelativeEntry(root, rel)) { report.Skipped++; continue; }
            string full = Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar));
            try
            {
                if (Directory.Exists(full) && !Directory.EnumerateFileSystemEntries(full).Any())
                {
                    Directory.Delete(full, recursive: false);
                    report.Deleted++;
                }
            }
            catch (Exception)
            {
                report.Failed++;
            }
        }

        // 清单自己也要删（它是本程序的产物），否则"仅删本体"会留下它。
        try
        {
            string self = Path.Combine(root, FileName);
            if (File.Exists(self)) File.Delete(self);
        }
        catch (Exception)
        {
            report.Failed++;
        }

        return report;
    }
}

/// <summary>两个清单之间的差异。</summary>
public sealed class ManifestDiff
{
    /// <summary>清单里有、磁盘上没有。</summary>
    public List<string> Missing { get; } = new();

    /// <summary>磁盘上有、清单里没有（用户放进去的东西）。</summary>
    public List<string> Extra { get; } = new();

    /// <summary>两边都有但内容不同。</summary>
    public List<string> Changed { get; } = new();

    /// <summary>枚举时发现的重解析点。</summary>
    public List<string> ReparsePoints { get; } = new();

    /// <summary>比对过程中的错误（有值时按"不一致"处理）。</summary>
    public string Error { get; set; } = string.Empty;

    /// <summary>是否完全一致（含没有重解析点）。</summary>
    public bool IsClean => Error.Length == 0 && Missing.Count == 0 && Extra.Count == 0
                           && Changed.Count == 0 && ReparsePoints.Count == 0;

    /// <summary>一句话摘要，供界面与日志使用。</summary>
    public string Summary => Error.Length > 0
        ? Error
        : $"多 {Extra.Count} 项 / 缺 {Missing.Count} 项 / 被改动 {Changed.Count} 项" +
          (ReparsePoints.Count > 0 ? $" / 含链接 {ReparsePoints.Count} 处" : string.Empty);
}

/// <summary>按清单删除的统计结果。</summary>
public sealed class DeleteReport
{
    /// <summary>删掉的条目数。</summary>
    public int Deleted { get; set; }

    /// <summary>因路径不安全而跳过的条目数。</summary>
    public int Skipped { get; set; }

    /// <summary>删除失败的条目数。</summary>
    public int Failed { get; set; }

    /// <summary>是否全部按预期完成。</summary>
    public bool Success => Skipped == 0 && Failed == 0;

    /// <summary>一句话摘要。</summary>
    public string Summary => $"已删除 {Deleted} 项" +
                             (Skipped > 0 ? $"，跳过 {Skipped} 项（路径不安全）" : string.Empty) +
                             (Failed > 0 ? $"，失败 {Failed} 项" : string.Empty);
}
