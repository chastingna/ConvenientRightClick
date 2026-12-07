using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ConvenientRightClick.Contracts;
using ConvenientRightClick.Core;


namespace ConvenientRightClick.Settings;

/// <summary>主界面视图模型 —— **选中扇区**的动作参数编辑。
///
/// 覆盖面：新建文件的后缀、运行文件 / 打开文件夹 / 启动程序的目标路径、
/// 启动程序的命令行参数、快捷键。
/// 参数直接落在 <see cref="ActionConfig"/> 上，改完立刻重算卡片标题与扇区文案。</summary>
public sealed partial class MainViewModel : ObservableObject
{
    // ── 当前扇区动作的参数编辑 ────────────────────────────────────────────────

    /// <summary>选中卡片对应的动作配置；没有选中时为 null。</summary>
    private ActionConfig? SelectedActionConfig                                  // 选中卡片的动作 //
        => _selectedCardIndex >= 0 && _selectedCardIndex < _config.Segments.Count
            ? _config.Segments[_selectedCardIndex].Action
            : null;

    /// <summary>选中动作的类型。</summary>
    public ActionKind SelectedActionKind => SelectedActionConfig?.Kind ?? ActionKind.None;   // 选中动作类型 //

    /// <summary>参数区标题，带上扇区序号，让人一眼知道在改哪一格。</summary>
    public string SelectedActionHeader => _selectedCardIndex >= 0                       // 参数区标题 //
        ? $"扇区 {_selectedCardIndex + 1} 的参数"
        : string.Empty;

    /// <summary>选中动作是否有可编辑参数（决定整个参数区是否出现）。</summary>
    public bool HasActionParameters => SelectedActionKind                              // 是否有可编辑参数 //
        is ActionKind.NewFile or ActionKind.RunFile or ActionKind.OpenPath
        or ActionKind.Launch or ActionKind.Hotkey;

    /// <summary>选中的是否是「新建文件」。</summary>
    public bool IsNewFileSelected => SelectedActionKind == ActionKind.NewFile;          // 是否是新建文件 //

    /// <summary>是否需要填目标路径：运行文件 / 打开文件夹 / 启动程序。</summary>
    public bool ShowTargetEditor => SelectedActionKind                                  // 是否显示路径框 //
        is ActionKind.RunFile or ActionKind.OpenPath or ActionKind.Launch;

    /// <summary>是否需要填命令行参数（只有启动程序有）。</summary>
    public bool ShowArgumentsEditor => SelectedActionKind == ActionKind.Launch;         // 是否显示参数框 //

    /// <summary>是否需要填快捷键（只有快捷键动作有）。</summary>
    public bool ShowHotkeyEditor => SelectedActionKind == ActionKind.Hotkey;            // 是否显示快捷键框 //

    /// <summary>「浏览…」选的是文件夹（打开文件夹）。</summary>
    public bool PathPickerIsFolder => SelectedActionKind == ActionKind.OpenPath;        // 浏览的是文件夹 //

    /// <summary>「浏览…」选的是可执行程序（启动程序）。</summary>
    public bool PathPickerIsExecutable => SelectedActionKind == ActionKind.Launch;      // 浏览的是程序 //

    /// <summary>后缀输入框的内容，原样保存用户输入。</summary>
    public string SelectedSuffix
    {
        get => SelectedActionConfig?.Suffix ?? string.Empty;
        set
        {
            var action = SelectedActionConfig;
            if (action == null || action.Suffix == value) return;
            action.Suffix = value ?? string.Empty;
            CommitActionEdit();
        }
    }

    /// <summary>目标路径输入框的内容。</summary>
    public string SelectedTarget
    {
        get => SelectedActionConfig?.Target ?? string.Empty;
        set
        {
            var action = SelectedActionConfig;
            if (action == null || action.Target == value) return;
            action.Target = value ?? string.Empty;
            CommitActionEdit();
        }
    }

    /// <summary>命令行参数输入框的内容（启动程序用）。</summary>
    public string SelectedArguments
    {
        get => SelectedActionConfig?.Arguments ?? string.Empty;
        set
        {
            var action = SelectedActionConfig;
            if (action == null || action.Arguments == value) return;
            action.Arguments = value ?? string.Empty;
            CommitActionEdit();
        }
    }

    /// <summary>快捷键输入框的内容，形如 Ctrl+Shift+Esc。</summary>
    public string SelectedHotkey
    {
        get => SelectedActionConfig?.Hotkey ?? string.Empty;
        set
        {
            var action = SelectedActionConfig;
            if (action == null || action.Hotkey == value) return;
            action.Hotkey = value ?? string.Empty;
            CommitActionEdit();
        }
    }

    // ── 快捷键录制 ────────────────────────────────────────────────────────────
    // 录制窗口：按下第一个按键开始，键盘上不再有按键按住时结束（见 HotkeyCapture）。

    /// <summary>快捷键录制状态机，界面把按键事件转发进来。</summary>
    private readonly HotkeyCapture _hotkey = new();                             // 快捷键录制器 //

    /// <summary>录制器实例。</summary>
    public HotkeyCapture Hotkey => _hotkey;                                     // 取录制器 //

    /// <summary>是否正在录制快捷键，用于给录制框加高亮边框。</summary>
    public bool IsHotkeyRecording => _hotkey.IsRecording;                       // 是否正在录制 //

    /// <summary>录制框里显示的文字：录制中显示实时组合，否则显示已保存的快捷键。</summary>
    public string HotkeyDisplay                                                 // 录制框文字 //
    {
        get
        {
            if (_hotkey.IsRecording)
            {
                return _hotkey.LiveText.Length > 0 ? _hotkey.LiveText : "按下按键…";
            }
            return string.IsNullOrWhiteSpace(SelectedHotkey) ? "点击后按下按键" : SelectedHotkey;
        }
    }

