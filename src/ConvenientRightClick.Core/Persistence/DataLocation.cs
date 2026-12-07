using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security.Principal;
using Microsoft.Win32;

namespace ConvenientRightClick.Core;

/// <summary>数据目录的来源。</summary>
public enum DataLocationSource
{
    /// <summary>来自注册表 HKLM\CONVENIENT_RIGHT_CLICK 的 DATA_DIR。</summary>
    Registry,

    /// <summary>注册表没有设置（新用户）：使用默认位置，并等待默认初始化写入注册表。</summary>
    Default,

    /// <summary>注册表设置了但该位置当前不可用：临时回退到默认位置。</summary>
    Fallback,
}

/// <summary>数据文件夹位置的**唯一**决定者。
///
/// 为什么用注册表而不是启动参数：运行时与设置程序是**两个进程**，
/// 任何依赖启动方式（快捷方式、托盘菜单、运行时拉起设置）的传参方式都可能漏带，
/// 一旦两边认了不同的目录，表现就是「设置改了但轮盘不变」，而且极难排查。
///
/// 位置来自 <c>HKEY_LOCAL_MACHINE\CONVENIENT_RIGHT_CLICK</c> 下的字符串值 <c>DATA_DIR</c>。
/// 读注册表不需要管理员权限；**写**需要，所以写入统一走
/// <see cref="TryWriteRegistryDirectory"/>（会让系统弹一次 UAC）。
///
/// 运行时只读不写、永不提权；读不到就按新用户处理，用默认位置。</summary>
public static class DataLocation
{
    /// <summary>注册表项完整路径（界面上展示用）。</summary>
    public const string RegistryKeyPath = @"HKEY_LOCAL_MACHINE\SOFTWARE\CONVENIENT_RIGHT_CLICK";

    /// <summary>注册表项名（不含根键）。</summary>
    /// <remarks>为什么不是 HKLM 根下直接建键：**做不到**。HKLM 的直接子键只有
    /// HARDWARE / SAM / SECURITY / SOFTWARE / SYSTEM，在根下新建键会返回
    /// 「参数错误」（已提权实测确认，不是权限问题）。
    /// 业界惯例同样是 <c>HKLM\SOFTWARE\&lt;厂商&gt;\&lt;产品&gt;</c> —— 火绒的
    /// <c>Huorong\Sysdiag\app\DataPath</c>、Windows Defender 的
    /// <c>ProductAppDataPath</c>、Android Studio 的 <c>UserSettingsPath</c> 都走这一层。</remarks>
    public const string RegistrySubKey = @"SOFTWARE\CONVENIENT_RIGHT_CLICK";

    /// <summary>存放数据目录的字符串值名。</summary>
    public const string RegistryValueName = "DATA_DIR";

    private const string FolderName = "ConvenientRightClick";

    /// <summary>改名前的目录名，只用于一次性迁移。</summary>
    private const string LegacyFolderName = "RadialMenu";

