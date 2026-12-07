using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using ConvenientRightClick.Core;

// 本程序自己的命名空间就叫 ConvenientRightClick.Uninstaller，
// 会把 Core 里的同名类遮住，所以起个别名。
using Cleanup = ConvenientRightClick.Core.Uninstaller;

namespace ConvenientRightClick.Uninstaller;

/// <summary>卸载器入口。
///
/// 流程：
/// <list type="number">
/// <item>先把正在运行的轮盘/设置程序结束掉（否则它们的文件被占用、删不掉）；</item>
/// <item>列出清单，交互模式下先让用户确认；</item>
/// <item>删数据目录、注册表项、开机自启、临时残留；</item>
/// <item>最后处理**程序目录自己**：交给一个脱离本进程的 cmd 脚本去删 —— 运行中的 exe
///       删不掉自己所在的目录，而重启后删除又会留下痕迹到重启为止。</item>
/// </list>
///
/// 命令行：
///   （无参数）        交互模式，弹确认窗口
///   --silent          静默：不问，直接清完
///   --dry-run         只列清单，什么都不删
///   --data-dir &lt;路径&gt; 指定数据目录（默认按注册表解析）
///   --install-dir &lt;路径&gt; 指定程序目录（默认当前 exe 所在目录）
///   --skip-registry   不碰 HKLM（测试用）
///   --keep-install    不删程序目录（测试用）
///   --log &lt;路径&gt;      把结果写到文件（WinExe 没有控制台，自动化验证靠它）</summary>
internal static class Program
{
    /// <summary>程序入口。</summary>
    [STAThread]
    private static int Main(string[] args)
    {
        var options = ParseArguments(args, out bool silent, out bool dryRun, out bool staged,
            out string? logPath, out string? error);
        if (error != null)
        {
            // 静默模式**绝不弹窗**：自动化调用时弹一个没人点的对话框，会挂在那里不返回。
            if (silent)
            {
                Console.Error.WriteLine("卸载器参数错误：" + error);
                return 2;
            }
            MessageBox.Show(error, "卸载器", MessageBoxButton.OK, MessageBoxImage.Warning);
            return 2;
        }

        // 0) 主流卸载策略：**把自己复制到 %TEMP% 再运行**，然后本进程立刻退出。
        //
        // 为什么要这样：运行中的 exe 删不掉自己所在的目录，而本程序是自包含发布，
        // 启动时会从安装目录加载三百来个 dll —— 只要它还开着，那些文件一个都删不掉。
        // NSIS / Inno Setup 的卸载器都是这么做的（换一个不在那个目录里的进程去删），
        // 它们的前提是"卸载器只有一个文件"；我们靠**单文件自包含发布**满足同样的前提。
        //
        // 暂存成功的话本进程什么都不做就退出，由暂存副本负责后面全部流程；
        // 暂存失败（例如这次跑的是多文件版）就退回脚本方案，功能不受影响。
        if (!staged && !dryRun && !options.KeepInstallDirectory && Cleanup.IsSingleFileDeployment
            && options.InstallDirectory is { Length: > 0 } install
            && Directory.Exists(install) && Cleanup.LooksLikeInstallDirectory(install))
        {
            var stagedArgs = new List<string>(args) { "--staged", "--install-dir", install };
            string? stageDir = Cleanup.StageSelf(stagedArgs, out string stageNote);
            if (stageDir != null) return 0;
            // 走到这里说明暂存没成功，继续用下面的脚本方案（不阻塞卸载）。
            Console.Error.WriteLine("暂存失败，改用脚本方案：" + stageNote);
        }

        // 1) 结束本程序的两个进程：它们的 exe/dll 被占用时目录删不掉。
        // 演练模式下不结束任何进程：只读清单，不动系统。
        int stopped = dryRun ? 0 : StopRunningProcesses();

        // 2) 交互确认（静默模式跳过）。
        IReadOnlyList<string> plan = Cleanup.Plan(options);
        if (!silent && !dryRun)
        {
            var window = new UninstallWindow(plan, stopped);
            if (window.ShowDialog() != true) return 1;
        }

        // 3) 清理。
        IReadOnlyList<UninstallOutcome> results = Cleanup.Run(options);

        // 4) 程序目录。
        //
        // **暂存模式下直接删**：本进程跑在 %TEMP% 的副本里，安装目录中没有任何文件
        // 被它占住，所以这就是一次普通的递归删除 —— 当场完成、结果可验证。
        // 主流卸载器就是这个观感：点完确认，目录当场消失。
        //
        // 非暂存模式（多文件发布、或暂存失败）退回脚本方案：脚本按 PID 等本进程退出，
        // 再重试删除。功能一样，只是目录在窗口关掉之后才消失。
        string? installDirectory = options.InstallDirectory;
        string? purgeScript = null;
        bool qualify = !dryRun && !options.KeepInstallDirectory
                       && installDirectory is { Length: > 0 } && Directory.Exists(installDirectory);

        // ── 程序目录删到什么程度，由**发布清单**决定 ──────────────────────────
        //
        // 清单只能证明"这里装过我的程序"，证明不了"目录里只有我的程序"。
        // 用户可能把发布包解压进自己的文件夹，也可能在里面放了别的东西 —— 那就不能整目录删。
        // 三种处置：整删 / 只删本程序文件保留目录 / 停手。
        var mismatch = MismatchAction.DeleteWhole;      // 清单一致时的正常路径
        bool mismatchDecided = false;
        ReleaseManifest? manifest = null;

        if (!options.KeepInstallDirectory && installDirectory is { Length: > 0 }
            && Directory.Exists(installDirectory))
        {
            manifest = ReleaseManifest.TryLoad(installDirectory, out string manifestProblem);
            ManifestDiff diff = manifest?.Compare(installDirectory)
                                ?? new ManifestDiff { Error = manifestProblem };

            if (dryRun)
            {
                // 演练全程只读：连清单文件都不碰，只报告"正式执行会怎样"。
                results = Append(results, "程序目录 " + installDirectory, diff.IsClean,
                    diff.IsClean
                        ? "（演练）清单一致，正式执行时会整目录删除"
                        : "（演练）清单不一致，正式执行时会先询问 —— " + diff.Summary);
            }
            else if (qualify && !Cleanup.LooksLikeInstallDirectory(installDirectory))
            {
                // 单独把这个 exe 拷到别处运行时，不能把那个文件夹整个删掉。
                results = Append(results, "删除程序目录 " + installDirectory, false,
                    $"已跳过：目录里没有 {Cleanup.RuntimeExeName}，看起来不是本程序的安装目录");
                mismatch = MismatchAction.Stop;
                mismatchDecided = true;
            }
            else if (qualify)
            {
                var verdict = DeleteGuard.CheckDirectory(installDirectory);
                if (!verdict.Allowed)
                {
                    results = Append(results, "删除程序目录 " + installDirectory, false,
                        "未删除：" + verdict.Reason);
                    mismatch = MismatchAction.Stop;
                    mismatchDecided = true;
                }
                else if (diff.IsClean)
                {
                    mismatch = MismatchAction.DeleteWhole;
                    mismatchDecided = true;
                }
                else if (silent)
                {
                    // 无人确认时**中断删除并报错**：自动化里没人能替用户判断
                    // "多出来的东西能不能删"，而删错不可逆。
                    results = Append(results, "删除程序目录 " + installDirectory, false,
                        "已中断（未删除）：程序目录内容与发布清单不一致 —— " + diff.Summary);
                    mismatch = MismatchAction.Stop;
                    mismatchDecided = true;
                }
                else
                {
                    var window = new DirectoryMismatchWindow(diff, installDirectory,
                        allowWholeDelete: !DeleteGuard.ContainsReparsePoint(installDirectory));
                    window.ShowDialog();
                    mismatch = window.Action;
                    mismatchDecided = true;
                }
            }
        }

        if (qualify && mismatchDecided && mismatch == MismatchAction.DeleteListed && manifest != null)
        {
            var report = manifest.DeleteListedEntries(installDirectory!);
            results = Append(results, "删除程序目录内容 " + installDirectory, report.Success,
                report.Summary + "（目录本身保留）");
        }
        else if (qualify && mismatchDecided && mismatch == MismatchAction.Stop)
        {
            results = Append(results, "删除程序目录 " + installDirectory, false,
                "已停止：程序目录保留，里面的额外文件没有被动过");
        }
        else if (qualify && mismatch == MismatchAction.DeleteWhole && staged)
        {
            try
            {
                Directory.Delete(installDirectory!, recursive: true);
                results = Append(results, "删除程序目录 " + installDirectory, true, "已删除");
            }
            catch (Exception ex)
            {
                // 直接删失败就退回脚本方案，不让卸载以"删不掉"收场。
                purgeScript = Cleanup.WritePurgeScript(installDirectory!, Environment.ProcessId, out _);
                results = Append(results, "删除程序目录 " + installDirectory, purgeScript != null,
                    purgeScript != null
                        ? $"直接删除失败（{ex.Message}），已改由脚本在本窗口关闭后删除"
                        : ex.Message);
            }
        }
        else if (qualify && mismatch == MismatchAction.DeleteWhole)
        {
            purgeScript = Cleanup.WritePurgeScript(installDirectory!, Environment.ProcessId, out string note);
            if (purgeScript == null)
            {
                results = Append(results, "删除程序目录 " + installDirectory, false, note);
            }
        }

        // 5) 汇报。
        var text = new StringBuilder();
        text.AppendLine("ConvenientRightClick 卸载" + (dryRun ? "（演练，未删除任何东西）" : ""));
        text.AppendLine();
        if (stopped > 0) text.AppendLine($"已结束正在运行的进程：{stopped} 个");
        text.AppendLine("清理结果：");
        int failed = 0;
        foreach (var outcome in results)
        {
            text.AppendLine("  " + outcome.Display);
            if (!outcome.Success) failed++;
        }

        // 暂存模式下本进程的退出码没人看得到（真正的清理在暂存副本里），
        // 所以把失败项落到 %TEMP%，让自动化与下次交互式卸载都能拿到。
        Cleanup.WritePending(results);
        if (failed > 0)
        {
            text.AppendLine();
            text.AppendLine($"未清理的项已记录到：{Path.Combine(Path.GetTempPath(), Cleanup.PendingFileName)}");
        }
        if (purgeScript != null)
        {
            text.AppendLine($"  ✓ 程序目录将在本窗口关闭后自动删除：{installDirectory}");
        }
        text.AppendLine();
        if (dryRun)
        {
            text.AppendLine("以上是演练结果，**未删除任何东西**。");
        }
        else
        {
            text.AppendLine(failed == 0
                ? (purgeScript != null ? "已完成。程序目录会在几秒内消失，之后主机上不再有任何残留。" : "已完成，主机上不再有任何残留。")
                : $"有 {failed} 项未能清理，见上面的 ✗ 行。");
        }

        if (logPath is { Length: > 0 })
        {
            try { File.WriteAllText(logPath, text.ToString(), new UTF8Encoding(true)); }
            catch (Exception) { /* 写不了日志不影响卸载本身 */ }
        }

        if (silent || dryRun)
        {
            Console.WriteLine(text.ToString());
        }
        else
        {
            MessageBox.Show(text.ToString(), "卸载完成", MessageBoxButton.OK,
                failed == 0 ? MessageBoxImage.Information : MessageBoxImage.Warning);
        }

        // 6) 最后一步：该启动的删除脚本启动，然后立刻退出 ——
        // 脚本要等的就是"本进程消失"这件事，中间不能再有任何阻塞动作。
        //
        //   · 非暂存：脚本删的是安装目录（目录在窗口关掉后消失）。
        //   · 暂存：安装目录**刚才已经删掉了**，这里要清的是我们自己的暂存目录
        //     （在 %TEMP% 里，用户看不见；正常情况下它连自己一起删干净）。
        if (purgeScript != null)
        {
            Cleanup.LaunchPurgeScript(purgeScript, out _);
        }
        else if (staged)
        {
            // 暂存副本要清两样：自己的暂存 exe，以及 `%TEMP%\.net` 下自己的解压缓存。
            // 后者是单文件发布把 WPF 原生 dll 解压出来的（实测每次 8 MB，进程退出后保留），
            // 它被本进程占着，所以只能等我们退出后由脚本带走。
            var ownTargets = new List<string>();
            if (Environment.ProcessPath is { Length: > 0 } ownFile) ownTargets.Add(ownFile);

            string? cacheDirectory = DotnetExtractDirectory();
            if (cacheDirectory != null) ownTargets.Add(cacheDirectory);

            if (ownTargets.Count > 0)
            {
                string? own = Cleanup.WritePurgeScript(ownTargets, Environment.ProcessId, out _);
                if (own != null) Cleanup.LaunchPurgeScript(own, out _);
            }
        }
        return failed == 0 ? 0 : 1;
    }

