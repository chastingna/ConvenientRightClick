using System.Diagnostics;
using System.IO;

namespace ConvenientRightClick.Core;

/// <summary>动作执行的上下文信息，描述用户是在什么位置触发轮盘的。</summary>
public sealed class ActionContext
{
    /// <summary>触发轮盘时鼠标所在的屏幕坐标 X。</summary>
    public int ScreenX { get; init; }

    /// <summary>触发轮盘时鼠标所在的屏幕坐标 Y。</summary>
    public int ScreenY { get; init; }

    /// <summary>手势发生时鼠标下那个窗口的顶层句柄。
    /// 抓它只是两次 Win32 调用（微秒级）；真正的 Shell 查询等动作执行时按需做。</summary>
    public IntPtr TargetWindow { get; init; }

    private bool _folderResolved;
    private string _folder = string.Empty;
    private string _folderError = string.Empty;

    /// <summary>解析手势指向的文件夹。只算一次 —— 动作固定只在单个后台线程上执行，
    /// 因此这里不加锁。取不到时返回 false，并把原因写在 <paramref name="error"/> 里。</summary>
    public bool TryGetFolder(out string folder, out string error)               // 解析手势所在文件夹 //
    {
        if (!_folderResolved)
        {
            _folderResolved = true;
            if (!ExplorerFolder.TryResolve(TargetWindow, out _folder, out _folderError))
            {
                _folder = string.Empty;
            }
        }
        folder = _folder;
        error = _folderError;
        return _folder.Length > 0;
    }
}

/// <summary>动作执行结果，供运行时决定是否给出提示。</summary>
public readonly struct ActionResult
{
    /// <summary>是否执行成功。</summary>
    public bool Success { get; init; }

    /// <summary>失败原因或成功说明。</summary>
    public string Message { get; init; }

    /// <summary>构造成功结果。</summary>
    public static ActionResult Ok(string message = "") => new() { Success = true, Message = message };

    /// <summary>构造失败结果。</summary>
    public static ActionResult Fail(string message) => new() { Success = false, Message = message };
}

/// <summary>动作执行器：把扇区绑定动作翻译为真实系统操作。</summary>
public static class ActionExecutor
{
    /// <summary>执行指定动作，任何异常都被捕获并转为失败结果。</summary>
    public static ActionResult Execute(ActionConfig action, ActionContext? context = null)   // 执行扇区动作 //
    {
        try
        {
            switch (action.Kind)
            {
                case ActionKind.None:
                    return ActionResult.Fail("空动作");
                case ActionKind.Hotkey:
                    return HotkeySender.Send(action.Hotkey)
                        ? ActionResult.Ok()
                        : ActionResult.Fail("快捷键解析失败");
                case ActionKind.Launch:
                    return Launch(action.Target, action.Arguments);
                case ActionKind.RunFile:
                    return Launch(action.Target, action.Arguments);
                case ActionKind.NewFile:
                    return NewFile(action.Suffix, context);
                case ActionKind.CloseRuntime:
                    return CloseRuntime();
                case ActionKind.OpenPath:
                    return OpenTarget(action.Target);
                case ActionKind.OpenTerminal:
                    return OpenTerminal(action.Target);
                case ActionKind.System:
                    return SystemTaskRunner.Run(action.SystemTask, context);
                case ActionKind.OpenSettings:
                    return OpenTarget(SettingsExecutablePath());
                case ActionKind.SubMenu:
                    // 二级目录自己不执行动作：它的动作在二级扇区上。
                    // 正常路径下运行时不会把父扇区当结果（见 WheelSurface.SelectedAction），
                    // 这里只是兜底，免得将来某条路径漏判时静默什么都不发生。
                    return ActionResult.Fail("二级目录本身没有动作，请指向展开后的二级扇区");
                default:
                    return ActionResult.Fail("未知动作类型");
            }
        }
        catch (Exception ex)
        {
            return ActionResult.Fail(ex.Message);
        }
    }

    /// <summary>在当前位置新建一个带指定后缀的空文件。
    ///
    /// **不打开、也不选中资源管理器**：以前建完会 `explorer /select` 把文件选中，
    /// 但那个目录没开着窗口时就会**弹出一个新的资源管理器窗口** ——
    /// 用户只是要建个文件，却被顶走一个窗口。建文件就只建文件。</summary>
    public static ActionResult NewFile(string suffix, ActionContext? context)   // 新建文件 //
    {
        if (context == null) return ActionResult.Fail("缺少执行上下文");
        return context.TryGetFolder(out string directory, out string error)
            ? NewFileIn(directory, suffix)
            : ActionResult.Fail(error);
    }

