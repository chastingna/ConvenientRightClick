using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.Win32;

namespace ConvenientRightClick.Core;

/// <summary>卸载选项。</summary>
public sealed class UninstallOptions
{
    /// <summary>数据目录。为空时按「注册表 DATA_DIR → 默认位置」解析。</summary>
    public string? DataDirectory { get; init; }

    /// <summary>改名前的数据目录。仅在 <see cref="DataDirectory"/> 也显式给出时才生效（测试用）。</summary>
    public string? LegacyDirectory { get; init; }

    /// <summary>程序目录。为空时取当前 exe 所在目录。</summary>
    public string? InstallDirectory { get; init; }

    /// <summary>不碰 HKLM\SOFTWARE\CONVENIENT_RIGHT_CLICK（测试用）。</summary>
    public bool SkipMachineRegistry { get; init; }

    /// <summary>不删程序目录（测试用，也用于"只清数据、留程序"的场合）。</summary>
    public bool KeepInstallDirectory { get; init; }

    /// <summary>只列清单不真删。</summary>
    public bool DryRun { get; init; }
}

/// <summary>单步清理结果。</summary>
public sealed class UninstallOutcome
{
    /// <summary>这一步清的是什么。</summary>
    public string Title { get; init; } = string.Empty;

    /// <summary>是否成功（目标本来就不存在也算成功）。</summary>
    public bool Success { get; init; }

    /// <summary>补充说明：删了什么、为什么失败。</summary>
    public string Message { get; init; } = string.Empty;

    /// <summary>便于界面显示的前缀。</summary>
    public string Display => (Success ? "✓ " : "✗ ") + Title +
                             (Message.Length > 0 ? " —— " + Message : string.Empty);
}