    /// <summary>默认数据目录：%APPDATA%\ConvenientRightClick（注册表未设置时使用）。</summary>
    public static string DefaultDirectory { get; } = Path.Combine(                    // 默认数据目录 //
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), FolderName);

    /// <summary>改名前的数据目录：%APPDATA%\RadialMenu，只用于一次性迁移。</summary>
    public static string LegacyDefaultDirectory { get; } = Path.Combine(              // 改名前的数据目录 //
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), LegacyFolderName);

    private static readonly object Gate = new();
    private static string? _directory;
    private static DataLocationSource _source = DataLocationSource.Default;
    private static string? _problem;
    private static string? _migration;

    /// <summary>触发一次解析（含旧数据迁移），应在两端启动的最早时刻调用。</summary>
    public static void Initialize() => _ = Directory;                                 // 启动时解析一次 //

    /// <summary>当前生效的数据目录。首次访问时解析并缓存，之后不再变（除了 Adopt）。</summary>
    public static string Directory                                                    // 当前生效的数据目录 //
    {
        get
        {
            lock (Gate)
            {
                if (_directory == null) Resolve();
                return _directory!;
            }
        }
    }

    /// <summary>当前路径的来源：注册表 / 默认位置 / 回退。</summary>
    public static DataLocationSource Source                                           // 路径来源 //
    {
        get { _ = Directory; return _source; }
    }

    /// <summary>回退原因；没有回退时为 null。</summary>
    public static string? Problem                                                     // 回退原因 //
    {
        get { _ = Directory; return _problem; }
    }

    /// <summary>旧数据迁移的说明；没有迁移时为 null。</summary>
    public static string? MigrationNote                                               // 迁移说明 //
    {
        get { _ = Directory; return _migration; }
    }

    /// <summary>注册表里是否已经写好了该项（决定要不要做默认初始化）。</summary>
    public static bool IsPinnedToRegistry => ReadRegistryDirectory() != null;        // 注册表是否已设置 //

    /// <summary>解析数据目录：读注册表 → 校验可用性 → 必要时回退 → 迁移旧数据。</summary>
    private static void Resolve()                                                     // 解析数据目录 //
    {
        string? registered = ReadRegistryDirectory();
        if (!string.IsNullOrWhiteSpace(registered))
        {
            if (IsUsable(registered, out string reason))
            {
                _directory = registered;
                _source = DataLocationSource.Registry;
                _problem = null;
            }
            else
            {
                // 注册表写的是一个当前用不了的位置（移动盘没插、网络位置断了、没权限）。
                // 这里**不能**把它当成「新用户」静默重置，否则看起来就像配置自己丢了；
                // 临时回退到默认位置，并把原因留在界面上。
                _directory = DefaultDirectory;
                _source = DataLocationSource.Fallback;
                _problem = $"注册表指定的目录不可用：{reason}";
            }
        }
        else
        {
            _directory = DefaultDirectory;
            _source = DataLocationSource.Default;
            _problem = null;
        }

        // 只有落在默认位置时才自动搬旧数据。用户手动选的自定义目录要不要搬，
        // 由界面上的确认框决定（空目录也是一种正当选择）。
        if (string.Equals(_directory, DefaultDirectory, StringComparison.OrdinalIgnoreCase))
        {
            _migration = MigrateLegacyDefault();
        }
    }

    /// <summary>丢弃解析缓存，下次访问重新解析（注册表改动之后用）。</summary>
    public static void Invalidate()                                                   // 丢弃解析缓存 //
    {
        lock (Gate)
        {
            _directory = null;
            _problem = null;
            _migration = null;
        }
    }

    /// <summary>界面切换目录成功后立即采用新路径，不再重新探测。</summary>
    public static void Adopt(string directory)                                        // 立即采用新目录 //
    {
        lock (Gate)
        {
            _directory = directory;
            _source = DataLocationSource.Registry;
            _problem = null;
            _migration = null;
        }
    }

    /// <summary>读取注册表里的数据目录；没有设置或读不到时返回 null。</summary>
    public static string? ReadRegistryDirectory()                                     // 读注册表里的数据目录 //
    {
        try
        {
            // 显式指定 64 位视图：HKLM\SOFTWARE 会受 WOW64 重定向影响，
            // 32 位进程默认会读到 SOFTWARE\WOW6432Node 下，与 reg.exe 写入的位置不一致。
            using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var key = baseKey.OpenSubKey(RegistrySubKey);
            if (key?.GetValue(RegistryValueName) is not string raw) return null;
            if (string.IsNullOrWhiteSpace(raw)) return null;

            // 允许值里写 %APPDATA% 这类变量，方便做成「跟着用户走」的路径。
            return Environment.ExpandEnvironmentVariables(raw.Trim().Trim('"'));
        }
        catch (Exception)
        {
            // 权限不足、项被删掉都按「没有设置」处理，由上层走默认位置。
            return null;
        }
    }

    /// <summary>把数据目录写入注册表，需要管理员权限；未提权时由系统弹一次 UAC。</summary>
    public static bool TryWriteRegistryDirectory(string directory, out string error)  // 提权写入注册表 //
    {
        error = "";
        try
        {
            if (IsElevated())
            {
                using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
                using var key = baseKey.CreateSubKey(RegistrySubKey, writable: true);
                if (key == null)
                {
                    error = "无法打开注册表项";
                    return false;
                }
                key.SetValue(RegistryValueName, directory, RegistryValueKind.String);
            }
            else
            {
                if (!RunElevatedReg($"add \"HKLM\\{RegistrySubKey}\" /v {RegistryValueName} /t REG_SZ " +
                                    $"/d \"{directory}\" /f /reg:64", out error))
                {
                    return false;
                }
            }

            // 回读校验：写进去的和读出来的一致才算成功。
            string? readBack = ReadRegistryDirectory();
            if (!string.Equals(readBack, directory, StringComparison.OrdinalIgnoreCase))
            {
                error = "写入后回读不一致";
                return false;
            }

            Invalidate();
            return true;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            error = "已取消管理员授权";
            return false;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    /// <summary>删除整个注册表项（回档、以及迁移失败时还原用），需要管理员权限。</summary>
    public static bool TryDeleteRegistryDirectory(out string error)                   // 提权删除注册表项 //
    {
        error = "";
        try
        {
            if (IsElevated())
            {
                using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
                baseKey.DeleteSubKeyTree(RegistrySubKey, throwOnMissingSubKey: false);
            }
            else if (!RunElevatedReg($"delete \"HKLM\\{RegistrySubKey}\" /f /reg:64", out error))
            {
                return false;
            }

            Invalidate();
            return true;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            error = "已取消管理员授权";
            return false;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    /// <summary>以管理员身份跑一次 reg.exe（未提权时由系统弹一次 UAC）。</summary>
    private static bool RunElevatedReg(string arguments, out string error)            // 提权执行 reg.exe //
    {
        error = "";

        // UseShellExecute 必须为 true 才能用 runas，而它无法重定向输出，
        // 所以套一层 cmd 把 reg.exe 的输出写进临时文件 ——
        // 只报「退出码 1」根本看不出是被拒绝还是参数写错。
        string log = Path.Combine(Path.GetTempPath(), "convenientrightclick-reg.log");
        try { File.Delete(log); } catch (Exception) { }

        var startInfo = new ProcessStartInfo("cmd.exe", $"/c reg.exe {arguments} > \"{log}\" 2>&1")
        {
            UseShellExecute = true,
            Verb = "runas",
            WindowStyle = ProcessWindowStyle.Hidden,
        };

        using var process = Process.Start(startInfo);
        if (process == null)
        {
            error = "无法启动提权进程";
            return false;
        }
        process.WaitForExit();

        if (process.ExitCode != 0)
        {
            string detail = "";
            try
            {
                if (File.Exists(log)) detail = File.ReadAllText(log).Trim();
            }
            catch (Exception)
            {
                // 读不到日志就退回退出码，总比没有强。
            }
            error = string.IsNullOrWhiteSpace(detail)
                ? $"操作被拒绝（退出码 {process.ExitCode}）"
                : detail;
            return false;
        }

        try { if (File.Exists(log)) File.Delete(log); } catch (Exception) { }
        return true;
    }

    /// <summary>切换数据目录：**注册表改动与数据迁移捆绑成一个事务**。
    ///
    /// 次序以注册表写入为**提交点**：
    /// <list type="number">
    /// <item>先做拒绝性检查（不能是当前目录、不能互相嵌套、目标必须可写）—— 失败则什么都没动；</item>
    /// <item>写注册表（弹一次 UAC）—— 用户点「否」就中止，一个文件都不会被复制；</item>
    /// <item>把当前数据整棵迁移到新目录 —— 这一步失败就把注册表还原回改动前的值，
    ///       避免「注册表指向一个没有数据的目录」这种半成品状态。</item>
    /// </list>
    /// 这样就杜绝了旧实现的「数据已经搬走、注册表却没改成」的中间态。</summary>
    public static bool TryChangeDirectory(string target, out string error, out string note)  // 捆绑切换数据目录 //
    {
        error = "";
        note = "";

        string current = Directory;                       // 先触发解析，拿到当前目录
        target = Path.GetFullPath(target);
        bool sameAsCurrent = string.Equals(target, current, StringComparison.OrdinalIgnoreCase);

        if (!sameAsCurrent)
        {
            // 互相嵌套会让 CopyTree 把新目录当成源目录的子目录反复枚举，必须挡住。
            if (IsInside(target, current) || IsInside(current, target))
            {
                error = "目标目录不能是当前数据目录的子目录或父目录。";
                return false;
            }
        }

        if (!IsUsable(target, out string unusable))
        {
            error = "目标目录不可用：" + unusable;
            return false;
        }

        // ── 目标就是当前目录：只把路径写进注册表，不复制任何数据 ──────────────
        // 「更改数据目录」曾经在目标 == 当前时直接拒绝，于是「注册表里还没有值、
        // 又想把现在这个默认位置固定下来」就没有入口了。这里补上这个空档。
        if (sameAsCurrent)
        {
            if (RegistryHolds(target))
            {
                note = "注册表里已经是这个路径，未做改动。";
                return true;
            }
            if (!TryWriteRegistryDirectory(target, out string pinError))
            {
                error = "写入注册表失败：" + pinError;
                return false;
            }
            note = "已把当前数据目录写入注册表（未复制任何数据）。";
            return true;
        }

        // ── 提交点：注册表先改。用户不授权就中止，此时一个文件都还没复制。──
        string? previous = ReadRegistryDirectory();
        if (!TryWriteRegistryDirectory(target, out string writeError))
        {
            error = "改写注册表失败，未做任何改动：" + writeError;
            return false;
        }

        try
        {
            // 当前目录的数据整棵搬过去；顺带把改名前的旧目录也带上
            // （用户可能在自动迁移之前就改了目录，那时旧数据还只在 RadialMenu 下）。
            CopyTree(current, target);
            if (HasLegacyData() && !File.Exists(Path.Combine(target, "config.json")))
            {
                CopyTree(LegacyDefaultDirectory, target);
            }
        }
        catch (Exception ex)
        {
            bool restored = string.IsNullOrWhiteSpace(previous)
                ? TryDeleteRegistryDirectory(out _)
                : TryWriteRegistryDirectory(previous!, out _);
            Invalidate();
            error = "迁移数据失败：" + ex.Message;
            note = restored
                ? "已把注册表还原到改动前的状态，数据目录未改变。"
                : "注册表还原失败，请手动改回 " + (string.IsNullOrWhiteSpace(previous) ? "（删除该注册表项）" : previous);
            return false;
        }

        Adopt(target);
        note = $"数据目录已改为 {target}，数据已迁移（原位置保留未删）。";
        return true;
    }

    /// <summary>注册表里是否已经正是这个路径。</summary>
    private static bool RegistryHolds(string directory)                               // 注册表是否已是该路径 //
        => string.Equals(ReadRegistryDirectory(), directory, StringComparison.OrdinalIgnoreCase);

    /// <summary>判断 <paramref name="candidate"/> 是否位于 <paramref name="parent"/> 之内。</summary>
    private static bool IsInside(string candidate, string parent)                     // 判断目录是否被包含 //
    {
        string prefix = parent.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return candidate.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>当前进程是否已提权（决定写注册表是直接写还是走 UAC）。</summary>
    public static bool IsElevated()                                                   // 当前进程是否管理员 //
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>把数据（含子目录）复制到另一个目录，用于切换目录与旧数据迁移。</summary>
    public static void CopyTree(string source, string target)                          // 复制整棵数据目录 //
    {
        System.IO.Directory.CreateDirectory(target);
        foreach (string file in System.IO.Directory.EnumerateFiles(source))
        {
            File.Copy(file, Path.Combine(target, Path.GetFileName(file)), overwrite: true);
        }
        foreach (string dir in System.IO.Directory.EnumerateDirectories(source))
        {
            CopyTree(dir, Path.Combine(target, Path.GetFileName(dir)));
        }
    }

    /// <summary>旧版目录有没有值得迁移的配置。</summary>
    public static bool HasLegacyData()                                                // 旧目录是否有数据 //
        => File.Exists(Path.Combine(LegacyDefaultDirectory, "config.json"));

    /// <summary>把旧版 %APPDATA%\RadialMenu 的数据复制到新的默认位置。</summary>
    private static string? MigrateLegacyDefault()                                      // 一次性迁移旧数据 //
    {
        try
        {
            string legacy = LegacyDefaultDirectory;
            if (string.Equals(legacy, DefaultDirectory, StringComparison.OrdinalIgnoreCase)) return null;
            if (File.Exists(Path.Combine(DefaultDirectory, "config.json"))) return null;
            if (!File.Exists(Path.Combine(legacy, "config.json"))) return null;

            CopyTree(legacy, DefaultDirectory);
            return $"已把旧位置 {legacy} 的数据复制到 {DefaultDirectory}（旧目录保留未删）";
        }
        catch (Exception ex)
        {
            return "旧数据迁移失败：" + ex.Message;
        }
    }

    /// <summary>探测目录是否可用：必须是绝对路径、所在盘存在、能建目录、能写文件。</summary>
    private static bool IsUsable(string directory, out string reason)                 // 探测目录是否可写 //
    {
        reason = "";
        try
        {
            if (string.IsNullOrWhiteSpace(directory))
            {
                reason = "路径为空";
                return false;
            }
            if (!Path.IsPathRooted(directory))
            {
                reason = "不是绝对路径";
                return false;
            }

            string? root = Path.GetPathRoot(directory);
            if (!string.IsNullOrEmpty(root) && !System.IO.Directory.Exists(root))
            {
                reason = $"位置不存在（{root}），可能是移动盘没插或网络位置未连接";
                return false;
            }

            System.IO.Directory.CreateDirectory(directory);
            string probe = Path.Combine(directory, ".write-test.tmp");
            File.WriteAllText(probe, "ok");
            File.Delete(probe);
            return true;
        }
        catch (Exception ex)
        {
            reason = ex.Message;
            return false;
        }
    }
}