    /// <summary>在指定目录里新建文件。与"目录从哪来"解耦，便于单独验证。</summary>
    public static ActionResult NewFileIn(string directory, string suffix)        // 在指定目录新建文件 //
    {
        if (!NewFileNaming.TryCreate(directory, suffix, out string created, out string error))
        {
            return ActionResult.Fail($"新建文件失败：{error}");
        }

        return ActionResult.Ok($"已新建 {System.IO.Path.GetFileName(created)}");
    }

    /// <summary>关闭轮盘运行时。
    ///
    /// 运行时自己会先拦截这个动作走正常退出（摘钩子 + 撤托盘），走到这里的是
    /// **非运行时的调用者**（调试工具），因此按进程名结束它。</summary>
    public static ActionResult CloseRuntime()                                  // 关闭轮盘运行时 //
    {
        const string processName = "ConvenientRightClick.Runtime";
        int killed = 0;
        foreach (var process in Process.GetProcessesByName(processName))
        {
            try
            {
                process.Kill();
                killed++;
            }
            catch (Exception)
            {
                // 权限不足或已经退出，忽略。
            }
            finally
            {
                process.Dispose();
            }
        }
        return killed > 0 ? ActionResult.Ok("轮盘已关闭") : ActionResult.Fail("轮盘运行时未在运行");
    }

    /// <summary>启动可执行程序并可选附加命令行参数。</summary>
    public static ActionResult Launch(string target, string arguments)          // 启动外部程序 //
    {
        if (string.IsNullOrWhiteSpace(target)) return ActionResult.Fail("未指定程序路径");
        var psi = new ProcessStartInfo
        {
            FileName = ExpandPath(target),
            UseShellExecute = true,
            WorkingDirectory = SafeDirectory(ExpandPath(target)),
        };
        if (!string.IsNullOrWhiteSpace(arguments)) psi.Arguments = arguments;
        Process.Start(psi);
        return ActionResult.Ok();
    }

    /// <summary>用系统默认关联方式打开路径、文件或网址。</summary>
    public static ActionResult OpenTarget(string target)                        // 打开路径或网址 //
    {
        if (string.IsNullOrWhiteSpace(target)) return ActionResult.Fail("未指定路径");
        string expanded = ExpandPath(target);
        var psi = new ProcessStartInfo { FileName = expanded, UseShellExecute = true };
        Process.Start(psi);
        return ActionResult.Ok();
    }

    /// <summary>在指定目录打开终端，未指定时使用用户主目录。</summary>
    public static ActionResult OpenTerminal(string directory)                   // 在指定目录打开终端 //
    {
        string dir = string.IsNullOrWhiteSpace(directory)
            ? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
            : ExpandPath(directory);
        if (!Directory.Exists(dir)) dir = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var psi = new ProcessStartInfo
        {
            FileName = "cmd.exe",
            Arguments = "/c start \"\" wt.exe -d \"" + dir + "\" || start \"\" cmd.exe /K cd /d \"" + dir + "\"",
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = dir,
        };
        Process.Start(psi);
        return ActionResult.Ok();
    }

    /// <summary>定位设置程序可执行文件，优先同目录，其次向上查找源码输出目录。</summary>
    public static string SettingsExecutablePath()                               // 定位设置程序路径 //
    {
        string baseDir = AppContext.BaseDirectory;
        string direct = Path.Combine(baseDir, "ConvenientRightClick.Settings.exe");
        if (File.Exists(direct)) return direct;

        string dev = Path.Combine(baseDir, "..", "..", "..", "..", "ConvenientRightClick.Settings", "bin", "Debug", "net6.0-windows", "ConvenientRightClick.Settings.exe");
        string full = Path.GetFullPath(dev);
        return File.Exists(full) ? full : direct;
    }

    /// <summary>展开环境变量并去掉路径首尾引号。</summary>
    private static string ExpandPath(string path)                               // 展开环境变量与引号 //
    {
        string p = path.Trim().Trim('"');
        return Environment.ExpandEnvironmentVariables(p);
    }

    /// <summary>安全取得所在目录，目录不存在时退回用户主目录。</summary>
    private static string SafeDirectory(string filePath)                        // 取得可用的工作目录 //
    {
        try
        {
            string? dir = Path.GetDirectoryName(filePath);
            return string.IsNullOrEmpty(dir) || !Directory.Exists(dir)
                ? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
                : dir;
        }
        catch (Exception)
        {
            return Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        }
    }
}
