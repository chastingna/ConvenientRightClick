using System.Runtime.InteropServices;

namespace ConvenientRightClick.Core;

/// <summary>快捷键文本解析与按键注入，把 Ctrl+Shift+Esc 这类文本变成真实按键。</summary>
public static class HotkeySender
{
    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint nInputs, IntPtr pInputs, int cbSize);

    private const int INPUT_KEYBOARD = 1;
    private const uint KEYEVENTF_KEYUP = 0x0002;
    private const uint KEYEVENTF_UNICODE = 0x0004;

    [StructLayout(LayoutKind.Sequential)]
    private struct KEYBDINPUT
    {
        public ushort wVk;
        public ushort wScan;
        public uint dwFlags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    /// <summary>Win32 INPUT 结构的键盘分支投影：type 在偏移 0，联合体从偏移 8 开始。</summary>
    [StructLayout(LayoutKind.Explicit, Size = 40)]
    private struct INPUT
    {
        /// <summary>输入类型，键盘为 1。</summary>
        [FieldOffset(0)] public int type;

        /// <summary>联合体中的键盘输入，64 位下 24 字节。</summary>
        [FieldOffset(8)] public KEYBDINPUT ki;
    }

    /// <summary>把单个按键记号解析为虚拟键码，无法识别时返回 0。目录在 <see cref="HotkeyKeys"/>。</summary>
    public static ushort ResolveKey(string token)                              // 解析单个按键记号 //
        => HotkeyKeys.Resolve(token);

    /// <summary>解析快捷键文本为虚拟键码序列，解析失败返回空数组。
    ///
    /// 只用 <c>+</c> 与空格作分隔符：<c>-</c> 本身就是一个键（0xBD），
    /// 再拿它当分隔符会把「Ctrl+-」里的减号吃掉。旧配置里可能存在的
    /// <c>Ctrl-Shift-Esc</c> 写法在整串不含 <c>+</c> 时按 <c>-</c> 兜底拆分。</summary>
    public static ushort[] Parse(string text)                                  // 解析组合快捷键文本 //
    {
        if (string.IsNullOrWhiteSpace(text)) return Array.Empty<ushort>();

        string[] parts = text.Split(new[] { '+', ' ' }, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length <= 1 && text.TrimStart().IndexOf('-') > 0)
        {
            parts = text.Split(new[] { '-', ' ' }, StringSplitOptions.RemoveEmptyEntries);
        }

        var list = new List<ushort>(parts.Length);
        foreach (var p in parts)
        {
            ushort vk = HotkeyKeys.Resolve(p);
            if (vk != 0 && !list.Contains(vk)) list.Add(vk);
        }
        return list.ToArray();
    }

    /// <summary>发送一组组合键：先按下全部修饰键再按普通键，最后逆序抬起。
    /// 顺序不能照抄文本 —— 手写的「C+Ctrl」也必须发成先 Ctrl 后 C，否则目标程序收不到。</summary>
    public static bool Send(string hotkeyText)                                 // 发送组合快捷键 //
    {
        var keys = Parse(hotkeyText);
        if (keys.Length == 0) return false;
        Array.Sort(keys, (a, b) => HotkeyKeys.Rank(a).CompareTo(HotkeyKeys.Rank(b)));

        int size = Marshal.SizeOf<INPUT>();
        var inputs = new INPUT[keys.Length * 2];
        for (int i = 0; i < keys.Length; i++)
        {
            inputs[i] = new INPUT { type = INPUT_KEYBOARD, ki = new KEYBDINPUT { wVk = keys[i] } };
            inputs[keys.Length * 2 - 1 - i] = new INPUT
            {
                type = INPUT_KEYBOARD,
                ki = new KEYBDINPUT { wVk = keys[i], dwFlags = KEYEVENTF_KEYUP },
            };
        }

        IntPtr ptr = Marshal.AllocHGlobal(size * inputs.Length);
        try
        {
            for (int i = 0; i < inputs.Length; i++)
            {
                Marshal.StructureToPtr(inputs[i], ptr + i * size, false);
            }
            uint sent = SendInput((uint)inputs.Length, ptr, size);
            return sent == inputs.Length;
        }
        finally
        {
            Marshal.FreeHGlobal(ptr);
        }
    }

    /// <summary>以 Unicode 方式输入一段文本，用于写入无快捷键可用的内容。</summary>
    public static bool SendText(string text)                                   // 以 Unicode 注入文本 //
    {
        if (string.IsNullOrEmpty(text)) return false;
        int size = Marshal.SizeOf<INPUT>();
        var inputs = new INPUT[text.Length * 2];
        for (int i = 0; i < text.Length; i++)
        {
            inputs[i] = new INPUT
            {
                type = INPUT_KEYBOARD,
                ki = new KEYBDINPUT { wScan = text[i], dwFlags = KEYEVENTF_UNICODE },
            };
            inputs[text.Length + i] = new INPUT
            {
                type = INPUT_KEYBOARD,
                ki = new KEYBDINPUT { wScan = text[i], dwFlags = KEYEVENTF_UNICODE | KEYEVENTF_KEYUP },
            };
        }

        IntPtr ptr = Marshal.AllocHGlobal(size * inputs.Length);
        try
        {
            for (int i = 0; i < inputs.Length; i++) Marshal.StructureToPtr(inputs[i], ptr + i * size, false);
            uint sent = SendInput((uint)inputs.Length, ptr, size);
            return sent == inputs.Length;
        }
        finally
        {
            Marshal.FreeHGlobal(ptr);
        }
    }
}