/// <summary>卸载清理：把本程序在主机上的痕迹列出来并删掉。
///
/// 痕迹清单是**照着代码逐个找出来的**，不是猜的：
/// <list type="bullet">
/// <item>数据目录（config / preferences / backgrounds / archive / _backup）—— `ConfigStore`</item>
/// <item>改名前的旧数据目录 `%APPDATA%\RadialMenu` —— `DataLocation.LegacyDefaultDirectory`</item>
/// <item>注册表 HKLM\SOFTWARE\CONVENIENT_RIGHT_CLICK（DATA_DIR）—— `DataLocation`</item>
/// <item>注册表 HKCU\...\Run 的开机自启项 + StartupApproved 里的同名记录 —— `AutoStart`</item>
/// <item>临时文件 `%TEMP%\convenientrightclick-reg.log` —— `DataLocation.RunElevatedReg`</item>
/// <item>临时目录 `%TEMP%\ConvenientRightClick-load-*` —— `ArchiveStore.Import`</item>
/// <item>程序目录本体 —— 由卸载器 exe 负责（运行中的 exe 删不掉自己所在目录）</item>
/// </list>
///
/// **不删**用户自己的文件：轮盘执行过的动作会在用户目录里建出 `new_document.*` /
/// `新建文件夹*` 等，那是用户的数据、不是本程序的痕迹。</summary>
public static class Uninstaller
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ApprovedKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    private const string AutoStartValueName = "ConvenientRightClick";
    private const string TempLogName = "convenientrightclick-reg.log";
    private const string TempLoadPrefix = "ConvenientRightClick-load-";

    /// <summary>数据目录的归属标志文件：目录里有任意一个，才认它是本程序的数据目录。
    /// 卸载器对数据目录的路径来自注册表 `DATA_DIR`，那是用户可以随手改的字符串 —— 必须验证归属。</summary>
    private static readonly string[] DataDirectoryMarkers =
        { "config.json", "preferences.json", "runtime.log", "runtime.running" };

    /// <summary>本程序会在数据目录下创建的子目录名（用来判定"内容全部是已知条目"）。</summary>
    private static readonly string[] DataDirectoryChildren =
        { "backgrounds", "archive", "_backup", "trash" };

    /// <summary>解析本次要处理的数据目录（含改名前的旧目录）。
    ///
    /// **显式指定数据目录时只处理它**：那条路径是给测试与特殊迁移场景用的，
    /// 若还顺手去删真实的"改名前目录"，就会在沙箱之外伤到真实数据
    /// （实测踩过：沙箱测试把 `%APPDATA%\RadialMenu` 真删了）。</summary>
    public static IReadOnlyList<string> DataDirectories(UninstallOptions options)   // 列出要删的数据目录 //
    {
        var list = new List<string>();

        if (options.DataDirectory is { Length: > 0 } explicitDirectory)
        {
            list.Add(explicitDirectory);
            if (options.LegacyDirectory is { Length: > 0 } explicitLegacy) list.Add(explicitLegacy);
            return list;
        }

        string main = DataLocation.ReadRegistryDirectory() ?? DataLocation.DefaultDirectory;
        if (!string.IsNullOrWhiteSpace(main)) list.Add(main);

        // 改名前的目录：迁移过后旧目录是"保留未删"的，卸载时必须一起清掉。
        string legacy = options.LegacyDirectory ?? DataLocation.LegacyDefaultDirectory;
        if (!list.Any(p => Same(p, legacy))) list.Add(legacy);
        return list;
    }

    /// <summary>列出本次要删的临时残留（文件与目录）。</summary>
    public static IReadOnlyList<string> TempResidue()                               // 列出临时残留 //
    {
        var list = new List<string>();
        string temp = Path.GetTempPath();

        string log = Path.Combine(temp, TempLogName);
        if (File.Exists(log)) list.Add(log);

        try
        {
            // 导入配置包时会在 temp 下展开一个临时目录；正常用完会删，
            // 但中途失败会留下 —— 卸载时一并清扫。
            foreach (string dir in Directory.EnumerateDirectories(temp, TempLoadPrefix + "*"))
            {
                list.Add(dir);
            }

            // 上一次卸载留下的删除脚本（父进程提前退出、脚本没跑到 del 自己那一步）。
            foreach (string script in Directory.EnumerateFiles(temp, PurgeScriptPrefix + "*.cmd"))
            {
                list.Add(script);
            }

            // 卸载器暂存文件（正常会被它自己的脚本删掉；异常退出时会留下）。
            // **排除正在运行的那个自己** —— 删自己必然 Access denied，
            // 还会在结果里报一条吓人的 ✗（实测踩过）。
            string self = Environment.ProcessPath ?? string.Empty;
            foreach (string staged in Directory.EnumerateFiles(temp, StageFilePrefix + "*.exe"))
            {
                if (string.Equals(staged, self, StringComparison.OrdinalIgnoreCase)) continue;
                list.Add(staged);
            }

            // 早期版本留下的暂存*目录*（那时候是整目录暂存）。
            foreach (string stage in Directory.EnumerateDirectories(temp, StageDirPrefix + "*"))
            {
                list.Add(stage);
            }

            // ── 单文件解压残留（2026-12-07 实测：每次卸载必然产生 16 MB）──────────
            //
            // 卸载器是单文件自包含发布且开了 IncludeNativeLibrariesForSelfExtract，
            // .NET 主机启动时会把 WPF 的原生 dll 解压到 `%TEMP%\.net\<程序集名>\<bundle标识>\`
            // 并**在进程退出后保留**。实测：一次卸载留下两个目录、各 8 MB ——
            // 一个是原 exe 的，一个是暂存副本的（它自己也解压了一遍）。
            //
            // 这也解释了为什么"删干净"必须把它们算进来：日志里写「不再有任何残留」是假的。
            string? selfName = Environment.ProcessPath is { Length: > 0 } selfPath
                ? Path.GetFileNameWithoutExtension(selfPath)
                : null;
            string dotnetCache = Path.Combine(temp, ".net");
            if (Directory.Exists(dotnetCache))
            {
                void AddCacheDirectory(string name)                             // 追加一个解压缓存目录 //
                {
                    // 正在运行的那一份删不掉（它的 dll 就在里面），由退出后的脚本带走。
                    if (selfName != null && string.Equals(name, selfName, StringComparison.OrdinalIgnoreCase)) return;
                    list.Add(Path.Combine(dotnetCache, name));
                }

                foreach (string dir in Directory.EnumerateDirectories(dotnetCache, "ConvenientRightClick.Uninstaller*"))
                {
                    AddCacheDirectory(Path.GetFileName(dir));
                }
                foreach (string dir in Directory.EnumerateDirectories(dotnetCache, StageDirPrefix + "*"))
                {
                    AddCacheDirectory(Path.GetFileName(dir));
                }
            }
        }
        catch (Exception)
        {
            // temp 读不到就算了，不影响主流程。
        }
        return list;
    }

    /// <summary>运行时 exe 的文件名 —— 用它来认"这是不是本程序的安装目录"。</summary>
    public const string RuntimeExeName = "ConvenientRightClick.Runtime.exe";

    /// <summary>未清理项记录文件（在 %TEMP%）。
    ///
    /// 为什么需要它：暂存模式下原进程**把活儿交出去就退出了**，真正的清理发生在暂存副本里，
    /// 那个进程的退出码没人看得到 —— 于是 `--silent` 的失败会静默消失。
    /// 把失败项落到这个文件，既能让自动化事后查，也能让下次交互式卸载在清单里提示。</summary>
    public const string PendingFileName = "crc-uninstall-pending.log";

    /// <summary>把没能清理的项写进 <see cref="PendingFileName"/>；全部成功时删除旧记录。</summary>
    public static bool WritePending(IReadOnlyList<UninstallOutcome> results)    // 记录未清理项 //
    {
        string path = Path.Combine(Path.GetTempPath(), PendingFileName);
        try
        {
            var failed = results.Where(r => !r.Success).ToList();
            if (failed.Count == 0)
            {
                if (File.Exists(path)) File.Delete(path);
                return true;
            }

            var sb = new System.Text.StringBuilder();
            sb.AppendLine("# ConvenientRightClick 上次卸载未能清理的项");
            sb.AppendLine("# time=" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            foreach (var outcome in failed)
            {
                sb.AppendLine(outcome.Title.Replace('\t', ' ') + "\t" + outcome.Message.Replace('\t', ' '));
            }
            File.WriteAllText(path, sb.ToString(), new System.Text.UTF8Encoding(false));
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>读上次留下的未清理项（没有则返回空）。</summary>
    public static IReadOnlyList<string> ReadPending()                          // 读未清理项 //
    {
        var lines = new List<string>();
        try
        {
            string path = Path.Combine(Path.GetTempPath(), PendingFileName);
            if (!File.Exists(path)) return lines;
            foreach (string raw in File.ReadAllLines(path))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line.StartsWith("#", StringComparison.Ordinal)) continue;
                lines.Add(line);
            }
        }
        catch (Exception)
        {
            // 读不到就当没有。
        }
        return lines;
    }

    /// <summary>删除程序目录用的临时脚本前缀（也是下次卸载时的清扫目标）。</summary>
    public const string PurgeScriptPrefix = "crc-uninstall-";

    /// <summary>卸载器把自己暂存到 %TEMP% 时用的**文件**前缀。
    ///
    /// 暂存成单个文件而不是一个目录：目录会带来"删不掉自己的当前目录"这类麻烦，
    /// 而一个文件在进程退出后 `del` 掉就行 —— 简单且没有工作目录的坑。</summary>
    public const string StageFilePrefix = "crc-uninstall-stage-";

    /// <summary>暂存目录前缀（早期版本整目录暂存时用过；清扫残留时按它找目录）。
    /// 与 <see cref="StageFilePrefix"/> 同名前缀并不冲突 ——
    /// `EnumerateDirectories` 只看目录、`EnumerateFiles` 只看文件。</summary>
    public const string StageDirPrefix = StageFilePrefix;

    /// <summary>当前卸载器是不是**单文件自包含**发布。
    ///
    /// 单文件发布时程序集没有磁盘位置（`Assembly.Location` 为空），
    /// 这是最可靠的判据 —— 比去数目录里有几个 dll 稳。</summary>
    public static bool IsSingleFileDeployment =>                                // 是否单文件发布 //
        string.IsNullOrEmpty(typeof(Uninstaller).Assembly.Location);

    /// <summary>把卸载器**自己**复制到 %TEMP% 下的暂存目录并启动它，返回暂存目录路径；失败返回 null。
    ///
    /// ── 这就是主流卸载器的做法 ────────────────────────────────────────────
    /// NSIS / Inno Setup 的卸载器都是"把自己拷到临时目录再运行"：
    /// 运行中的 exe 删不掉自己所在的目录，那就换一个不在那个目录里的进程去删。
    /// 它们能这么干的前提是**卸载器只有一个文件**（几百 KB 的原生程序），
    /// 所以"复制自己"很便宜。
    ///
    /// 我们的卸载器是 .NET 的，只有当它是**单文件自包含**发布时才满足这个前提
    /// （一个 61 MB 的 exe，运行时不依赖安装目录里的任何 dll）。
    /// 此时安装目录里**没有任何文件被占住**，删除就是一次普通的 `Directory.Delete`：
    /// 当场完成、看得见、可验证 —— 而不是"关掉窗口之后由脚本慢慢删"。
    ///
    /// 不是单文件发布时**明确拒绝**（返回 null 并给出原因），由调用方退回脚本方案：
    /// 多文件版只复制一个 exe 过去是跑不起来的，宁可说清楚也不要留一个坏掉的暂存目录。</summary>
    public static string? StageSelf(IReadOnlyList<string> args, out string note)   // 把自己暂存到临时目录 //
    {
        note = string.Empty;
        if (!IsSingleFileDeployment)
        {
            note = "当前不是单文件发布，改用脚本方案";
            return null;
        }

        try
        {
            string self = Environment.ProcessPath ?? string.Empty;
            if (self.Length == 0) { note = "拿不到自身可执行文件路径"; return null; }

            // 暂存成**单个文件**：目录版的麻烦在于"进程的当前目录 / 自己所在的目录"
            // 都会挡住删除，而一个文件只要等进程退出就能 del 掉。
            string staged = Path.Combine(Path.GetTempPath(),
                StageFilePrefix + Guid.NewGuid().ToString("N")[..8] + ".exe");
            File.Copy(self, staged, overwrite: true);

            var psi = new System.Diagnostics.ProcessStartInfo(staged, JoinArguments(args))
            {
                UseShellExecute = false,
                // 工作目录必须在 %TEMP%：留在安装目录的话，那个目录会一直是
                // "某个进程的当前目录"，删不掉。
                WorkingDirectory = Path.GetTempPath(),
            };
            System.Diagnostics.Process.Start(psi);
            return staged;
        }
        catch (Exception ex)
        {
            note = ex.Message;
            return null;
        }
    }

    /// <summary>把参数拼成命令行，含空格的加引号。</summary>
    private static string JoinArguments(IReadOnlyList<string> args)              // 拼接命令行参数 //
    {
        var sb = new System.Text.StringBuilder();
        for (int i = 0; i < args.Count; i++)
        {
            if (i > 0) sb.Append(' ');
            string a = args[i];
            sb.Append(a.Contains(' ') ? "\"" + a + "\"" : a);
        }
        return sb.ToString();
    }

    /// <summary>写出"等本进程退出后删除整个程序目录"的批处理脚本，返回脚本路径；失败返回 null。
    ///
    /// ── 为什么必须用脚本（而不是自己删）────────────────────────────────────
    /// 运行中的 exe 删不掉自己所在的目录：
    ///   · `MoveFileEx(延迟到重启)` 会把痕迹留到重启，不算"删干净"；
    ///   · 复制自己到 temp 再删原目录，对自包含发布不成立（光复制 exe 跑不起来）。
    ///
    /// ── 三个曾经让它失效的坑（2026-09-22 修）─────────────────────────────
    /// 1. **`ping -n 1` 不是延时**。它只发一个包、本机立刻回，实测约 0.39 秒
    ///    （几乎全是进程启动开销）；`ping -n 2` 才会等约 1 秒。原来的重试循环用
    ///    `ping -n 1`，40 次在十几秒内就跑完了。
    /// 2. **启动时机**。脚本原来在弹「卸载完成」对话框**之前**就启动了，而那个对话框
    ///    会一直阻塞进程 —— 卸载器自己加载了整个自包含发布（本体 + 三百来个 dll），
    ///    在它退出前那些文件一个都删不掉。用户实测：settings.exe 与 runtime.exe 删掉了，
    ///    卸载器本体和一堆 dll 全留下。
    /// 3. **脚本的工作目录不能是安装目录本身**。任何进程把某个目录当成当前目录时，
    ///    `rmdir` 都删不掉那个根目录 —— 即使里面的文件已经删光。
    ///
    /// 修法不止是"记住先弹窗后启动"：脚本本身会**按 PID 等**
    /// <paramref name="waitForProcessId"/> 那个进程退出（上限约 90 秒），
    /// 所以即使将来又有人在弹窗之前把它启动起来，它也不会去删一个还开着的目录。
    /// 之后重试 60 次、每次等约 1 秒，覆盖杀软/索引器的短暂占用。
    /// <paramref name="waitForProcessId"/> 传 0 表示不等（测试用）。</summary>
    public static string? WritePurgeScript(string directory, int waitForProcessId, out string note)   // 写出删除单个目标的脚本 //
        => WritePurgeScript(new[] { directory }, waitForProcessId, out note);

    /// <summary>目标路径是否可安全拼进批处理脚本。
    ///
    /// 脚本把路径原样拼进 `del` / `rmdir`，而 `--install-dir` 来自命令行、`DATA_DIR` 来自注册表，
    /// 两者都不是可信输入：含 `%` 会被 cmd 展开、含 `&` 能续上第二条命令。</summary>
    private static bool IsSafeScriptTarget(string target, out string reason)     // 目标路径是否可安全拼进脚本 //
    {
        reason = string.Empty;
        if (string.IsNullOrWhiteSpace(target)) { reason = "删除目标为空"; return false; }
        if (!Path.IsPathRooted(target)) { reason = "删除目标不是绝对路径：" + target; return false; }

        foreach (char c in "\"%^&|<>!")
        {
            if (target.IndexOf(c) >= 0)
            {
                reason = "删除目标含批处理元字符 '" + c + "'：" + target;
                return false;
            }
        }
        return true;
    }

    /// <summary>删除多个目标（文件或目录）的脚本。
    ///
    /// 需要多目标是因为一次卸载要带走三样东西：安装目录、`%TEMP%\.net` 下的解压缓存（可能两份）、
    /// 以及卸载器自己的暂存文件 —— 弹三个 cmd 窗口既难看也难以排查。</summary>
    public static string? WritePurgeScript(IReadOnlyList<string> targets, int waitForProcessId, out string note)   // 写出删除多个目标的脚本 //
    {
        note = string.Empty;
        try
        {
            foreach (string target in targets)
            {
                if (!IsSafeScriptTarget(target, out string why)) { note = why; return null; }
            }

            string script = Path.Combine(Path.GetTempPath(),
                PurgeScriptPrefix + Guid.NewGuid().ToString("N")[..8] + ".cmd");

            var body = new System.Text.StringBuilder();
            body.AppendLine("@echo off");
            body.AppendLine("rem 先等约 2 秒（ping -n 2 才是约 1 秒，ping -n 1 几乎不等待）");
            body.AppendLine("ping -n 3 127.0.0.1 >nul");

            if (waitForProcessId > 0)
            {
                body.AppendLine("rem 再按 PID 等卸载器退出：它加载着整个自包含发布，退出前那些文件都删不掉");
                body.AppendLine("set PID=" + waitForProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture));
                body.AppendLine("set /a N=0");
                body.AppendLine(":wait");
                body.AppendLine("if %N% GEQ 90 goto purge");
                body.AppendLine("tasklist /fi \"PID eq %PID%\" 2>nul | find \"%PID%\" >nul");
                body.AppendLine("if errorlevel 1 goto purge");
                body.AppendLine("ping -n 2 127.0.0.1 >nul");
                body.AppendLine("set /a N+=1");
                body.AppendLine("goto wait");
            }

            body.AppendLine(":purge");
            body.AppendLine("for /l %%i in (1,1,60) do (");
            // 文件与目录都覆盖：`del` 对目录无效、`rmdir` 对文件无效，
            // 两条都发一遍，各失效一条，没有副作用。
            foreach (string target in targets)
            {
                body.AppendLine($"  if exist \"{target}\" del /f /q \"{target}\" 2>nul");
                body.AppendLine($"  if exist \"{target}\" rmdir /s /q \"{target}\" 2>nul");
            }
            // 全部目标都消失就提前收工，不必把 60 次重试空跑完。
            var checks = targets.Select(t => $"not exist \"{t}\"").ToList();
            body.AppendLine("  if " + string.Join(" if ", checks) + " goto done");
            body.AppendLine("  ping -n 2 127.0.0.1 >nul");
            body.AppendLine(")");
            body.AppendLine(":done");
            body.AppendLine("del \"%~f0\" 2>nul");
            File.WriteAllText(script, body.ToString(), new System.Text.UTF8Encoding(false));
            return script;
        }
        catch (Exception ex)
        {
            note = ex.Message;
            return null;
        }
    }

    /// <summary>启动删除脚本（脱离本进程）。调用方应当**紧接着退出**，
    /// 否则脚本等的就是自己。</summary>
    public static bool LaunchPurgeScript(string scriptPath, out string note)     // 启动删除脚本 //
    {
        note = string.Empty;
        try
        {
            var psi = new System.Diagnostics.ProcessStartInfo("cmd.exe", "/c \"" + scriptPath + "\"")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = System.Diagnostics.ProcessWindowStyle.Hidden,
                // 关键：工作目录必须离开安装目录，否则 rmdir 永远删不掉那个根目录。
                WorkingDirectory = Path.GetTempPath(),
            };
            System.Diagnostics.Process.Start(psi);
            return true;
        }
        catch (Exception ex)
        {
            note = ex.Message;
            return false;
        }
    }

    /// <summary>这个目录看起来是不是本程序的安装目录（含运行时 exe）。
    ///
    /// 卸载器默认删"自己所在的目录"，但**必须先过这一关**：
    /// 如果谁把 `ConvenientRightClick.Uninstaller.exe` 单独拷到别的文件夹（比如下载目录）
    /// 再运行，不过关就会把那个文件夹整个删掉。
    /// 发布时整个文件夹会改名成 `ConvenientRightClick`，所以按**文件名**认，不按文件夹名认。</summary>
    public static bool LooksLikeInstallDirectory(string directory)              // 是否本程序安装目录 //
    {
        try
        {
            return !string.IsNullOrWhiteSpace(directory)
                && File.Exists(Path.Combine(directory, RuntimeExeName));
        }
        catch (Exception)
        {
            return false;
        }
    }
    /// <summary>给界面/日志显示的完整清单。</summary>
    public static IReadOnlyList<string> Plan(UninstallOptions options)              // 生成卸载清单 //
    {
        var plan = new List<string>();
        foreach (string dir in DataDirectories(options))
        {
            plan.Add((Directory.Exists(dir) ? "删除数据目录：" : "数据目录（已不存在）：") + dir);
        }

        if (!options.SkipMachineRegistry)
        {
            plan.Add(DataLocation.ReadRegistryDirectory() != null
                ? $"删除注册表项：{DataLocation.RegistryKeyPath}"
                : $"注册表项（已不存在）：{DataLocation.RegistryKeyPath}");
        }

        AutoStart.TryGetEnabled(out string run, out _);
        plan.Add(run.Length > 0 ? $"删除开机自启项：HKCU\\...\\Run\\{AutoStartValueName}" : "开机自启项（未设置）");

        var temp = TempResidue();
        plan.Add(temp.Count > 0 ? $"删除临时残留 {temp.Count} 项" : "临时残留（无）");

        if (!options.KeepInstallDirectory && options.InstallDirectory is { Length: > 0 } install)
        {
            plan.Add(LooksLikeInstallDirectory(install)
                ? "删除程序目录：" + install
                : $"程序目录（跳过，里面没有 {RuntimeExeName}，不像本程序的安装目录）：{install}");
        }

        var pending = ReadPending();
        if (pending.Count > 0)
        {
            plan.Add($"上次卸载留下 {pending.Count} 项未清干净（记录在 %TEMP%\\{PendingFileName}）");
        }
        return plan;
    }

    /// <summary>执行清理。程序目录不在这里删（见卸载器 exe 的自删流程）。</summary>
    public static IReadOnlyList<UninstallOutcome> Run(UninstallOptions options)     // 执行卸载清理 //
    {
        var results = new List<UninstallOutcome>();

        foreach (string dir in DataDirectories(options))
        {
            results.Add(RemoveDirectory(dir, "数据目录", options.DryRun));
        }

        if (!options.SkipMachineRegistry)
        {
            results.Add(RemoveMachineRegistry(options.DryRun));
        }

        results.Add(ClearAutoStart(options.DryRun));

        foreach (string item in TempResidue())
        {
            results.Add(RemovePath(item, "临时残留", options.DryRun));
        }

        return results;
    }

    /// <summary>删除 HKLM 下的数据目录标记项（需要管理员权限）。</summary>
    public static UninstallOutcome RemoveMachineRegistry(bool dryRun)               // 删除注册表标记项 //
    {
        const string title = "注册表项 HKLM\\SOFTWARE\\CONVENIENT_RIGHT_CLICK";
        if (DataLocation.ReadRegistryDirectory() == null && !KeyExists())
        {
            return new UninstallOutcome { Title = title, Success = true, Message = "本来就不存在" };
        }
        if (dryRun)
        {
            return new UninstallOutcome { Title = title, Success = true, Message = "（演练，未删除）" };
        }

        if (DataLocation.IsElevated())
        {
            using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            baseKey.DeleteSubKeyTree(DataLocation.RegistrySubKey, throwOnMissingSubKey: false);
            bool gone = !KeyExists();
            return new UninstallOutcome
            {
                Title = title,
                Success = gone,
                Message = gone ? "已删除" : "删除后仍存在",
            };
        }

        // 没提权：交给 reg.exe 提权删除（会弹一次 UAC）。
        var psi = new System.Diagnostics.ProcessStartInfo("reg.exe",
            $"delete \"HKLM\\{DataLocation.RegistrySubKey}\" /f /reg:64")
        {
            UseShellExecute = true,
            Verb = "runas",
            WindowStyle = System.Diagnostics.ProcessWindowStyle.Hidden,
        };
        try
        {
            using var process = System.Diagnostics.Process.Start(psi);
            process?.WaitForExit();
            DataLocation.Invalidate();
            bool gone = !KeyExists();
            return new UninstallOutcome
            {
                Title = title,
                Success = gone,
                Message = gone ? "已删除（经 UAC）" : "删除失败",
            };
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            return new UninstallOutcome { Title = title, Success = false, Message = "已取消管理员授权，该项未删除" };
        }
        catch (Exception ex)
        {
            return new UninstallOutcome { Title = title, Success = false, Message = ex.Message };
        }
    }

    /// <summary>清除开机自启项，以及 StartupApproved 里的同名记录。</summary>
    public static UninstallOutcome ClearAutoStart(bool dryRun)                      // 清除开机自启项 //
    {
        const string title = "开机自启项（HKCU\\Run）";
        AutoStart.TryGetEnabled(out string command, out _);
        if (command.Length == 0)
        {
            return new UninstallOutcome { Title = title, Success = true, Message = "本来就没设置" };
        }
        if (dryRun)
        {
            return new UninstallOutcome { Title = title, Success = true, Message = "（演练，未删除）" };
        }

        if (!AutoStart.TrySet(false, out string error))
        {
            return new UninstallOutcome { Title = title, Success = false, Message = error };
        }

        // 任务管理器里"禁用"过的启动项会在 StartupApproved 下留一条二进制记录，
        // 只删 Run 值会留下它。
        try
        {
            using var approved = Registry.CurrentUser.OpenSubKey(ApprovedKeyPath, writable: true);
            approved?.DeleteValue(AutoStartValueName, throwOnMissingValue: false);
        }
        catch (Exception)
        {
            // 这一项删不掉不影响主要目的。
        }

        AutoStart.TryGetEnabled(out string after, out _);
        return new UninstallOutcome
        {
            Title = title,
            Success = after.Length == 0,
            Message = after.Length == 0 ? "已删除" : "删除后仍存在",
        };
    }

    /// <summary>删除目录；不存在视为成功。
    ///
    /// **必须过 <see cref="DeleteGuard"/> 这一关**：数据目录的路径来自注册表 `DATA_DIR`，
    /// 一个被改成 `C:\Windows` 的值，在管理员权限下就是一次递归删系统目录。</summary>
    private static UninstallOutcome RemoveDirectory(string dir, string title, bool dryRun)   // 删除目录 //
    {
        if (!Directory.Exists(dir))
        {
            return new UninstallOutcome { Title = $"{title} {dir}", Success = true, Message = "本来就不存在" };
        }

        var verdict = DeleteGuard.CheckDirectory(dir, DataDirectoryMarkers, DataDirectoryChildren);
        if (!verdict.Allowed)
        {
            return new UninstallOutcome
            {
                Title = $"{title} {dir}",
                Success = false,
                Message = "未删除：" + verdict.Reason,
            };
        }

        if (dryRun)
        {
            return new UninstallOutcome { Title = $"{title} {dir}", Success = true, Message = "（演练，未删除）" };
        }
        try
        {
            Directory.Delete(dir, recursive: true);
            return new UninstallOutcome { Title = $"{title} {dir}", Success = true, Message = "已删除" };
        }
        catch (Exception ex)
        {
            return new UninstallOutcome { Title = $"{title} {dir}", Success = false, Message = ex.Message };
        }
    }

    /// <summary>删除文件或目录（按实际类型）。</summary>
    private static UninstallOutcome RemovePath(string path, string title, bool dryRun)   // 删除文件或目录 //
    {
        if (dryRun)
        {
            return new UninstallOutcome { Title = $"{title} {path}", Success = true, Message = "（演练，未删除）" };
        }
        try
        {
            if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
            else if (File.Exists(path)) File.Delete(path);
            else return new UninstallOutcome { Title = $"{title} {path}", Success = true, Message = "本来就不存在" };
            return new UninstallOutcome { Title = $"{title} {path}", Success = true, Message = "已删除" };
        }
        catch (Exception ex)
        {
            return new UninstallOutcome { Title = $"{title} {path}", Success = false, Message = ex.Message };
        }
    }

    /// <summary>HKLM 下的标记项是否存在（不看值，看项）。</summary>
    private static bool KeyExists()                                                // 注册表项是否存在 //
    {
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var key = baseKey.OpenSubKey(DataLocation.RegistrySubKey);
            return key != null;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>路径比较（忽略大小写与尾部分隔符）。</summary>
    private static bool Same(string a, string b)                                   // 路径是否相同 //
        => string.Equals(a.TrimEnd('\\'), b.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
}
