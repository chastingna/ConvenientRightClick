using System.Drawing;
using System.Windows.Forms;
using ConvenientRightClick.Core;

// WPF 与 WinForms 同名类型较多，这里只用 WinForms 的托盘与菜单，其余一律走 WPF。
using ContextMenuStrip = System.Windows.Forms.ContextMenuStrip;
using ToolStripMenuItem = System.Windows.Forms.ToolStripMenuItem;
using ToolStripSeparator = System.Windows.Forms.ToolStripSeparator;

namespace ConvenientRightClick.Runtime;

/// <summary>托盘图标与右键菜单：暂停开关、打开设置、重载配置、退出。</summary>
internal sealed class TrayIcon : IDisposable
{
    private readonly NotifyIcon _icon;
    private readonly ToolStripMenuItem _pauseItem;
    private Icon? _ownedIcon;

    /// <summary>用户请求切换暂停状态。</summary>
    public event Action? TogglePauseRequested;

    /// <summary>用户请求打开设置界面。</summary>
    public event Action? OpenSettingsRequested;

    /// <summary>用户请求重载配置。</summary>
    public event Action? ReloadRequested;

    /// <summary>用户请求退出程序。</summary>
    public event Action? ExitRequested;

    /// <summary>构造托盘图标并生成菜单。</summary>
    public TrayIcon()                                                           // 构造托盘图标与菜单 //
    {
        _ownedIcon = CreateIcon();
        _pauseItem = new ToolStripMenuItem("暂停轮盘", null, (_, _) => TogglePauseRequested?.Invoke());

        var menu = new ContextMenuStrip();
        menu.Items.Add(_pauseItem);
        menu.Items.Add(new ToolStripMenuItem("打开设置", null, (_, _) => OpenSettingsRequested?.Invoke()));
        menu.Items.Add(new ToolStripMenuItem("重载配置", null, (_, _) => ReloadRequested?.Invoke()));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem("退出", null, (_, _) => ExitRequested?.Invoke()));

        _icon = new NotifyIcon
        {
            Icon = _ownedIcon,
            Text = "右键轮盘",
            Visible = true,
            ContextMenuStrip = menu,
        };
        _icon.DoubleClick += (_, _) => OpenSettingsRequested?.Invoke();
    }

    /// <summary>更新图标提示文本与暂停菜单项状态。</summary>
    public void Update(bool paused, string materialNote)                        // 更新托盘显示状态 //
    {
        _pauseItem.Text = paused ? "恢复轮盘" : "暂停轮盘";
        string text = paused ? "右键轮盘（已暂停）" : "右键轮盘（接管中）";
        // 托盘提示最长 63 字符，超出会被系统截断甚至抛出异常。
        if (text.Length > 60) text = text[..60];
        _icon.Text = text;
        _icon.Visible = true;
        _lastMaterial = materialNote;
    }

    private string _lastMaterial = string.Empty;

    /// <summary>最近一次设置的系统状态说明，供气泡提示使用。</summary>
    public string LastMaterial => _lastMaterial;

    /// <summary>弹出一次气泡提示，说明当前生效的材质层级。</summary>
    public void ShowBalloon(string title, string message)                       // 弹出气泡提示 //
    {
        try
        {
            _icon.BalloonTipTitle = title;
            _icon.BalloonTipText = message;
            _icon.ShowBalloonTip(3000);
        }
        catch (Exception)
        {
        }
    }

    /// <summary>用代码绘制一个轮盘形状的图标，免去外部资源文件。</summary>
    private static Icon CreateIcon()                                            // 生成轮盘形状图标 //
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            using var sector = new SolidBrush(Color.FromArgb(230, 56, 132, 255));
            using var hub = new SolidBrush(Color.FromArgb(235, 240, 244, 250));
            for (int i = 0; i < 6; i++)
            {
                float start = i * 60f + 4f;
                g.FillPie(sector, 2, 2, 28, 28, start, 52f);
            }
            g.FillEllipse(hub, 11, 11, 10, 10);
            using var ring = new Pen(Color.FromArgb(200, 24, 28, 38), 1.6f);
            g.DrawEllipse(ring, 2, 2, 28, 28);
        }

        IntPtr handle = bmp.GetHicon();
        // 复制一份托管图标后立即销毁原生句柄，避免句柄泄漏。
        using var temp = Icon.FromHandle(handle);
        var cloned = (Icon)temp.Clone();
        NativeIcon.DestroyIcon(handle);
        return cloned;
    }

    /// <summary>释放托盘资源，图标句柄一并回收。</summary>
    public void Dispose()                                                       // 释放托盘资源 //
    {
        try
        {
            _icon.Visible = false;
            _icon.Dispose();
            _ownedIcon?.Dispose();
            _ownedIcon = null;
        }
        catch (Exception)
        {
        }
    }
}

/// <summary>销毁原生图标句柄的小工具，避免引入额外的互操作依赖。</summary>
internal static class NativeIcon
{
    /// <summary>销毁图标句柄，释放非托管资源。</summary>
    [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
    internal static extern bool DestroyIcon(IntPtr hIcon);
}
