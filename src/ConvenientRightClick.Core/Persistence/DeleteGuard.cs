using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace ConvenientRightClick.Core;

/// <summary>递归删除的安全闸门：任何 `Directory.Delete(recursive: true)` 都必须先过这里。
///
/// ── 为什么需要它 ──────────────────────────────────────────────────────
/// 卸载器以管理员身份运行，删数据目录用的路径来自注册表 `DATA_DIR` 或命令行 `--data-dir`，
/// 而这两个来源都比"本程序的安装目录"弱得多：注册表值用户可以随手改、命令行更是任人书写。
/// 项目对**程序目录**早有标志文件校验（`Uninstaller.LooksLikeInstallDirectory`），
/// 对**数据目录**却完全没有 —— 同一个风险面前两套标准。
///
/// ── 规则为什么要分两类 ────────────────────────────────────────────────
/// 数据目录就在 `%APPDATA%` 下面，所以不能简单地说"受保护目录的后代一律禁止"，
/// 那会把正常卸载也挡住。因此：
/// <list type="bullet">
/// <item>**系统级**根（Windows / System32 / Program Files / ProgramData）：
///       等于**或其后代**一律禁止 —— 它们下面没有我们该删的东西。</item>
/// <item>**用户级**根（UserProfile / AppData / LocalAppData / Temp）：
///       只禁止**等于本身**与**删除它的祖先**；后代允许（`%APPDATA%\ConvenientRightClick` 必须能删）。</item>
/// <item>**盘根**（`C:\`、`D:\`）：永远禁止，无论叫什么。</item>
/// </list></summary>
public static class DeleteGuard
{
    /// <summary>判定结果：是否允许删除，以及理由。</summary>
    public readonly record struct Verdict(bool Allowed, string Reason)
    {
        /// <summary>允许删除时的实例。</summary>
        public static Verdict Allow(string reason) => new(true, reason);

        /// <summary>拒绝删除时的实例。</summary>
        public static Verdict Deny(string reason) => new(false, reason);
    }

    /// <summary>系统级受保护根：等于或其后代都禁止删除。</summary>
    private static IEnumerable<string> SystemRoots()                            // 系统级受保护根 //
    {
        yield return Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        yield return Environment.GetFolderPath(Environment.SpecialFolder.System);
        yield return Environment.GetFolderPath(Environment.SpecialFolder.SystemX86);
        yield return Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        yield return Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        yield return Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
    }

    /// <summary>用户级受保护根：只禁止等于本身或删除它的祖先。</summary>
    private static IEnumerable<string> UserRoots()                              // 用户级受保护根 //
    {
        yield return Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        yield return Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        yield return Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        yield return Environment.GetFolderPath(Environment.SpecialFolder.Desktop);
        yield return Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        yield return Path.GetTempPath();
    }

    /// <summary>把路径规范化成可比较的形式（绝对路径、去掉尾部分隔符，根目录保留 `C:` 形态）。</summary>
    private static string Normalize(string path)                                // 规范化路径用于比较 //
    {
        string full = Path.GetFullPath(path);
        string trimmed = full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        // 盘根去掉斜杠后会变成 "C:"，要补回 "C:\" 才能与 GetPathRoot 对齐。
        return trimmed.Length == 2 && trimmed[1] == ':' ? full : trimmed;
    }

