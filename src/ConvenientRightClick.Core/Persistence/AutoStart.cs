using System;
using System.IO;
using Microsoft.Win32;

namespace ConvenientRightClick.Core;

/// <summary>开机自启（**只登记轮盘运行时**，不登记设置程序）。
///
/// 位置是 <c>HKCU\Software\Microsoft\Windows\CurrentVersion\Run</c> 下的一个字符串值。
/// 选 HKCU 而不是 HKLM：不需要管理员权限，也不需要弹 UAC —— 开机自启是"这个人自己的
/// 使用习惯"，不是整机策略。
///
/// **不把状态另存一份到 config.json**：注册表本身就是事实来源，
/// 存两份迟早会出现"界面说开着、实际没开"。</summary>
public static class AutoStart
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "ConvenientRightClick";
    private const string RuntimeExeName = "ConvenientRightClick.Runtime.exe";

    /// <summary>轮盘运行时的可执行文件路径。</summary>
    public static string RuntimeExecutablePath { get; } = ResolveRuntimePath();   // 运行时 exe 路径 //

    /// <summary>读取当前是否已登记开机自启，并返回注册表里的命令行原文。</summary>
    public static bool TryGetEnabled(out string registeredCommand, out string error)   // 读取是否自启 //
    {
        registeredCommand = string.Empty;
        error = string.Empty;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath);
            registeredCommand = key?.GetValue(ValueName) as string ?? string.Empty;
            return registeredCommand.Length > 0;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    /// <summary>开启或关闭开机自启。开启时写入运行时 exe 的完整路径（带引号防空格）。</summary>
    public static bool TrySet(bool enabled, out string error)                    // 设置开机自启 //
    {
        error = string.Empty;
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true);
            if (key == null)
            {
                error = "无法打开用户启动项注册表键";
                return false;
            }

            if (enabled)
            {
                key.SetValue(ValueName, "\"" + RuntimeExecutablePath + "\"", RegistryValueKind.String);
            }
            else
            {
                key.DeleteValue(ValueName, throwOnMissingValue: false);
            }
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    /// <summary>注册表里的命令行是否指向**本程序**的运行时（而不是同名残留）。</summary>
    public static bool RegisteredCommandMatches(string registeredCommand)         // 命令行是否指向本程序 //
        => registeredCommand.Replace("\"", string.Empty).Trim()
            .Equals(RuntimeExecutablePath, StringComparison.OrdinalIgnoreCase);

    /// <summary>自启项指向的 exe 已经不存在时，把它改指到**当前这份**运行时。
    ///
    /// 场景：整个程序文件夹被改名或搬走（发布时 `release` 会改名成
    /// `ConvenientRightClick`）。此时注册表里还指着旧路径，开机启动会**静默失败**，
    /// 而界面上的开关看起来还是"已开启"。
    ///
    /// 只在原目标**确实不存在**时才动手：那时这个自启项已经坏了，改指到正在运行的
    /// 这一份不会更糟。目标还在就不碰（用户可能故意指向另一份拷贝）。</summary>
    public static bool RepairIfBroken(out string note)                            // 自启项失效时改指当前路径 //
    {
        note = string.Empty;
        if (!TryGetEnabled(out string command, out _)) return false;

        string target = command.Replace("\"", string.Empty).Trim();
        if (target.Length == 0) return false;
        if (File.Exists(target)) return false;                 // 目标还在，不动
        if (string.Equals(target, RuntimeExecutablePath, StringComparison.OrdinalIgnoreCase)) return false;

        if (!TrySet(true, out string error))
        {
            note = "开机自启失效且改写失败：" + error;
            return false;
        }
        note = $"开机自启原本指向 {target}（已不存在），已改指 {RuntimeExecutablePath}";
        return true;
    }
    /// <summary>定位运行时 exe：先找同目录（发布版），再找源码输出目录（开发期）。</summary>
    private static string ResolveRuntimePath()                                   // 定位运行时 exe //
    {
        string baseDir = AppContext.BaseDirectory;
        string direct = Path.Combine(baseDir, RuntimeExeName);
        if (File.Exists(direct)) return direct;

        string dev = Path.GetFullPath(Path.Combine(baseDir,
            "..", "..", "..", "..", "ConvenientRightClick.Runtime", "bin", "Debug", "net6.0-windows", RuntimeExeName));
        return File.Exists(dev) ? dev : direct;
    }
}
