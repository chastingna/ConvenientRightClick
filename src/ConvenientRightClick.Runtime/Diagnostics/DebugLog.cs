using System.IO;
using System.Text;

namespace ConvenientRightClick.Runtime;

/// <summary>开发期诊断日志：默认关闭，只有带 --debug-log 启动时才写文件。</summary>
internal static class DebugLog
{
    private static readonly object Gate = new();
    private static string _path = string.Empty;

    /// <summary>日志是否启用。</summary>
    public static bool Enabled { get; private set; }

    /// <summary>是否跳过作用域判定（仅供自动化验证使用，正常启动绝不可开启）。</summary>
    public static bool BypassScope { get; private set; }

    /// <summary>启用日志并指定输出文件，会清空旧内容。</summary>
    public static void Enable(string path)                                      // 启用诊断日志 //
    {
        try
        {
            _path = path;
            File.WriteAllText(path, "=== ConvenientRightClick 运行时诊断日志 ===\r\n", Encoding.UTF8);
            Enabled = true;
        }
        catch (Exception)
        {
            Enabled = false;
        }
    }

    /// <summary>启用作用域跳过，仅用于无人值守的自动化验证。</summary>
    public static void EnableScopeBypass()                                      // 启用作用域跳过 //
    {
        BypassScope = true;
        Write("警告：已启用作用域跳过，仅应用于自动化验证");
    }

    /// <summary>写入一行带时间戳的日志，未启用时直接返回。</summary>
    public static void Write(string message)                                    // 写入一行日志 //
    {
        if (!Enabled) return;
        try
        {
            lock (Gate)
            {
                File.AppendAllText(_path,
                    DateTime.Now.ToString("HH:mm:ss.fff") + "  " + message + "\r\n", Encoding.UTF8);
            }
        }
        catch (Exception)
        {
            // 日志失败绝不能影响主流程。
        }
    }
}
