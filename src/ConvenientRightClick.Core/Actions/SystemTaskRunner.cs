using System;
using System.IO;
using System.Runtime.InteropServices;

namespace ConvenientRightClick.Core;

/// <summary>系统预定义动作的执行实现，全部包在异常保护内，避免影响轮盘主流程。
///
/// 「当前文件夹从哪来」不在这里决定 —— 统一由 <see cref="ActionContext.TryGetFolder"/>
/// 走 <see cref="ExplorerFolder"/>。这里只负责"拿到目录之后做什么"。</summary>
public static class SystemTaskRunner
{
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool LockWorkStation();

    /// <summary>执行系统预定义任务。</summary>
    public static ActionResult Run(SystemTask task, ActionContext? context)     // 执行系统预定义任务 //
    {
        try
        {
            switch (task)
            {
                case SystemTask.TaskManager:
                    return ActionExecutor.Launch("taskmgr.exe", string.Empty);
                case SystemTask.LockScreen:
                    return LockWorkStation() ? ActionResult.Ok() : ActionResult.Fail("锁屏调用失败");
                case SystemTask.CopyPath:
                    return CopyPathIn(RequireFolder(context));
                case SystemTask.NewFolder:
                    return CreateFolderHere(context);
                case SystemTask.OpenTerminalHere:
                    if (!TryRequireFolder(context, out string dir, out string error)) return ActionResult.Fail(error);
                    return ActionExecutor.OpenTerminal(dir);
                case SystemTask.ShowDesktop:
                    return ShowDesktop();
                case SystemTask.OpenSystemSettings:
                    return ActionExecutor.OpenTarget("ms-settings:");
                default:
                    return ActionResult.Fail("未定义的系统动作");
            }
        }
        catch (Exception ex)
        {
            return ActionResult.Fail(ex.Message);
        }
    }

    /// <summary>取手势所在文件夹，失败时返回带原因的失败结果。</summary>
    private static bool TryRequireFolder(ActionContext? context, out string folder, out string error)   // 取手势目录 //
    {
        folder = string.Empty;
        error = "无法确定当前文件夹";
        if (context != null && context.TryGetFolder(out folder, out error)) return true;
        folder = string.Empty;
        return false;
    }

    /// <summary>取手势所在文件夹；取不到时抛异常（供包在 try 里的分支使用）。</summary>
    private static string RequireFolder(ActionContext? context)                 // 取手势目录或抛异常 //
        => TryRequireFolder(context, out string folder, out string error) ? folder : throw new InvalidOperationException(error);

    /// <summary>把手势所在文件夹复制到剪贴板。</summary>
    public static ActionResult CopyCurrentPath(ActionContext? context)          // 复制当前路径到剪贴板 //
        => TryRequireFolder(context, out string dir, out string error)
            ? CopyPathIn(dir)
            : ActionResult.Fail(error);

    /// <summary>把指定路径复制到剪贴板。</summary>
    public static ActionResult CopyPathIn(string directory)                     // 复制指定路径 //
    {
        if (string.IsNullOrWhiteSpace(directory)) return ActionResult.Fail("无法确定当前路径");
        try
        {
            System.Windows.Clipboard.SetText(directory);
            return ActionResult.Ok(directory);
        }
        catch (Exception ex)
        {
            return ActionResult.Fail(ex.Message);
        }
    }

    /// <summary>在手势所在文件夹里新建一个不重名的文件夹。</summary>
    public static ActionResult CreateFolderHere(ActionContext? context)         // 在手势所在位置新建文件夹 //
        => TryRequireFolder(context, out string dir, out string error)
            ? CreateFolderIn(dir)
            : ActionResult.Fail(error);

    /// <summary>在指定目录里新建一个不重名的文件夹。与"目录从哪来"解耦，便于单独验证。</summary>
    public static ActionResult CreateFolderIn(string directory)                 // 在指定目录新建文件夹 //
    {
        if (!Directory.Exists(directory)) return ActionResult.Fail($"目标目录不存在：{directory}");
        try
        {
            const string name = "新建文件夹";
            string path = Path.Combine(directory, name);
            int i = 2;
            while (Directory.Exists(path) || File.Exists(path))
            {
                path = Path.Combine(directory, name + " (" + i + ")");
                i++;
            }
            Directory.CreateDirectory(path);
            return ActionResult.Ok(path);
        }
        catch (Exception ex)
        {
            return ActionResult.Fail(ex.Message);
        }
    }

    /// <summary>显示桌面，等价于系统 Win+D 操作。</summary>
    public static ActionResult ShowDesktop()                                    // 显示桌面 //
    {
        if (HotkeySender.Send("Win+D")) return ActionResult.Ok();
        return ActionResult.Fail("无法发送显示桌面快捷键");
    }
}
