namespace ConvenientRightClick.Core;

/// <summary>快捷键录制状态机。
///
/// 录制窗口按需求定义：**从按下第一个按键开始，直到键盘上不再有任何键被按住为止**
/// （<see cref="KeyDown"/> 里进入录制，<see cref="KeyUp"/> 里发现手全松开了就结束）。
///
/// 窗口内的按下顺序不影响结果，规则两条：
/// 1. 修饰键统一排到组合前面，并按 Ctrl → Alt → Shift → Win 的规范顺序排列 ——
///    发送时要先按下修饰键，顺序错了目标程序收不到组合键。
/// 2. 非修饰键只保留**最后**按下的那个：修饰键 + 一个普通键才是能发送的组合，
///    中途按错的普通键会被后来的顶掉（例如 Ctrl 按住时按了 C 又按 V，得到 Ctrl+V）。
///
/// 不认识的键（媒体键、输入法键等）直接丢弃，不进组合。</summary>
public sealed class HotkeyCapture
{
    /// <summary>当前仍被按住的键，按下的先后顺序。</summary>
    private readonly List<ushort> _held = new();

    /// <summary>已纳入本次组合的修饰键。</summary>
    private readonly List<ushort> _mods = new();

    /// <summary>组合里的普通键（最后一个按下的非修饰键）。</summary>
    private ushort _main;

    /// <summary>是否正在录制。</summary>
    public bool IsRecording { get; private set; }

    /// <summary>录制产出的组合文本；只有修饰键时为空串。</summary>
    public string Result { get; private set; } = string.Empty;

    /// <summary>录制中用于实时显示的组合文本（缺少普通键时带省略号）。</summary>
    public string LiveText { get; private set; } = string.Empty;

    /// <summary>是否录到了可用的组合（至少含一个普通键）。</summary>
    public bool HasResult => Result.Length > 0;

    /// <summary>上一轮录制是否只有修饰键、因而作废。</summary>
    public bool IsInvalid { get; private set; }

    /// <summary>清空状态，回到「还没按下任何键」。</summary>
    public void Reset()                                                          // 清空录制状态 //
    {
        _held.Clear();
        _mods.Clear();
        _main = 0;
        IsRecording = false;
        IsInvalid = false;
        Result = string.Empty;
        LiveText = string.Empty;
    }

    /// <summary>放弃本次录制。</summary>
    public void Cancel() => Reset();                                             // 放弃本次录制 //

    /// <summary>记录一次按键按下。上一轮已结束时，这一下就是新一轮的第一个键。</summary>
    public void KeyDown(ushort vk)                                               // 记录按键按下 //
    {
        vk = HotkeyKeys.Normalize(vk);
        if (HotkeyKeys.NameOf(vk) is null) return;      // 目录外的键不参与录制

        if (!IsRecording)
        {
            Reset();
            IsRecording = true;                         // 第一个按键落下：录制开始
        }

        if (_held.Contains(vk)) return;                 // 长按产生的重复按下，忽略
        _held.Add(vk);

        if (HotkeyKeys.IsModifier(vk))
        {
            // 普通键还没按下：先不进组合，等普通键按下时统一快照当时按住的修饰键。
            // 普通键已经按住（先按字母后补修饰键）：这时补进组合。
            if (_main != 0 && _held.Contains(_main) && !_mods.Contains(vk)) _mods.Add(vk);
        }
        else
        {
            _main = vk;                                 // 新的普通键顶掉上一个
            _mods.Clear();
            foreach (ushort held in _held)
            {
                if (HotkeyKeys.IsModifier(held)) _mods.Add(held);
            }
        }

        SortModifiers();
        RefreshLive();
    }

    /// <summary>记录一次按键抬起；返回 true 表示这一下让键盘彻底空了出来、录制到此结束。</summary>
    public bool KeyUp(ushort vk)                                                 // 记录按键抬起 //
    {
        vk = HotkeyKeys.Normalize(vk);
        if (vk == 0 || !IsRecording) return false;

        _held.Remove(vk);
        if (_held.Count > 0)
        {
            RefreshLive();
            return false;
        }

        // 键盘上不再有任何键被按住 —— 录制窗口到此为止。
        IsRecording = false;
        Result = Compose();
        IsInvalid = Result.Length == 0;
        LiveText = Result;
        return true;
    }

    /// <summary>刷新录制中的实时文本。
    ///
    /// 实时文本取「已纳入组合的修饰键 ∪ 此刻仍按住的其他修饰键」：普通键还没落下时
    /// <see cref="_mods"/> 是空的，只看它就会在只按住 Ctrl 时什么都不显示。
    /// 普通键还没落下时补省略号，提示组合还没成形。</summary>
    private void RefreshLive()                                                   // 刷新实时文本 //
    {
        var mods = new List<ushort>(_mods);
        foreach (ushort vk in _held)
        {
            if (HotkeyKeys.IsModifier(vk) && !mods.Contains(vk)) mods.Add(vk);
        }
        mods.Sort((a, b) => HotkeyKeys.Rank(a).CompareTo(HotkeyKeys.Rank(b)));

        var parts = new List<string>(mods.Count + 1);
        foreach (ushort vk in mods)
        {
            if (HotkeyKeys.NameOf(vk) is { } name) parts.Add(name);
        }
        if (_main != 0 && HotkeyKeys.NameOf(_main) is { } mainName) parts.Add(mainName);

        LiveText = string.Join("+", parts);
        if (LiveText.Length > 0 && _main == 0) LiveText += "+…";
    }

    /// <summary>把修饰键按规范顺序排列。</summary>
    private void SortModifiers() => _mods.Sort((a, b) => HotkeyKeys.Rank(a).CompareTo(HotkeyKeys.Rank(b)));   // 修饰键规范排序 //

    /// <summary>拼出组合文本：修饰键在前、普通键在后。</summary>
    private string Compose()                                                     // 拼出组合文本 //
    {
        var parts = new List<string>(_mods.Count + 1);
        foreach (ushort vk in _mods)
        {
            if (HotkeyKeys.NameOf(vk) is { } name) parts.Add(name);
        }
        if (_main != 0 && HotkeyKeys.NameOf(_main) is { } mainName) parts.Add(mainName);
        return string.Join("+", parts);
    }
}
