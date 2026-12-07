using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ConvenientRightClick.Contracts;
using ConvenientRightClick.Core;


namespace ConvenientRightClick.Settings;

/// <summary>主界面视图模型 —— 设置项：数据目录、偏好、不再提醒开关、作用域与托盘。</summary>
public sealed partial class MainViewModel : ObservableObject
{
    /// <summary>是否启用预览悬停联动，便于对比选中态。存在 preferences.json 里（本机习惯，不进配置包）。</summary>
    public bool HoverEnabled
    {
        get => _prefs.HoverPreview;
        set
        {
            if (_prefs.HoverPreview == value) return;
            _prefs.HoverPreview = value;
            PreferencesStore.TrySave(_prefs);
            Raise();
            if (!value) _visual.SetSelected(-1);
        }
    }

    /// <summary>「保存并应用会删除背景图」的提醒是否不再弹出。</summary>
    public bool SuppressShapeDeleteWarning
    {
        get => _prefs.SuppressShapeDeleteWarning;
        set
        {
            if (_prefs.SuppressShapeDeleteWarning == value) return;
            _prefs.SuppressShapeDeleteWarning = value;
            PreferencesStore.TrySave(_prefs);
            Raise();
        }
    }

    /// <summary>「删除存档」的确认是否不再弹出。</summary>
    public bool SuppressArchiveDeleteWarning
    {
        get => _prefs.SuppressArchiveDeleteWarning;
        set
        {
            if (_prefs.SuppressArchiveDeleteWarning == value) return;
            _prefs.SuppressArchiveDeleteWarning = value;
            PreferencesStore.TrySave(_prefs);
            Raise();
        }
    }

    /// <summary>「载入存档会覆盖当前配置」的确认是否不再弹出。</summary>
    public bool SuppressArchiveLoadWarning
    {
        get => _prefs.SuppressArchiveLoadWarning;
        set
        {
            if (_prefs.SuppressArchiveLoadWarning == value) return;
            _prefs.SuppressArchiveLoadWarning = value;
            PreferencesStore.TrySave(_prefs);
            Raise();
        }
    }

    /// <summary>更新状态栏文本（外部同程序集调用）。</summary>
    public void SetStatus(string text) => Status(text);                         // 由外部设置状态栏 //

    // ── 数据目录 ──────────────────────────────────────────────────────────────
    //
    // 数据文件夹位置由注册表 HKLM\CONVENIENT_RIGHT_CLICK 的 DATA_DIR 决定，
    // 运行时与设置程序读同一个值，避免两边认了不同目录。

    /// <summary>当前生效的数据目录。</summary>
    public string DataDirectory => DataLocation.Directory;                      // 当前生效的数据目录 //

    /// <summary>数据目录的告警文字：注册表指定的目录当前不可用（已回退到默认位置）时才有内容。
    /// 平时为空，界面上不显示任何来源说明 —— 但**回退绝不能是静默的**，所以这一条保留。</summary>
    public string DataDirectoryProblemText => DataLocation.Problem ?? "";        // 数据目录告警文字 //

    /// <summary>旧数据迁移说明；没有迁移时为空串。</summary>
    public string DataDirectoryMigrationText => DataLocation.MigrationNote ?? ""; // 旧数据迁移说明 //

    /// <summary>「首次运行把数据目录写入注册表」的提醒是否不再弹出。</summary>
    public bool SuppressDataDirInitWarning
    {
        get => _prefs.SuppressDataDirInitWarning;
        set
        {
            if (_prefs.SuppressDataDirInitWarning == value) return;
            _prefs.SuppressDataDirInitWarning = value;
            PreferencesStore.TrySave(_prefs);
            Raise();
        }
    }

    /// <summary>刷新数据目录相关的界面显示（切换目录之后调用）。</summary>
    public void RefreshDataDirectory()                                          // 刷新数据目录显示 //
    {
        Raise(nameof(DataDirectory));
        Raise(nameof(DataDirectoryProblemText));
        Raise(nameof(DataDirectoryMigrationText));
    }

    // ── 开机自启（仅轮盘运行时）──────────────────────────────────────────────

    private bool _autoStartLoaded;
    private bool _autoStartEnabled;

    /// <summary>是否已登记开机自启 —— 只登记轮盘运行时，不登记设置程序。
    ///
    /// **事实来源是注册表**（HKCU\...\Run），不在 config.json 里另存一份：
    /// 存两份迟早会出现"界面说开着、实际没开"。所以这里是读注册表 + 写完再回读界面。</summary>
    public bool AutoStartEnabled                                                // 开机自启开关 //
    {
        get
        {
            if (!_autoStartLoaded)
            {
                _autoStartLoaded = true;
                Core.AutoStart.TryGetEnabled(out string command, out _);
                _autoStartEnabled = command.Length > 0;
            }
            return _autoStartEnabled;
        }
        set
        {
            if (_autoStartLoaded && _autoStartEnabled == value) return;

            if (!Core.AutoStart.TrySet(value, out string error))
            {
                Status("设置开机自启失败：" + error);
                Raise();            // 让界面回到注册表里的真实状态
                return;
            }

            _autoStartLoaded = true;
            _autoStartEnabled = value;
            Raise();
            Status(value ? "已开启开机自启（仅轮盘）" : "已关闭开机自启");
        }
    }

    /// <summary>是否作用于桌面。</summary>
    public bool ScopeDesktop
    {
        get => _config.ScopeDesktop;
        set
        {
            _config.ScopeDesktop = value;
            Raise();
            MarkDirty();
        }
    }

    /// <summary>是否作用于文件资源管理器。</summary>
    public bool ScopeExplorer
    {
        get => _config.ScopeExplorer;
        set
        {
            _config.ScopeExplorer = value;
            Raise();
            MarkDirty();
        }
    }

    /// <summary>是否显示托盘图标。</summary>
    public bool ShowTrayIcon
    {
        get => _config.ShowTrayIcon;
        set
        {
            _config.ShowTrayIcon = value;
            Raise();
            MarkDirty();
        }
    }
}
