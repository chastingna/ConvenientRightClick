using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;
using ConvenientRightClick.Core;

namespace ConvenientRightClick.Settings;

/// <summary>背景截取窗口：选好图后立刻打开，调整取景并出图。
///
/// 只做「取景」这一件事：轮廓由调用方给出（功能区是圆角扇形、整盘是圆/圆弧），
/// 本窗口不认识轮盘配置，因此以后新增背景目标不需要改这里。</summary>
public partial class BackgroundCropWindow : Window
{
    /// <summary>确认后的截取结果；取消时为 null。</summary>
    public BitmapSource? Result { get; private set; }

    /// <summary>构造截取窗口。</summary>
    /// <param name="sourcePath">用户选的原始图片路径。</param>
    /// <param name="outline">目标轮廓（坐标原点 = 外接矩形左上角）。</param>
    /// <param name="title">窗口标题里显示的槽位名。</param>
    public BackgroundCropWindow(string sourcePath, BackgroundOutline outline, string title)   // 构造截取窗口 //
    {
        InitializeComponent();

        Title = $"截取背景 · {title}";
        HintText.Text = $"{title}：拖动图片调整位置，滚轮缩放（向前放大 / 向后缩小），" +
                        "下方滑块调整转角与缩放。灰暗区域不会被截取。";

        var image = LoadImage(sourcePath);
        if (image == null)
        {
            MessageBox.Show(this, "无法读取这张图片。", "截取背景", MessageBoxButton.OK, MessageBoxImage.Warning);
            Close();
            return;
        }

        Canvas.Source = image;
        Canvas.Outline = outline.Shape;
        Canvas.OutlineBounds = outline.Bounds;

        // 滑块范围取自画布上的常量，避免两边各写一份数字而慢慢对不上。
        ScaleSlider.Minimum = CropCanvas.MinScale;
        ScaleSlider.Maximum = CropCanvas.MaxScale;

        // 画布自己会改状态（拖动、滚轮缩放、重置），滑块只是它的显示 ——
        // 状态只有一份，就不会出现"滚轮缩放了、滑块还停在旧值"这种两套真相。
        Canvas.Changed += SyncFromCanvas;

        Canvas.ResetFit();
        UpdateLabels();

        Loaded += (_, _) => Canvas.InvalidateVisual();
    }

    /// <summary>把画布的状态同步到两个滑块上。</summary>
    private void SyncFromCanvas()                                               // 画布状态同步到滑块 //
    {
        if (AngleSlider.Value != Canvas.Angle) AngleSlider.Value = Canvas.Angle;
        if (Math.Abs(ScaleSlider.Value - Canvas.Scale) > 1e-6) ScaleSlider.Value = Canvas.Scale;
        UpdateLabels();
    }

    /// <summary>读取图片，失败返回 null。立刻读进内存，不锁定源文件。</summary>
    private static BitmapSource? LoadImage(string path)                         // 读取图片 //
    {
        try
        {
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.UriSource = new Uri(Path.GetFullPath(path), UriKind.Absolute);
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>刷新两个滑块旁边的数值。</summary>
    private void UpdateLabels()
    {
        AngleText.Text = AngleSlider.Value.ToString("0") + "°";
        ScaleText.Text = ScaleSlider.Value.ToString("0.00") + "×";
    }

    /// <summary>转角滑块变化。</summary>
    private void OnAngleChanged(object sender, RoutedPropertyChangedEventArgs<double> e)   // 转角变化 //
    {
        if (Canvas == null) return;
        Canvas.Angle = e.NewValue;
        Canvas.InvalidateVisual();
        UpdateLabels();
    }

    /// <summary>缩放滑块变化。</summary>
    private void OnScaleChanged(object sender, RoutedPropertyChangedEventArgs<double> e)   // 缩放变化 //
    {
        if (Canvas == null) return;
        Canvas.Scale = e.NewValue;
        Canvas.InvalidateVisual();
        UpdateLabels();
    }

    /// <summary>重置取景。</summary>
    private void OnResetClick(object sender, RoutedEventArgs e)                 // 重置取景 //
    {
        Canvas.ResetFit();
        AngleSlider.Value = 0;
        ScaleSlider.Value = 1;
        UpdateLabels();
    }

    /// <summary>取消。</summary>
    private void OnCancelClick(object sender, RoutedEventArgs e)                // 取消截取 //
    {
        Result = null;
        DialogResult = false;
        Close();
    }

    /// <summary>确认出图。</summary>
    private void OnConfirmClick(object sender, RoutedEventArgs e)               // 确认截取 //
    {
        var cropped = Canvas.RenderCrop();
        if (cropped == null)
        {
            MessageBox.Show(this, "截取失败，请重试。", "截取背景", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        Result = cropped;
        DialogResult = true;
        Close();
    }
}