    /// <summary>判断 <paramref name="child"/> 是否在 <paramref name="parent"/> 之内（不含自身）。</summary>
    private static bool IsInside(string child, string parent)                   // 判断是否位于目录之内 //
    {
        string prefix = parent.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return child.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>判定一个目录能不能被安全地递归删除。
    /// <paramref name="markers"/> 是"这是本程序的数据目录"的标志文件名；
    /// <paramref name="knownChildren"/> 是本程序会创建的子目录名。
    /// 两者传 null 表示**不判归属**（用于程序目录：它按发布清单判定，不用标志文件）。</summary>
    public static Verdict CheckDirectory(string path,
        IReadOnlyCollection<string>? markers = null,
        IReadOnlyCollection<string>? knownChildren = null)                  // 判定目录能否安全递归删除 //
    {
        if (string.IsNullOrWhiteSpace(path)) return Verdict.Deny("路径为空");

        string full;
        try { full = Normalize(path); }
        catch (Exception ex) { return Verdict.Deny("路径不合法：" + ex.Message); }

        // 1) 盘根：任何情况下都不许整盘删。
        string? root = Path.GetPathRoot(full);
        if (string.IsNullOrEmpty(root)) return Verdict.Deny("不是绝对路径");
        if (string.Equals(full.TrimEnd(Path.DirectorySeparatorChar),
                root.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase))
        {
            return Verdict.Deny("指向盘符根：" + root);
        }

        // 2) 系统级根：等于或其后代都禁止。
        foreach (string protectedRoot in SystemRoots())
        {
            if (string.IsNullOrEmpty(protectedRoot)) continue;
            string guard = Normalize(protectedRoot);
            if (string.Equals(full, guard, StringComparison.OrdinalIgnoreCase))
                return Verdict.Deny("是系统受保护目录：" + guard);
            if (IsInside(full, guard))
                return Verdict.Deny("位于系统受保护目录内：" + guard);
        }

        // 3) 用户级根：只禁止等于本身、以及"删它会把根一起带走"的祖先。
        foreach (string protectedRoot in UserRoots())
        {
            if (string.IsNullOrEmpty(protectedRoot)) continue;
            string guard = Normalize(protectedRoot);
            if (string.Equals(full, guard, StringComparison.OrdinalIgnoreCase))
                return Verdict.Deny("是用户受保护目录：" + guard);
            if (IsInside(guard, full))
                return Verdict.Deny("是受保护目录的祖先（会连带删掉 " + guard + "）");
        }

        // 4) 本体：不存在视为成功；重解析点必须单独处理（删除它会删到别处）。
        DirectoryInfo info;
        try { info = new DirectoryInfo(full); }
        catch (Exception ex) { return Verdict.Deny("无法访问：" + ex.Message); }

        if (!info.Exists) return Verdict.Allow("本来就不存在");

        if (info.Attributes.HasFlag(FileAttributes.ReparsePoint))
        {
            return Verdict.Deny("是符号链接或目录联接，删除它会作用到别处");
        }

        // 5) 归属判定：要么带本程序的标志文件，要么里面只有本程序已知的条目，要么是空目录。
        if (markers == null) return Verdict.Allow("位置与类型检查通过");

        knownChildren ??= Array.Empty<string>();
        try
        {
            if (markers.Any(m => File.Exists(Path.Combine(full, m)))) return Verdict.Allow("带归属标志");

            string[] entries = Directory.GetFileSystemEntries(full);
            if (entries.Length == 0) return Verdict.Allow("空目录");

            // 已知子目录 + 本程序产出的备份文件（`config.json.bak-*` 之类）也算可信。
            bool onlyKnown = entries.All(e =>
            {
                string name = Path.GetFileName(e);
                if (knownChildren.Any(k => string.Equals(k, name, StringComparison.OrdinalIgnoreCase))) return true;
                if (markers.Any(m => string.Equals(m, name, StringComparison.OrdinalIgnoreCase))) return true;
                return name.StartsWith("config.", StringComparison.OrdinalIgnoreCase)
                       || name.StartsWith("preferences.", StringComparison.OrdinalIgnoreCase);
            });
            if (onlyKnown) return Verdict.Allow("内容全部是本程序的已知条目");

            return Verdict.Deny("目录里有不属于本程序的文件，不像数据目录");
        }
        catch (Exception ex)
        {
            return Verdict.Deny("无法读取目录：" + ex.Message);
        }
    }

    /// <summary>校验一个"相对路径"是否可以安全地拼在 <paramref name="root"/> 之下再做删除。
    ///
    /// 用于「按清单逐项删除」：清单文件在程序目录里，是**用户可写**的，
    /// 一行 `..\..\Users\me\Documents\重要.txt` 就能把删除动作引到目录之外。</summary>
    public static bool IsSafeRelativeEntry(string root, string relative)        // 相对路径是否可安全删除 //
    {
        if (string.IsNullOrWhiteSpace(root) || string.IsNullOrWhiteSpace(relative)) return false;
        try
        {
            if (Path.IsPathRooted(relative)) return false;
            if (relative.Contains(':')) return false;

            string rootFull = Normalize(root);
            string combined = Normalize(Path.Combine(rootFull, relative));

            // 必须严格位于 root 之下，且不能等于 root 本身。
            return IsInside(combined, rootFull);
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>目录树里是否含有重解析点（符号链接 / 目录联接）。
    ///
    /// 存在时禁止"整目录删除"：`Directory.Delete(recursive: true)` 遇到它虽会抛 Access denied
    /// 而不会删穿（已实测），但报错信息对用户毫无意义，不如提前判定并降级。</summary>
    public static bool ContainsReparsePoint(string directory)                   // 目录树里是否有重解析点 //
    {
        try
        {
            foreach (string entry in Directory.EnumerateFileSystemEntries(directory))
            {
                var attributes = File.GetAttributes(entry);
                if (attributes.HasFlag(FileAttributes.ReparsePoint)) return true;
                if (attributes.HasFlag(FileAttributes.Directory) && ContainsReparsePoint(entry)) return true;
            }
        }
        catch (Exception)
        {
            // 读不下去时按"有"处理：宁可少删，不可删错。
            return true;
        }
        return false;
    }
}