    /// <summary>单文件发布把原生库解压到的目录（`%TEMP%\.net\<程序集名>`）。
    /// 不是单文件发布、或目录还没生成时返回 null。</summary>
    private static string? DotnetExtractDirectory()                             // 解压缓存目录 //
    {
        if (!Cleanup.IsSingleFileDeployment) return null;
        if (Environment.ProcessPath is not { Length: > 0 } self) return null;

        string name = Path.GetFileNameWithoutExtension(self);
        string dir = Path.Combine(Path.GetTempPath(), ".net", name);
        return Directory.Exists(dir) ? dir : null;
    }

    /// <summary>解析命令行。</summary>
    private static UninstallOptions ParseArguments(string[] args, out bool silent, out bool dryRun,
        out bool staged, out string? logPath, out string? error)
    {
        silent = false;
        dryRun = false;
        staged = false;
        logPath = null;
        error = null;
        string? dataDir = null;
        string? installDir = null;
        string? legacyDir = null;
        bool skipRegistry = false;
        bool keepInstall = false;

        for (int i = 0; i < args.Length; i++)
        {
            switch (args[i])
            {
                case "--silent": silent = true; break;
                case "--dry-run": dryRun = true; break;
                case "--staged": staged = true; break;
                case "--skip-registry": skipRegistry = true; break;
                case "--keep-install": keepInstall = true; break;
                case "--log":
                    if (i + 1 >= args.Length) { error = "--log 后面缺少路径"; break; }
                    logPath = args[++i];
                    break;
                case "--data-dir":
                    if (i + 1 >= args.Length) { error = "--data-dir 后面缺少路径"; break; }
                    dataDir = args[++i];
                    break;
                case "--legacy-dir":
                    if (i + 1 >= args.Length) { error = "--legacy-dir 后面缺少路径"; break; }
                    legacyDir = args[++i];
                    break;
                case "--install-dir":
                    if (i + 1 >= args.Length) { error = "--install-dir 后面缺少路径"; break; }
                    installDir = args[++i];
                    break;
                default:
                    error = "无法识别的参数：" + args[i];
                    break;
            }
            if (error != null) break;
        }

        return new UninstallOptions
        {
            DataDirectory = dataDir,
            LegacyDirectory = legacyDir,
            InstallDirectory = installDir ?? AppContext.BaseDirectory.TrimEnd('\\'),
            SkipMachineRegistry = skipRegistry,
            KeepInstallDirectory = keepInstall,
            DryRun = dryRun,
        };
    }

    /// <summary>结束正在运行的轮盘与设置程序，返回结束的进程数。</summary>
    private static int StopRunningProcesses()                                       // 结束本程序进程 //
    {
        int count = 0;
        foreach (string name in new[] { "ConvenientRightClick.Runtime", "ConvenientRightClick.Settings" })
        {
            foreach (var process in Process.GetProcessesByName(name))
            {
                try
                {
                    process.Kill();
                    process.WaitForExit(3000);
                    count++;
                }
                catch (Exception)
                {
                    // 已经退出或权限不足，忽略。
                }
                finally
                {
                    process.Dispose();
                }
            }
        }
        return count;
    }

    /// <summary>往结果列表末尾追加一条。</summary>
    private static IReadOnlyList<UninstallOutcome> Append(IReadOnlyList<UninstallOutcome> list,
                                                          string title, bool success, string message)   // 追加结果 //
    {
        var copy = new List<UninstallOutcome>(list)
        {
            new UninstallOutcome { Title = title, Success = success, Message = message },
        };
        return copy;
    }
}
