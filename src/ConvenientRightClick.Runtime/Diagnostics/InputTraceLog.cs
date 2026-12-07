using System.IO;
using System.Text;

namespace ConvenientRightClick.Runtime;

/// <summary>开发期输入事件流日志：把真实手势的每一个输入事件按时间顺序写入文件。
///
/// 与 DebugLog 的区别：这份日志**只记录输入事件流**（按下/移动/唤出/松开），
/// 不做抽样、不受 DebugLog 开关影响，专门用于和模拟手势做逐事件对比。
/// 闪烁只在真实输入下出现，差异必然体现在这条事件流上（事件密度、时序、重复投递）。
/// 仅在 --debug-input-trace 时启用；生产路径下 Enabled 为 false，不产生任何 IO。</summary>
internal static class InputTraceLog
{
    private static readonly object Gate = new();
    private static string? _path;

    /// <summary>当前是否启用。</summary>
    public static bool Enabled { get; private set; }

    /// <summary>启用并把日志写到指定路径。</summary>
    public static void Enable(string path)                                      // 启用事件流日志 //
    {
        lock (Gate)
        {
            _path = path;
            Enabled = true;
            try
            {
                File.WriteAllText(path,
                    $"=== 输入事件流采样 {DateTime.Now:HH:mm:ss} ==={Environment.NewLine}",
                    new UTF8Encoding(false));
            }
            catch (Exception)
            {
                Enabled = false;
            }
        }
    }

    /// <summary>写一行（追加）。</summary>
    public static void Write(string line)                                       // 写一行 //
    {
        if (!Enabled) return;
        lock (Gate)
        {
            try { File.AppendAllText(_path!, line + Environment.NewLine, new UTF8Encoding(false)); }
            catch (Exception) { }
        }
    }
}
