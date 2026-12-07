using System.Runtime.InteropServices;

namespace ConvenientRightClick.Core;

/// <summary>快捷键按键目录：虚拟键码与显示名的**唯一**映射来源。
///
/// 录制、解析、发送三处共用这一份表，才能保证「录出来的文本一定解析得回来、
/// 解析出来的键一定发得出去」。分开维护会立刻出问题：录制把减号键写成 <c>-</c>，
/// 而解析按 <c>-</c> 拆分隔符，减号就被吃掉（旧代码的 <c>Parse</c> 确实有这个坑）。
///
/// 显示名一律不带 <c>+</c> 与空格：<c>+</c> 是组合分隔符、空格是旧式分隔符。</summary>
public static class HotkeyKeys
{
    /// <summary>Ctrl 虚拟键码。</summary>
    public const ushort Control = 0x11;
    /// <summary>Shift 虚拟键码。</summary>
    public const ushort ShiftKey = 0x10;
    /// <summary>Alt 虚拟键码。</summary>
    public const ushort Alt = 0x12;
    /// <summary>Win 虚拟键码。</summary>
    public const ushort Win = 0x5B;

    [DllImport("user32.dll")]
    private static extern short VkKeyScan(char ch);

    /// <summary>键码 → 显示名。</summary>
    private static readonly Dictionary<ushort, string> NameByCode = BuildNames();

    /// <summary>显示名（含历史别名）→ 键码。</summary>
    private static readonly Dictionary<string, ushort> CodeByName = BuildCodes();

    /// <summary>构造键码到显示名的映射。</summary>
    private static Dictionary<ushort, string> BuildNames()                       // 构造键码到名称的映射 //
    {
        var map = new Dictionary<ushort, string>
        {
            [0x08] = "Backspace", [0x09] = "Tab", [0x0D] = "Enter", [0x1B] = "Esc", [0x20] = "Space",
            [0x10] = "Shift", [0x11] = "Ctrl", [0x12] = "Alt", [0x5B] = "Win",
            [0x13] = "Pause", [0x14] = "CapsLock",
            [0x21] = "PageUp", [0x22] = "PageDown", [0x23] = "End", [0x24] = "Home",
            [0x25] = "Left", [0x26] = "Up", [0x27] = "Right", [0x28] = "Down",
            [0x2C] = "PrintScreen", [0x2D] = "Insert", [0x2E] = "Delete",
            [0x5D] = "Menu", [0x90] = "NumLock", [0x91] = "ScrollLock",
            [0x6A] = "NumMul", [0x6B] = "NumAdd", [0x6C] = "NumSep", [0x6D] = "NumSub",
            [0x6E] = "NumDot", [0x6F] = "NumDiv",
            [0xBA] = ";", [0xBB] = "=", [0xBC] = ",", [0xBD] = "-", [0xBE] = ".", [0xBF] = "/",
            [0xC0] = "`", [0xDB] = "[", [0xDC] = "\\", [0xDD] = "]", [0xDE] = "'",
        };

        for (ushort vk = 0x30; vk <= 0x39; vk++) map[vk] = ((char)vk).ToString();  // 主键盘数字
        for (ushort vk = 0x41; vk <= 0x5A; vk++) map[vk] = ((char)vk).ToString();  // 字母
        for (ushort vk = 0x60; vk <= 0x69; vk++) map[vk] = "Num" + (vk - 0x60);    // 小键盘数字
        for (ushort vk = 0x70; vk <= 0x87; vk++) map[vk] = "F" + (vk - 0x70 + 1);  // F1 ~ F24

        return map;
    }

    /// <summary>构造名称到键码的映射，含旧配置文件里可能出现的写法。</summary>
    private static Dictionary<string, ushort> BuildCodes()                       // 构造名称到键码的映射 //
    {
        var map = new Dictionary<string, ushort>(StringComparer.OrdinalIgnoreCase);
        foreach (var pair in NameByCode) map[pair.Value] = pair.Key;

        map["CONTROL"] = 0x11; map["ESCAPE"] = 0x1B; map["RETURN"] = 0x0D; map["DEL"] = 0x2E;
        map["PGUP"] = 0x21; map["PGDN"] = 0x22; map["PAGEUP"] = 0x21; map["PAGEDOWN"] = 0x22;
        map["MULTIPLY"] = 0x6A; map["ADD"] = 0x6B; map["SUBTRACT"] = 0x6D;
        map["DECIMAL"] = 0x6E; map["DIVIDE"] = 0x6F; map["SEPARATOR"] = 0x6C;
        map["OEM_PLUS"] = 0xBB; map["OEM_MINUS"] = 0xBD; map["OEM_COMMA"] = 0xBC;
        map["OEM_PERIOD"] = 0xBE; map["OEM_1"] = 0xBA; map["OEM_2"] = 0xBF;
        map["OEM_3"] = 0xC0; map["OEM_4"] = 0xDB; map["OEM_5"] = 0xDC;
        map["OEM_6"] = 0xDD; map["OEM_7"] = 0xDE;
        map["LWIN"] = 0x5B; map["RWIN"] = 0x5B; map["WINKEY"] = 0x5B;

        return map;
    }

    /// <summary>归一化左右键变体：LeftCtrl 与 RightCtrl 都算 Ctrl，否则录出来的组合发不出去。</summary>
    public static ushort Normalize(ushort vk)                                    // 归一化左右键变体 //
    {
        return vk switch
        {
            0xA0 or 0xA1 => 0x10,   // LShift / RShift
            0xA2 or 0xA3 => 0x11,   // LCtrl / RCtrl
            0xA4 or 0xA5 => 0x12,   // LAlt / RAlt
            0x5C => 0x5B,           // RWin
            _ => vk,
        };
    }

    /// <summary>取虚拟键码的显示名，目录里没有则返回 null（该类键不参与录制）。</summary>
    public static string? NameOf(ushort vk)                                      // 取键码的显示名 //
        => NameByCode.TryGetValue(Normalize(vk), out string? name) ? name : null;

    /// <summary>判断是否修饰键（Ctrl / Alt / Shift / Win）。</summary>
    public static bool IsModifier(ushort vk)                                     // 是否修饰键 //
        => Normalize(vk) is 0x10 or 0x11 or 0x12 or 0x5B;

    /// <summary>修饰键的规范排序位，顺序取 Ctrl → Alt → Shift → Win；非修饰键排在最后。</summary>
    public static int Rank(ushort vk)                                            // 修饰键规范排序位 //
    {
        return Normalize(vk) switch
        {
            0x11 => 0,
            0x12 => 1,
            0x10 => 2,
            0x5B => 3,
            _ => 4,
        };
    }

    /// <summary>把单个按键记号解析为虚拟键码，无法识别时返回 0。</summary>
    public static ushort Resolve(string token)                                   // 解析单个按键记号 //
    {
        if (string.IsNullOrWhiteSpace(token)) return 0;

        string t = token.Trim();
        if (CodeByName.TryGetValue(t, out ushort vk)) return vk;

        if (t.Length == 1)
        {
            char c = char.ToUpperInvariant(t[0]);
            if (c >= 'A' && c <= 'Z') return c;
            if (c >= '0' && c <= '9') return c;
            // 兜底：按当前键盘布局反查键码（覆盖目录外的符号键）。
            short scan = VkKeyScan(t[0]);
            if (scan != -1) return (ushort)(scan & 0xFF);
        }

        return 0;
    }
}
