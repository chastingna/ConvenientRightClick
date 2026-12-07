using System.IO;

namespace ConvenientRightClick.Runtime;

/// <summary>运行时的**退出记录**：不管是自然退出还是异常退出，都在数据目录里留下原因。
///
/// 为什么必须有：用户报过「轮盘用着用着就退出了，疑似崩溃」，而当时能查的东西只有
/// Windows 事件日志 —— 那里面只有真正的**崩溃**（未处理异常）才有记录，
/// 干净退出的进程一条都不留。于是"定时自杀"这种完全确定的行为，
/// 在没有日志的情况下只能靠猜（那次的原因就是默认打开的 90 秒看门狗）。
///
/// 记录口径：
///   · **启动**也记一条 —— 只有退出没有启动，没法判断两次运行之间过了多久；
///   · 每条都带**具体原因**，而不是笼统的"已退出"；
///   · 异常另起一行把完整调用栈写进去；
///   · `ProcessExit` 只作兜底：**只有前面没记过原因时才写**，
///     否则每条正常退出都会跟着一句"原因未知"，把真正的原因淹掉。
///
/// 落盘位置是数据目录（卸载器会一并删除）。文件超过上限就裁掉前半，
/// 免得长期运行把它涨成几 MB。</summary>
internal static class ExitLog
{
    /// <summary>日志文件名。</summary>
    private const string FileName = "runtime.log";

    /// <summary>文件大小上限（字节），超过就裁掉前面一半。</summary>
    private const long MaxBytes = 256 * 1024;

    /// <summary>本次运行是否已经记过退出原因。</summary>
    private static bool _reasonNoted;

    /// <summary>写入加锁，避免钩子线程与 UI 线程同时写。</summary>
    private static readonly object Gate = new();

    /// <summary>挂上兜底的退出记录。</summary>
    public static void Register()                                               // 挂退出记录 //
    {
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
            Note("进程结束（此前没有记录到更具体的原因）", overwrite: false);
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            NoteFatal("非 UI 线程未处理异常", e.ExceptionObject as Exception);
    }

    /// <summary>记一条启动记录，并重置"已记过原因"状态。</summary>
    public static void NoteStart(string args)                                   // 记录启动 //
    {
        _reasonNoted = false;

        // 「正在运行」标记还在 ⇒ 上一个进程没能正常收尾。
        // 有些退出从进程内部**根本观测不到**（例如核心层直接 Process.Kill，
        // 外部杀进程也一样）：那种情况下没有退出记录不是"没写日志"，而是"被强行结束"。
        // 这里把这件事显式说出来，读日志的人不必再猜。
        bool dirty = File.Exists(MarkerPath);
        if (dirty)
        {
            Write("注意：上一次运行没有留下退出记录（被强制结束或崩溃），下面是新一次运行");
        }

        Write("启动" + (string.IsNullOrWhiteSpace(args) ? string.Empty : " 参数=" + args));
        WriteMarker();
    }

    /// <summary>记一条退出原因。<paramref name="overwrite"/> 为 false 时，
    /// 已经记过原因就不再写（供 ProcessExit 兜底用）。</summary>
    public static void Note(string reason, bool overwrite = true)               // 记录退出原因 //
    {
        lock (Gate)
        {
            if (_reasonNoted && !overwrite) return;
            _reasonNoted = true;
        }
        Write("退出：" + reason);
        ClearMarker();
    }

    /// <summary>记一条异常退出，连同完整调用栈。</summary>
    public static void NoteFatal(string reason, Exception? ex)                  // 记录异常退出 //
    {
        lock (Gate) _reasonNoted = true;
        Write("【异常】" + reason + Environment.NewLine + (ex?.ToString() ?? "(无异常对象)") +
              Environment.NewLine + new string('-', 60));
        ClearMarker();
    }

    /// <summary>「正在运行」标记文件路径。</summary>
    private static string MarkerPath =>
        Path.Combine(ConvenientRightClick.Core.ConfigStore.ConfigDirectory, "runtime.running");

    /// <summary>写下"正在运行"标记。</summary>
    private static void WriteMarker()                                           // 写运行标记 //
    {
        try
        {
            string path = MarkerPath;
            System.IO.Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, $"{Environment.ProcessId} {DateTime.Now:yyyy-MM-dd HH:mm:ss}");
        }
        catch (Exception)
        {
        }
    }

    /// <summary>清掉"正在运行"标记（正常收尾）。</summary>
    private static void ClearMarker()                                           // 清运行标记 //
    {
        try
        {
            if (File.Exists(MarkerPath)) File.Delete(MarkerPath);
        }
        catch (Exception)
        {
        }
    }

    /// <summary>记一条普通信息（不当作退出原因）。</summary>
    public static void Info(string text)                                        // 记录普通信息 //
        => Write(text);

    /// <summary>真正写盘。</summary>
    private static void Write(string text)                                      // 写日志 //
    {
        try
        {
            string dir = ConvenientRightClick.Core.ConfigStore.ConfigDirectory;
            System.IO.Directory.CreateDirectory(dir);
            string path = Path.Combine(dir, FileName);

            // 必须串行化：钩子回调、托盘事件、Dispatcher、Task.Run 都可能在写这个文件。
            // 并发 AppendAllText 会抛 IOException（文件被占用），被下面的 catch 吞掉 ——
            // 而丢掉的正是「退出原因」，那恰恰是本日志存在的唯一目的。
            lock (Gate)
            {
                Trim(path);
                File.AppendAllText(path,
                    $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss}] pid={Environment.ProcessId} {text}{Environment.NewLine}");
            }
        }
        catch (Exception)
        {
            // 连日志都写不出去就只能放弃 —— 绝不能因为记日志再抛一次。
        }
    }

    /// <summary>文件太大就裁掉前半，只保留后半。</summary>
    private static void Trim(string path)                                       // 裁剪过大的日志 //
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length <= MaxBytes) return;

            string[] lines = File.ReadAllLines(path);
            int keep = lines.Length / 2;
            File.WriteAllLines(path, lines[(lines.Length - keep)..]);
        }
        catch (Exception)
        {
        }
    }
}
