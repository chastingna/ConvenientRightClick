using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ConvenientRightClick.Core;

namespace ConvenientRightClick.Settings;

/// <summary>设置主窗口：负责视图模型接线、预览交互与拖拽绑定。</summary>
public partial class MainWindow : Window
{
    private const string PresetDragFormat = "ConvenientRightClick.Preset";
    private const string SegmentDragFormat = "ConvenientRightClick.Segment";

    private readonly MainViewModel _vm = new();
    private readonly DispatcherTimer _statusTimer;
    private Border[] _panels = Array.Empty<Border>();
    private Point _dragStart;
    private bool _dragArmed;
    private int _dragSegmentIndex = -1;
    private PresetCard? _dragPreset;

    /// <summary>构造主窗口并完成全部事件接线。</summary>
    public MainWindow()                                                         // 构造设置主窗口 //
    {
        InitializeComponent();
        DataContext = _vm;
        _panels = new[] { LeftPanel, PreviewPanel, BottomPanel };
        FitToWorkArea();

        // 配置内容整体替换时需要重新绑定预览。
        _vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainViewModel.Config))
            {
                Preview.Config = _vm.Config;
                Preview.Visual = _vm.Visual;
            }
            else if (e.PropertyName == nameof(MainViewModel.SettingsBackgroundImage))
            {
                ApplySettingsBackground();
            }
        };

        Preview.SegmentHovered += OnPreviewHovered;
        Preview.SegmentClicked += OnPreviewClicked;
        Preview.SegmentRightClicked += OnPreviewRightClicked;
        Preview.AllowDrop = true;
        Preview.DragOver += OnPreviewDragOver;
        Preview.Drop += OnPreviewDrop;

        // 视图模型请求重绘时刷新预览。
        // 这个事件以前**只有 Invoke、没有订阅** —— 于是改了参数（或把预设拖到扇区上）
        // 之后预览一直停在旧内容上，只有切换功能区/改窗口大小触发重新布局才更新。
        _vm.RedrawRequested += Preview.InvalidateVisual;

        // 每 3 秒刷新一次运行时连接状态，避免频繁占用管道。
        _statusTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(3),
        };
        _statusTimer.Tick += (_, _) => _vm.RefreshRuntimeStatus();
        Loaded += (_, _) =>
        {
            _vm.RefreshRuntimeStatus();
            _statusTimer.Start();
            ApplySettingsBackground();
            TryInitializeDataDirectory();
        };
        Closed += (_, _) => _statusTimer.Stop();
        // 窗口失活（Alt+Tab 走了、Win 键按下弹了开始菜单）时收不到按键抬起，
        // 录制会一直卡在「还有键按住」，这里直接放弃这次录制。
        Deactivated += (_, _) => _vm.HotkeyCancel();

        InputBindings.Add(new KeyBinding(new RelayCommand(_ => SaveWithConfirm()), Key.S, ModifierKeys.Control));
    }

    /// <summary>把窗口尺寸收敛到当前屏幕工作区内，避免高 DPI 下底部面板被挤出屏幕。</summary>
    private void FitToWorkArea()                                                // 收敛窗口尺寸到工作区 //
    {
        var work = SystemParameters.WorkArea;
        // 高 DPI 下逻辑工作区可能明显小于设计尺寸，必须按实际可用空间收缩。
        double targetW = Math.Min(Width, work.Width - 24);
        double targetH = Math.Min(Height, work.Height - 24);

        MinWidth = Math.Min(MinWidth, Math.Max(640, targetW));
        MinHeight = Math.Min(MinHeight, Math.Max(480, targetH));

        Width = Math.Max(MinWidth, targetW);
        Height = Math.Max(MinHeight, targetH);
    }

    /// <summary>左侧选中「轮盘样式」。</summary>
    private void OnStyleSectionChecked(object sender, RoutedEventArgs e)         // 切换到轮盘样式区 //
        => _vm.SelectedSection = 0;

    /// <summary>左侧选中「轮盘功能区」。</summary>
    private void OnSegmentSectionChecked(object sender, RoutedEventArgs e)       // 切换到轮盘功能区 //
        => _vm.SelectedSection = 1;

    /// <summary>左侧选中「背景」。</summary>
    private void OnBackgroundSectionChecked(object sender, RoutedEventArgs e)    // 切换到背景区 //
        => _vm.SelectedSection = 2;

    /// <summary>左侧选中「配置」。</summary>
    private void OnConfigSectionChecked(object sender, RoutedEventArgs e)        // 切换到配置区 //
        => _vm.SelectedSection = 3;

    /// <summary>左侧选中「设置」。</summary>
    private void OnOptionsSectionChecked(object sender, RoutedEventArgs e)       // 切换到设置区 //
        => _vm.SelectedSection = 4;

    // ── 存档区 ────────────────────────────────────────────────────────────────

    /// <summary>从按钮的 Tag 里取出存档行。</summary>
    private static ArchiveRow? RowOf(object sender)                             // 取按钮对应的存档行 //
        => (sender as FrameworkElement)?.Tag as ArchiveRow;

    /// <summary>存档：把当前配置打包进存档区（按钮置灰 2 秒防连点由 VM 负责）。</summary>
    private void OnArchiveClick(object sender, RoutedEventArgs e)                // 存档当前配置 //
    {
        _vm.CreateArchive();
    }

    /// <summary>导入包：只放进存档区，不动当前配置。</summary>
    private void OnImportArchiveClick(object sender, RoutedEventArgs e)         // 导入存档包 //
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "导入存档包",
            Filter = $"轮盘存档包|*{ArchiveStore.PackageExtension}|所有文件|*.*",
            CheckFileExists = true,
        };
        if (dialog.ShowDialog() != true) return;

        var item = ArchiveStore.Import(dialog.FileName);
        if (item == null)
        {
            MessageBox.Show(this, "导入失败：文件不是有效的存档包。", "导入存档",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        _vm.RefreshArchives();
        _vm.SetStatus($"已导入存档：{item.Name}");
    }

    /// <summary>导出：把这条存档另存到用户指定位置。</summary>
    private void OnExportArchiveClick(object sender, RoutedEventArgs e)         // 导出存档 //
    {
        if (RowOf(sender) is not { } row) return;
        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            Title = "导出存档包",
            FileName = row.Name + ArchiveStore.PackageExtension,
            Filter = $"轮盘存档包|*{ArchiveStore.PackageExtension}|所有文件|*.*",
        };
        if (dialog.ShowDialog() != true) return;

        if (ArchiveStore.Export(row.Id, dialog.FileName))
            _vm.SetStatus($"已导出：{System.IO.Path.GetFileName(dialog.FileName)}");
        else
            MessageBox.Show(this, "导出失败：包文件不存在或无法写入。", "导出存档",
                MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    /// <summary>载入：用存档包里的配置与背景图覆盖当前设置（覆盖前会整份备份）。</summary>
    private void OnLoadArchiveClick(object sender, RoutedEventArgs e)           // 载入存档 //
    {
        if (RowOf(sender) is not { } row) return;

        if (!_vm.SuppressArchiveLoadWarning)
        {
            var confirm = new ConfirmActionWindow(
                "载入存档",
                $"载入「{row.Name}」会用这个包里的配置与背景图覆盖当前设置。\n" +
                "当前那套会在覆盖前整份备份到 _backup 目录，但界面上的未保存改动会丢失。\n\n" +
                "确定继续吗？",
                "覆盖并载入") { Owner = this };
            if (confirm.ShowDialog() != true) return;
            if (confirm.DontAskAgain) _vm.SuppressArchiveLoadWarning = true;
        }

        _vm.LoadArchive(row);
    }

    // ── 数据目录 ──────────────────────────────────────────────────────────────
    //
    // 数据文件夹位置由注册表 HKLM\CONVENIENT_RIGHT_CLICK 的 DATA_DIR 决定。
    // 两个进程都读它，所以「写入注册表成功」是切换目录的前提 ——
    // 写不进去就不能切，否则设置程序用新目录、运行时还用旧目录。

    /// <summary>首次运行：注册表里还没有数据目录时问一次，把默认位置固定下来。</summary>
    private void TryInitializeDataDirectory()                                   // 首次运行默认初始化 //
    {
        if (DataLocation.MigrationNote != null) _vm.SetStatus(DataLocation.MigrationNote);
        // 注册表里已经有值就不再问。
        if (DataLocation.IsPinnedToRegistry || _vm.SuppressDataDirInitWarning) return;

        var confirm = new ConfirmActionWindow(
            "首次运行",
            "注册表里还没有数据目录，当前按新用户使用默认位置：\n" +
            $"{DataLocation.Directory}\n\n" +
            $"是否把它写入 {DataLocation.RegistryKeyPath} 固定下来？\n" +
            "写入需要管理员权限，会弹一次授权窗口。\n\n" +
            "取消也能照常使用默认位置，之后可在「设置」里再写入。",
            "写入注册表") { Owner = this };
        if (confirm.ShowDialog() != true)
        {
            if (confirm.DontAskAgain) _vm.SuppressDataDirInitWarning = true;
            return;
        }

        if (DataLocation.TryWriteRegistryDirectory(DataLocation.Directory, out string error))
        {
            _vm.RefreshDataDirectory();
            _vm.SetStatus("数据目录已写入注册表");
        }
        else
        {
            _vm.SetStatus("未写入注册表：" + error);
        }
    }

    /// <summary>更改数据目录：注册表改动与数据迁移捆绑完成（详见 DataLocation.TryChangeDirectory）。</summary>
    private void OnChangeDataDirectoryClick(object sender, RoutedEventArgs e)   // 更改数据目录 //
    {
        string? picked = PickFolder("选择数据目录", DataLocation.Directory);
        if (picked == null) return;

        // 选到当前目录就是「把现在这个位置固定进注册表」：不复制数据。
        bool sameDirectory = string.Equals(picked, DataLocation.Directory, StringComparison.OrdinalIgnoreCase);

        var confirm = new ConfirmActionWindow(
            "数据目录",
            sameDirectory
                ? $"将把当前数据目录写入注册表：\n{picked}\n\n" +
                  "不复制任何数据。写入需要管理员权限，会弹一次授权窗口。\n\n确定继续吗？"
                : $"数据目录将改为：\n{picked}\n\n" +
                  "这一项操作会一次做完两件事：\n" +
                  "① 把当前数据（配置、存档、背景图、备份）迁移到新目录，原位置保留不删；\n" +
                  "② 把新目录写入注册表。\n\n" +
                  "第 ② 步需要管理员权限，会弹一次授权窗口；\n" +
                  "任一步失败都不会改动现有配置。\n\n" +
                  "确定继续吗？",
            sameDirectory ? "写入注册表" : "更改", dontAskVisible: false) { Owner = this };
        if (confirm.ShowDialog() != true) return;

        if (DataLocation.TryChangeDirectory(picked, out string error, out string note))
        {
            _vm.RefreshDataDirectory();
            _vm.SetStatus(note);
        }
        else
        {
            _vm.RefreshDataDirectory();
            MessageBox.Show(this, note.Length > 0 ? $"{error}\n\n{note}" : error, "数据目录",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    /// <summary>在资源管理器里打开当前数据目录。</summary>
    private void OnOpenDataDirectoryClick(object sender, RoutedEventArgs e)     // 打开数据目录 //
    {
        try
        {
            System.IO.Directory.CreateDirectory(DataLocation.Directory);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(
                "explorer.exe", $"\"{DataLocation.Directory}\"") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "无法打开目录：" + ex.Message, "打开数据目录",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    // ── 把预设拖到某张扇区卡片上 ──────────────────────────────────────────────
    //
    // 预览轮盘也能接（拖到扇区上按落点判定），但卡片列表更精确：
    // 想绑到第 3 格就拖到第 3 格，不用瞄扇形。

    /// <summary>预设/卡片拖到某张卡片上方：设置允许的拖放效果并高亮落点。</summary>
    private void OnSegmentDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(PresetDragFormat) ? DragDropEffects.Copy
                  : e.Data.GetDataPresent(SegmentDragFormat) ? DragDropEffects.Move
                  : DragDropEffects.None;
        // 拖到自己身上没有意义，不亮。
        if (e.Data.GetData(SegmentDragFormat) is int from && CardOf(sender) is { } target && from == target.Index)
        {
            e.Effects = DragDropEffects.None;
        }
        SetDropHighlight(sender, e.Effects != DragDropEffects.None);
        e.Handled = true;
    }

    /// <summary>拖离卡片：取消高亮。</summary>
    private void OnSegmentDragLeave(object sender, DragEventArgs e)             // 拖离卡片取消高亮 //
    {
        SetDropHighlight(sender, false);
    }

    /// <summary>落在卡片上：预设则绑定到该扇区，卡片则与该扇区互换。</summary>
    private void OnSegmentDrop(object sender, DragEventArgs e)                  // 落在卡片上完成绑定 //
    {
        SetDropHighlight(sender, false);
        if (CardOf(sender) is not { } target) return;

        if (e.Data.GetData(PresetDragFormat) is PresetCard preset)
        {
            _vm.ApplyPreset(preset, target.Index);
            e.Handled = true;
            return;
        }
        if (e.Data.GetData(SegmentDragFormat) is int from && from != target.Index)
        {
            _vm.MoveSegment(from, target.Index);
            e.Handled = true;
        }
    }

    /// <summary>取事件源所在卡片。</summary>
    private static ActionCard? CardOf(object sender)                            // 取事件源所在卡片 //
        => (sender as FrameworkElement)?.DataContext as ActionCard;

    /// <summary>设置落点高亮。</summary>
    private static void SetDropHighlight(object sender, bool on)                // 设置落点高亮 //
    {
        if (CardOf(sender) is { } card) card.IsDropTarget = on;
    }

    // ── 二级扇区卡片 ──────────────────────────────────────────────────────────
    // 与「扇区绑定」一套规则：预设拖上去即绑定，卡片之间拖动互换，右键清除。

    /// <summary>取事件源所在的二级卡片。</summary>
    private static SubCard? SubCardOf(object sender)                            // 取事件源所在二级卡片 //
        => (sender as FrameworkElement)?.DataContext as SubCard;

    /// <summary>预设拖到二级卡片上方：只接受预设，且不接受「二级扇区」预设。
    ///
    /// 只认预设是因为二级卡片自己不能拖动（没有拖拽启动代码），
    /// 而扇区卡片用的是同一个数据格式 —— 不挡的话，把一级卡片拖到二级卡片上
    /// 会带着**一级的索引**调到 MoveSub 里去，交换到毫不相干的格子。</summary>
    private void OnSubCardDragOver(object sender, DragEventArgs e)              // 二级卡片拖放经过 //
    {
        e.Effects = DragDropEffects.None;
        if (e.Data.GetData(PresetDragFormat) is PresetCard preset)
        {
            // 二级扇区不能再套二级扇区（只有一层）。光标直接显示「不可放」，
            // 同时把原因写到状态栏 —— 只让光标变「禁止」的话，用户不知道为什么不给放。
            if (preset.Action.Kind == ActionKind.SubMenu)
            {
                _vm.SetStatus("二级扇区不能再套二级扇区，只能放到一级扇区上");
            }
            else
            {
                e.Effects = DragDropEffects.Copy;
            }
        }
        if (SubCardOf(sender) is { } card) card.IsDropTarget = e.Effects != DragDropEffects.None;
        e.Handled = true;
    }

    /// <summary>拖离二级卡片：取消高亮。</summary>
    private void OnSubCardDragLeave(object sender, DragEventArgs e)             // 二级卡片拖离 //
    {
        if (SubCardOf(sender) is { } card) card.IsDropTarget = false;
    }

    /// <summary>落在二级卡片上：预设则绑定（二级卡片之间不互换，它们不可拖动）。</summary>
    private void OnSubCardDrop(object sender, DragEventArgs e)                  // 二级卡片落点绑定 //
    {
        if (SubCardOf(sender) is not { } target) return;
        target.IsDropTarget = false;

        if (e.Data.GetData(PresetDragFormat) is not PresetCard preset) return;
        _vm.ApplyPresetToSub(preset, target.Index);
        e.Handled = true;
    }

    /// <summary>右键二级卡片：清除该二级扇区的绑定（背景留在原处，与一级同样只换功能）。</summary>
    private void OnSubCardRightClick(object sender, MouseButtonEventArgs e)      // 二级卡片右键清除 //
    {
        if (SubCardOf(sender) is not { } target) return;
        _vm.ClearSub(target.Index);
        e.Handled = true;
    }

    /// <summary>二级扇区的背景：选图并截取。按钮的 Tag 区分「未选中 / 选中」。</summary>
    private void OnPickSubBackgroundClick(object sender, RoutedEventArgs e)      // 设置二级背景 //
    {
        if (SubCardOf(sender) is not { } card) return;
        bool selected = (sender as FrameworkElement)?.Tag as string == "selected";

        var image = PickAndCropSub(card.Index, selected,
            $"二级 {card.Number} · {(selected ? "选中" : "未选中")}");
        if (image != null) _vm.ApplySubBackground(_vm.SelectedCardIndex, card.Index, selected, image);
    }

    /// <summary>二级扇区的背景：清除。</summary>
    private void OnClearSubBackgroundClick(object sender, RoutedEventArgs e)     // 清除二级背景 //
    {
        if (SubCardOf(sender) is not { } card) return;
        bool selected = (sender as FrameworkElement)?.Tag as string == "selected";
        _vm.ClearSubBackground(_vm.SelectedCardIndex, card.Index, selected);
    }

    // ── 快捷键录制 ────────────────────────────────────────────────────────────
    // 录制窗口由需求定义：按下第一个按键开始，键盘上不再有任何键按住时结束。
    // 状态机在 Core 的 HotkeyCapture 里，这里只做「WPF 按键事件 → 虚拟键码」的搬运。

    /// <summary>点击录制框：把键盘焦点要过来。</summary>
    private void OnHotkeyBoxMouseDown(object sender, MouseButtonEventArgs e)    // 点击录制框取焦点 //
    {
        if (sender is UIElement box) Keyboard.Focus(box);
        e.Handled = true;
    }

    /// <summary>录制框获得键盘焦点：清掉上一轮状态，等第一个按键。</summary>
    private void OnHotkeyBoxGotFocus(object sender, KeyboardFocusChangedEventArgs e)   // 录制框获得焦点 //
        => _vm.HotkeyBegin();

    /// <summary>录制框失去键盘焦点：放弃没录完的组合，免得按键被记到别的控件上。</summary>
    private void OnHotkeyBoxLostFocus(object sender, KeyboardFocusChangedEventArgs e)  // 录制框失去焦点 //
        => _vm.HotkeyCancel();

    /// <summary>录制中按下按键。必须全部吃掉：不然 Alt+F4 会关掉设置窗口、
    /// Tab 会把焦点移走、Ctrl+S 会触发保存。</summary>
    private void OnHotkeyBoxKeyDown(object sender, KeyEventArgs e)              // 录制按键按下 //
    {
        e.Handled = true;
        _vm.HotkeyKeyDown(VkOf(e));
    }

    /// <summary>录制中抬起按键。录完就放掉焦点，之后碰到的按键不会改写刚录下的组合。</summary>
    private void OnHotkeyBoxKeyUp(object sender, KeyEventArgs e)                // 录制按键抬起 //
    {
        e.Handled = true;
        if (_vm.HotkeyKeyUp(VkOf(e))) Keyboard.ClearFocus();
    }

    /// <summary>清除当前扇区的快捷键。</summary>
    private void OnClearHotkeyClick(object sender, RoutedEventArgs e)           // 清除快捷键 //
    {
        Keyboard.ClearFocus();
        _vm.ClearHotkey();
    }

    /// <summary>从按键事件取出虚拟键码。Alt 组合会被 WPF 折成 System 键、输入法按键折成
    /// ImeProcessed，都得还原成真正的那个键，否则 Alt+F4 会被录成「System」。</summary>
    private static ushort VkOf(KeyEventArgs e)                                  // 取按键的虚拟键码 //
    {
        Key key = e.Key switch
        {
            Key.System => e.SystemKey,
            Key.ImeProcessed => e.ImeProcessedKey,
            _ => e.Key,
        };
        return (ushort)KeyInterop.VirtualKeyFromKey(key);
    }

    /// <summary>给当前扇区动作选路径：打开文件夹选目录，运行文件/启动程序选文件。</summary>
    private void OnPickActionPathClick(object sender, RoutedEventArgs e)        // 选择动作路径 //
    {
        if (_vm.PathPickerIsFolder)
        {
            string? picked = PickFolder("选择要打开的文件夹", _vm.SelectedTarget);
            if (picked != null) _vm.SelectedTarget = picked;
            return;
        }

        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = _vm.PathPickerIsExecutable ? "选择要启动的程序" : "选择要运行的文件",
            Filter = _vm.PathPickerIsExecutable
                ? "程序|*.exe;*.bat;*.cmd;*.com;*.lnk|所有文件|*.*"
                : "所有文件|*.*",
            CheckFileExists = true,
        };
        if (!string.IsNullOrWhiteSpace(_vm.SelectedTarget))
        {
            try
            {
                dialog.InitialDirectory = System.IO.Path.GetDirectoryName(_vm.SelectedTarget);
            }
            catch (Exception)
            {
                // 路径不合法就不设初始目录，对话框会用默认位置。
            }
        }
        if (dialog.ShowDialog() == true) _vm.SelectedTarget = dialog.FileName;
    }

    /// <summary>弹出文件夹选择框，取消时返回 null。</summary>
    private string? PickFolder(string title, string initial)                    // 选择文件夹 //
    {
        using var dialog = new System.Windows.Forms.FolderBrowserDialog
        {
            Description = title,
            UseDescriptionForTitle = true,
            ShowNewFolderButton = true,
        };
        if (System.IO.Directory.Exists(initial)) dialog.SelectedPath = initial;
        return dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK ? dialog.SelectedPath : null;
    }

    /// <summary>铅笔：进入改名编辑态。</summary>
    private void OnRenameArchiveClick(object sender, RoutedEventArgs e)         // 进入改名编辑态 //
    {
        if (RowOf(sender) is not { } row) return;
        foreach (var other in _vm.Archives) other.Editing = ReferenceEquals(other, row);
    }

    /// <summary>改名输入框：回车提交。</summary>
    private void OnArchiveNameKeyDown(object sender, KeyEventArgs e)            // 回车提交改名 //
    {
        if (e.Key != Key.Enter) return;
        if ((sender as FrameworkElement)?.DataContext is not ArchiveRow row) return;
        row.Editing = false;
        _vm.RenameArchive(row, row.Name);
        e.Handled = true;
    }

    /// <summary>改名输入框：失焦提交。</summary>
    private void OnArchiveNameLostFocus(object sender, RoutedEventArgs e)       // 失焦提交改名 //
    {
        if ((sender as FrameworkElement)?.DataContext is not ArchiveRow row || !row.Editing) return;
        row.Editing = false;
        _vm.RenameArchive(row, row.Name);
    }

    // ── 排序（P7）────────────────────────────────────────────────────────────
    //
    // 「点三条横线 → 拖动该长条到两条之间 → 松手插入」。
    // 规则：列表恒为「收藏组在前、非收藏组在后」，两组各自内部可排；
    // 拖动跨过组边界时会被夹回本组 —— 非收藏不允许排到收藏之上。

    private ArchiveRow? _dragRow;
    private Point _dragOrigin;
    private bool _dragging;

    /// <summary>按住三条横线：记为待拖动的存档。</summary>
    private void OnArchiveDragHandleDown(object sender, MouseButtonEventArgs e)   // 准备拖动排序 //
    {
        _dragRow = RowOf(sender);
        _dragOrigin = e.GetPosition(this);
        _dragging = false;
    }

    /// <summary>在列表里移动：越过阈值就启动拖放。</summary>
    private void OnArchiveListDragMove(object sender, MouseEventArgs e)         // 启动拖动 //
    {
        if (_dragRow == null || _dragging) return;
        if (e.LeftButton != MouseButtonState.Pressed) { _dragRow = null; return; }

        var delta = e.GetPosition(this) - _dragOrigin;
        if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance
            && Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance) return;

        _dragging = true;
        _dragRow.Dragging = true;
        DragDrop.DoDragDrop(ArchiveList, new DataObject(ArchiveDragFormat, _dragRow), DragDropEffects.Move);
        _dragRow.Dragging = false;
        _dropTarget = null;
        _dragRow = null;
        _dragging = false;
    }

    private const string ArchiveDragFormat = "ConvenientRightClick.ArchiveRow";

    /// <summary>当前插入目标（行号 + 插在它上面还是下面）。</summary>
    private (ArchiveRow Row, bool After)? _dropTarget;

    /// <summary>拖动经过某一行：记下插入位置。</summary>
    private void OnArchiveRowDragOver(object sender, DragEventArgs e)           // 记录插入位置 //
    {
        if (!e.Data.GetDataPresent(ArchiveDragFormat))
        {
            e.Effects = DragDropEffects.None;
            e.Handled = true;
            return;
        }
        if ((sender as FrameworkElement)?.DataContext is not ArchiveRow row) return;

        var pos = e.GetPosition((IInputElement)sender);
        double height = (sender as FrameworkElement)?.ActualHeight ?? 1;
        bool after = pos.Y > height / 2;

        // 不允许跨组：非收藏不能插到收藏上面（收藏也不能插到非收藏下面）。
        var source = e.Data.GetData(ArchiveDragFormat) as ArchiveRow;
        if (source != null && source.Favorite != row.Favorite)
        {
            // 跨组时把落点夹到本组的最上/最下。
            after = source.Favorite;      // 收藏拖到非收藏区 → 只能落到收藏组的末尾
        }

        _dropTarget = (row, after);
        e.Effects = DragDropEffects.Move;
        e.Handled = true;
    }

    /// <summary>松手：按插入位置重排。</summary>
    private void OnArchiveRowDrop(object sender, DragEventArgs e)               // 落点插入 //
    {
        if (!e.Data.GetDataPresent(ArchiveDragFormat)) return;
        var source = e.Data.GetData(ArchiveDragFormat) as ArchiveRow;
        if (source == null || _dropTarget == null) return;

        var (target, after) = _dropTarget.Value;
        _dropTarget = null;

        var favorites = _vm.Archives.Where(a => a.Favorite).ToList();
        var others = _vm.Archives.Where(a => !a.Favorite).ToList();

        var group = source.Favorite ? favorites : others;
        group.Remove(source);
        int index = group.IndexOf(target);
        if (index < 0) index = group.Count;
        else if (after) index++;
        group.Insert(Math.Clamp(index, 0, group.Count), source);

        // 列表恒为「收藏组在前」，所以直接拼起来就是最终顺序。
        var ordered = favorites.Concat(others).Select(a => a.Id).ToList();
        _vm.ReorderArchives(ordered);
        _vm.RefreshArchives();
        _vm.SetStatus($"已调整「{source.Name}」的顺序");
        e.Handled = true;
    }

    /// <summary>垃圾桶：删除（收藏的不可删；确认可被「不再提醒」跳过）。</summary>
    private void OnDeleteArchiveClick(object sender, RoutedEventArgs e)         // 删除存档 //
    {
        if (RowOf(sender) is not { } row) return;
        if (row.Favorite)
        {
            _vm.SetStatus("收藏的存档不能删除，先点五角星取消收藏");
            return;
        }

        if (!_vm.SuppressArchiveDeleteWarning)
        {
            var confirm = new ConfirmActionWindow(
                "删除存档",
                $"确定删除存档「{row.Name}」？\n包文件会一起删除，这一步不可撤销。",
                "删除") { Owner = this };
            if (confirm.ShowDialog() != true) return;
            if (confirm.DontAskAgain) _vm.SuppressArchiveDeleteWarning = true;
        }

        _vm.DeleteArchive(row);
    }

    /// <summary>五角星：切换收藏。</summary>
    private void OnFavoriteArchiveClick(object sender, RoutedEventArgs e)       // 切换收藏 //
    {
        if (RowOf(sender) is not { } row) return;
        _vm.ToggleArchiveFavorite(row);
    }

    // ── 背景 ──────────────────────────────────────────────────────────────────

    /// <summary>打开文件选择框，返回选中的图片路径。</summary>
    private static string? PickImage()                                          // 选择图片文件 //
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "选择背景图片",
            Filter = "图片文件|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.tif;*.tiff;*.webp|所有文件|*.*",
            CheckFileExists = true,
        };
        return dlg.ShowDialog() == true ? dlg.FileName : null;
    }

    /// <summary>走一遍「选图 → 截取」，返回截取结果。</summary>
    private BitmapSource? PickAndCrop(int segmentIndex, bool selected, string title)   // 选图并截取 //
    {
        string? path = PickImage();
        if (path == null) return null;

        var outline = _vm.OutlineFor(segmentIndex, selected);
        if (outline == null)
        {
            MessageBox.Show(this, "当前目标没有可用的轮廓（扇区可能未启用）。", "轮盘说明",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return null;
        }

        var crop = new BackgroundCropWindow(path, outline, title) { Owner = this };
        return crop.ShowDialog() == true ? crop.Result : null;
    }

    /// <summary>走一遍「选图 → 截取」得到二级扇区背景。轮廓与形状都由二级自己的几何给出。</summary>
    private BitmapSource? PickAndCropSub(int subIndex, bool selected, string title)   // 选图并截取二级背景 //
    {
        string? path = PickImage();
        if (path == null) return null;

        var outline = _vm.SubOutlineFor(_vm.SelectedCardIndex, subIndex, selected);
        if (outline == null)
        {
            MessageBox.Show(this, "这个二级扇区当前没有可用的轮廓（父扇区可能未展开）。", "轮盘说明",
                MessageBoxButton.OK, MessageBoxImage.Warning);
            return null;
        }

        var crop = new BackgroundCropWindow(path, outline, title) { Owner = this };
        return crop.ShowDialog() == true ? crop.Result : null;
    }

    /// <summary>整盘背景：选图并截取。</summary>
    private void OnPickWheelBackgroundClick(object sender, RoutedEventArgs e)    // 设置整盘背景 //
    {
        var image = PickAndCrop(-1, false, "轮盘背景");
        if (image != null) _vm.ApplyWheelBackground(image);
    }

    /// <summary>整盘背景：清除。</summary>
    private void OnClearWheelBackgroundClick(object sender, RoutedEventArgs e)   // 清除整盘背景 //
        => _vm.ClearWheelBackground();

    /// <summary>某个功能区背景：选图并截取。</summary>
    private void OnPickSlotBackgroundClick(object sender, RoutedEventArgs e)     // 设置功能区背景 //
    {
        if ((sender as FrameworkElement)?.Tag is not BackgroundSlot slot) return;
        var image = PickAndCrop(slot.SegmentIndex, slot.Selected, slot.Title);
        if (image != null) _vm.ApplySegmentBackground(slot.SegmentIndex, slot.Selected, image);
    }

    /// <summary>某个功能区背景：清除。</summary>
    private void OnClearSlotBackgroundClick(object sender, RoutedEventArgs e)    // 清除功能区背景 //
    {
        if ((sender as FrameworkElement)?.Tag is not BackgroundSlot slot) return;
        _vm.ClearSegmentBackground(slot.SegmentIndex, slot.Selected);
    }

    /// <summary>设置界面背景：选图（不截取，整窗铺满）。</summary>
    private void OnPickSettingsBackgroundClick(object sender, RoutedEventArgs e)   // 设置界面背景 //
    {
        string? path = PickImage();
        if (path == null) return;
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.UriSource = new Uri(path, UriKind.Absolute);
            bmp.EndInit();
            bmp.Freeze();
            _vm.ApplySettingsBackground(bmp);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, "无法读取这张图片：" + ex.Message, "设置界面背景",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    /// <summary>设置界面背景：清除。</summary>
    private void OnClearSettingsBackgroundClick(object sender, RoutedEventArgs e)   // 清除设置界面背景 //
        => _vm.ClearSettingsBackground();

    /// <summary>把设置界面背景应用到本窗口。</summary>
    private void ApplySettingsBackground()                                      // 应用设置界面背景 //
    {
        var image = _vm.SettingsBackgroundImage;
        if (image == null)
        {
            Background = new SolidColorBrush(Color.FromRgb(0x1B, 0x1D, 0x23));
            foreach (var panel in _panels) panel.Background = new SolidColorBrush(Color.FromRgb(0x23, 0x26, 0x2E));
            return;
        }

        var brush = new ImageBrush(image)
        {
            Stretch = Stretch.UniformToFill,
            AlignmentX = AlignmentX.Center,
            AlignmentY = AlignmentY.Center,
        };
        brush.Freeze();
        Background = brush;

        // 三块面板底色改为半透明，否则图片会被面板完全挡住 —— 那样这个功能看起来就是没反应。
        var mask = new SolidColorBrush(Color.FromArgb(0xC7, 0x23, 0x26, 0x2E));
        mask.Freeze();
        foreach (var panel in _panels) panel.Background = mask;
    }

    /// <summary>保存按钮。保存前若会删掉失效的背景图，先弹确认框。</summary>
    private void OnSaveClick(object sender, RoutedEventArgs e) => SaveWithConfirm();   // 保存并应用配置 //

    /// <summary>保存流程：先查有没有会因形状改变而失效的背景，再决定要不要弹确认框。
    ///
    /// 点「取消」= 中止本次保存（什么都不写）；点「确认」才删图并保存。
    /// 勾了「以后不再提醒」就跳过弹窗直接删 —— 在「设置」功能区里可以勾回来。</summary>
    private void SaveWithConfirm()                                              // 带确认的保存 //
    {
        var stale = _vm.FindStaleBackgrounds();
        if (stale.Count > 0 && !_vm.SuppressShapeDeleteWarning)
        {
            var dialog = new ShapeDeleteConfirmWindow(stale) { Owner = this };
            if (dialog.ShowDialog() != true) return;        // 取消 = 中止保存
            if (dialog.DontAskAgain) _vm.SuppressShapeDeleteWarning = true;
        }
        _vm.Save(removeStaleBackgrounds: stale.Count > 0);
    }

    /// <summary>当前打开的说明窗口，null 表示没有。</summary>
    private HelpWindow? _help;

    /// <summary>标题旁的小「i」：打开说明窗口。
    /// 同一时刻只保留一个实例，重复点击把已有窗口前置，避免点出一堆窗口。</summary>
    private void OnHelpClick(object sender, RoutedEventArgs e)                  // 打开说明窗口 //
    {
        if (_help != null)
        {
            if (_help.WindowState == WindowState.Minimized) _help.WindowState = WindowState.Normal;
            _help.Activate();
            return;
        }

        try
        {
            _help = new HelpWindow { Owner = this };
            _help.Closed += (_, _) => _help = null;
            _help.Show();
        }
        catch (Exception ex)
        {
            // 说明窗口打不开不该是「点了没反应」：明确报出来，否则只能靠逐帧排查。
            _help = null;
            MessageBox.Show(this, "无法打开说明窗口：" + ex.Message, "轮盘说明",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    /// <summary>恢复默认按钮，需二次确认。</summary>
    private void OnResetClick(object sender, RoutedEventArgs e)                  // 恢复默认配置 //
    {
        var answer = MessageBox.Show(this, "确定恢复默认配置？当前改动将丢失。", "恢复默认",
            MessageBoxButton.OKCancel, MessageBoxImage.Question);
        if (answer == MessageBoxResult.OK) _vm.ResetToDefault();
    }

    /// <summary>预览扇区悬停时同步选中态，便于调参时观察效果。</summary>
    private void OnPreviewHovered(int index)                                    // 预览悬停同步选中态 //
    {
        if (!_vm.HoverEnabled) return;
        // 正在编辑二级目录时，鼠标划到空白处要保持二级环展开，否则它会忽隐忽现。
        _vm.Visual.SetSelected(_vm.PreviewExpandedParent(index));
    }

    /// <summary>点击预览扇区时把它设为当前编辑目标。</summary>
    private void OnPreviewClicked(int index)                                    // 点击预览扇区选中卡片 //
    {
        if (index >= 0 && index < _vm.Segments.Count) _vm.SelectedCardIndex = index;
    }

    /// <summary>右键点击预览扇区时清除其绑定。</summary>
    private void OnPreviewRightClicked(int index)                               // 右键清除扇区绑定 //
    {
        _vm.ClearSegment(index);
        Preview.DropTargetIndex = -1;
    }

    /// <summary>预设列表按下：记录起点以便启动拖拽。</summary>
    private void OnPresetMouseDown(object sender, MouseButtonEventArgs e)        // 预设列表按下准备拖拽 //
    {
        _dragStart = e.GetPosition(this);
        _dragPreset = (e.OriginalSource as FrameworkElement)?.DataContext as PresetCard;
        _dragArmed = _dragPreset != null;
        _dragSegmentIndex = -1;
    }

    /// <summary>预设列表移动：越过系统阈值后启动拖拽。</summary>
    private void OnPresetMouseMove(object sender, MouseEventArgs e)              // 预设拖拽启动 //
    {
        if (!_dragArmed || _dragPreset == null) return;
        if (e.LeftButton != MouseButtonState.Pressed) { _dragArmed = false; return; }

        var delta = e.GetPosition(this) - _dragStart;
        if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance
            && Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        _dragArmed = false;
        var data = new DataObject(PresetDragFormat, _dragPreset);
        DragDrop.DoDragDrop(PresetList, data, DragDropEffects.Copy);
        Preview.DropTargetIndex = -1;
    }

    /// <summary>预设列表双击：绑定到当前选中的扇区。</summary>
    private void OnPresetDoubleClick(object sender, MouseButtonEventArgs e)      // 双击预设绑定到选中扇区 //
    {
        var preset = (e.OriginalSource as FrameworkElement)?.DataContext as PresetCard;
        if (preset == null) return;
        _vm.ApplyPreset(preset, _vm.SelectedCardIndex);
    }

    /// <summary>扇区卡片按下：记录起点与源索引。</summary>
    private void OnSegmentMouseDown(object sender, MouseButtonEventArgs e)       // 扇区卡片按下准备拖拽 //
    {
        var card = (e.OriginalSource as FrameworkElement)?.DataContext as ActionCard;
        if (card == null) return;

        _dragStart = e.GetPosition(this);
        _dragSegmentIndex = card.Index;
        _dragPreset = null;
        _dragArmed = true;
        _vm.SelectedCardIndex = card.Index;
    }

    /// <summary>扇区卡片移动：越过系统阈值后启动拖拽，用于互换位置。</summary>
    private void OnSegmentMouseMove(object sender, MouseEventArgs e)             // 扇区卡片拖拽启动 //
    {
        if (!_dragArmed || _dragSegmentIndex < 0) return;
        if (e.LeftButton != MouseButtonState.Pressed) { _dragArmed = false; return; }

        var delta = e.GetPosition(this) - _dragStart;
        if (Math.Abs(delta.X) < SystemParameters.MinimumHorizontalDragDistance
            && Math.Abs(delta.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        _dragArmed = false;
        var data = new DataObject(SegmentDragFormat, _dragSegmentIndex);
        DragDrop.DoDragDrop(SegmentList, data, DragDropEffects.Move);
        Preview.DropTargetIndex = -1;
        _dragSegmentIndex = -1;
    }

    /// <summary>右键点击扇区卡片：清除该扇区绑定。</summary>
    private void OnSegmentRightClick(object sender, MouseButtonEventArgs e)      // 右键清除卡片绑定 //
    {
        var card = (e.OriginalSource as FrameworkElement)?.DataContext as ActionCard;
        if (card == null) return;
        _vm.ClearSegment(card.Index);
        e.Handled = true;
    }

    /// <summary>拖拽经过预览：实时计算落点扇区并高亮。</summary>
    private void OnPreviewDragOver(object sender, DragEventArgs e)               // 拖拽经过预览高亮落点 //
    {
        if (!e.Data.GetDataPresent(PresetDragFormat) && !e.Data.GetDataPresent(SegmentDragFormat))
        {
            e.Effects = DragDropEffects.None;
            e.Handled = true;
            return;
        }

        var pos = e.GetPosition(Preview);
        Preview.DropTargetIndex = Preview.HitTestPoint(pos);
        e.Effects = e.Data.GetDataPresent(PresetDragFormat) ? DragDropEffects.Copy : DragDropEffects.Move;
        e.Handled = true;
    }

    /// <summary>拖拽落在预览：完成绑定或互换。</summary>
    private void OnPreviewDrop(object sender, DragEventArgs e)                   // 拖拽落在预览完成绑定 //
    {
        int target = Preview.HitTestPoint(e.GetPosition(Preview));
        Preview.DropTargetIndex = -1;
        if (target < 0) return;

        if (e.Data.GetData(PresetDragFormat) is PresetCard preset)
        {
            _vm.ApplyPreset(preset, target);
        }
        else if (e.Data.GetData(SegmentDragFormat) is int from)
        {
            _vm.MoveSegment(from, target);
        }
        e.Handled = true;
    }
}