    /// <summary>录制框下方的状态提示；没有要说的就返回空串，界面不显示这一行。</summary>
    public string HotkeyHint                                                    // 录制提示文字 //
    {
        get
        {
            if (_hotkey.IsInvalid) return "只有修饰键，需要再按一个普通键";
            return _hotkey.IsRecording ? "松开全部按键即完成" : string.Empty;
        }
    }

    /// <summary>录制框拿到键盘焦点：清掉上一轮状态，等第一个按键落下。</summary>
    public void HotkeyBegin()                                                   // 进入待录制状态 //
    {
        if (!_hotkey.IsRecording) _hotkey.Reset();      // 已写入配置的值不受影响
        RefreshHotkeyState();
    }

    /// <summary>转发按键按下。</summary>
    public void HotkeyKeyDown(ushort vk)                                        // 转发按键按下 //
    {
        _hotkey.KeyDown(vk);
        RefreshHotkeyState();
    }

    /// <summary>转发按键抬起；返回 true 表示这一下结束录制并已写入配置（界面该让出键盘焦点）。</summary>
    public bool HotkeyKeyUp(ushort vk)                                          // 转发按键抬起 //
    {
        bool finished = _hotkey.KeyUp(vk);
        if (finished && _hotkey.HasResult) SelectedHotkey = _hotkey.Result;
        RefreshHotkeyState();
        return finished && _hotkey.HasResult;
    }

    /// <summary>放弃录制（焦点离开、窗口失活时调用）。</summary>
    public void HotkeyCancel()                                                  // 放弃本次录制 //
    {
        _hotkey.Cancel();
        RefreshHotkeyState();
    }

    /// <summary>清空该扇区的快捷键。</summary>
    public void ClearHotkey()                                                   // 清空快捷键 //
    {
        _hotkey.Cancel();
        SelectedHotkey = string.Empty;
        RefreshHotkeyState();
    }

    /// <summary>通知录制框相关的属性刷新。</summary>
    private void RefreshHotkeyState()                                           // 刷新录制框状态 //
    {
        Raise(nameof(IsHotkeyRecording));
        Raise(nameof(HotkeyDisplay));
        Raise(nameof(HotkeyHint));
    }

    /// <summary>参数区的一行预览：实际会做什么、扇区上会显示什么。</summary>
    public string SelectedActionPreview                                         // 参数效果预览 //
    {
        get
        {
            var action = SelectedActionConfig;
            if (action == null) return string.Empty;

            string sector = "扇区文案：" + (action.ResolveTitle() is { Length: > 0 } t ? t : "（无）");
            return action.Kind switch
            {
                ActionKind.NewFile => $"将新建：{NewFileNaming.CandidateName(action.Suffix, 0)}　·　{sector}",
                ActionKind.RunFile => string.IsNullOrWhiteSpace(action.Target)
                    ? "尚未选择要运行的文件"
                    : $"将运行：{action.Target}　·　{sector}",
                ActionKind.OpenPath => string.IsNullOrWhiteSpace(action.Target)
                    ? "尚未选择文件夹"
                    : $"将打开：{action.Target}　·　{sector}",
                ActionKind.Launch => string.IsNullOrWhiteSpace(action.Target)
                    ? "尚未选择要启动的程序"
                    : $"将启动：{action.Target}" +
                      (string.IsNullOrWhiteSpace(action.Arguments) ? string.Empty : " " + action.Arguments)
                      + $"　·　{sector}",
                ActionKind.Hotkey => string.IsNullOrWhiteSpace(action.Hotkey)
                    ? "尚未填写快捷键"
                    : $"将发送：{action.Hotkey}　·　{sector}",
                _ => sector,
            };
        }
    }

    /// <summary>参数改完后同步卡片显示、通知界面并标记已修改。</summary>
    private void CommitActionEdit()                                             // 提交动作参数修改 //
    {
        int i = _selectedCardIndex;
        if (i >= 0 && i < _config.Segments.Count)
        {
            // 重新赋一次同一个对象：ActionCard 会借此重算 Title / Summary 并通知界面。
            Segments[i].Action = _config.Segments[i].Action;
        }
        RefreshActionParameterState();
        MarkDirty();
        RedrawRequested?.Invoke();      // 扇区文案可能变了，预览要跟着重画
    }

    /// <summary>通知参数区相关的属性刷新（切换扇区或改完参数后调用）。</summary>
    public void RefreshActionParameterState()                                   // 刷新参数区 //
    {
        Raise(nameof(SelectedActionKind));
        Raise(nameof(SelectedActionHeader));
        Raise(nameof(HasActionParameters));
        Raise(nameof(IsNewFileSelected));
        Raise(nameof(ShowTargetEditor));
        Raise(nameof(ShowArgumentsEditor));
        Raise(nameof(ShowHotkeyEditor));
        Raise(nameof(PathPickerIsFolder));
        Raise(nameof(PathPickerIsExecutable));
        Raise(nameof(SelectedSuffix));
        Raise(nameof(SelectedTarget));
        Raise(nameof(SelectedArguments));
        Raise(nameof(SelectedHotkey));
        Raise(nameof(IsHotkeyRecording));
        Raise(nameof(HotkeyDisplay));
        Raise(nameof(HotkeyHint));
        Raise(nameof(SelectedActionPreview));
        // 选中项变了可能换成/换走二级目录，二级面板与预览的展开态都要跟着走。
        RefreshSubMenuState();
    }
}
