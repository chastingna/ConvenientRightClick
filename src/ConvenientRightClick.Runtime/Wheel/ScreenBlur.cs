using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ConvenientRightClick.Core;
using PixelFormat = System.Drawing.Imaging.PixelFormat;

namespace ConvenientRightClick.Runtime;

/// <summary>「毛玻璃」的来源：抓取窗口背后的画面并模糊。
///
/// 为什么自己抓图而不是用系统材质：
/// 本项目的浮层窗口是**分层窗口**（`AllowsTransparency=true`），
/// DWM 的系统背景材质（`DWMWA_SYSTEMBACKDROP_TYPE`）与 `ACCENT_*_BLURBEHIND`
/// 在该架构上都不可能生效 —— 前者调用失败，后者会把整个窗口矩形涂成不透明色
/// （实测确认，且已留下「轮盘外面多出一个方块」的教训）。
/// 自己抓图 + 模糊既不依赖系统版本，也不会污染窗口矩形之外的区域。
///
/// 坐标约定：抓到的图**恰好覆盖整个窗口矩形**，而窗口矩形就是绘制面板，
/// 因此渲染层可以直接把它铺满 `[0,0,PanelRadius*2]`，不需要知道 DPI 与窗口位置。</summary>
internal static class ScreenBlur
{
    /// <summary>先按该倍数缩小再放回，缩小的过程本身就是主要模糊来源。</summary>
    private const int Downscale = 6;

    /// <summary>缩小之后再做的盒式模糊半径（像素），用来抹掉缩放的块状感。</summary>
    private const int BoxRadius = 2;

    /// <summary>盒式模糊的遍数：三遍近似高斯，观感比一遍自然。</summary>
    private const int BoxPasses = 2;

    /// <summary>抓取指定屏幕矩形并模糊，返回可直接铺满画布的图。失败返回 null。</summary>
    public static BackdropPattern? Capture(int left, int top, int size)          // 抓取并模糊背后画面 //
    {
        if (size < 8) return null;
        try
        {
            int small = Math.Max(4, size / Downscale);

            // 抓图必须用 32bppRgb：GDI+ 的 CopyFromScreen 不写 alpha，
            // 若声明成 Argb，拿到手的会是一整片 alpha=0，贴上去什么都看不见。
            using var full = new Bitmap(size, size, PixelFormat.Format32bppRgb);
            using (var g = Graphics.FromImage(full))
            {
                g.CopyFromScreen(left, top, 0, 0, new Size(size, size), CopyPixelOperation.SourceCopy);
            }

            using var reduced = new Bitmap(small, small, PixelFormat.Format32bppRgb);
            using (var g = Graphics.FromImage(reduced))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBilinear;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.CompositingMode = CompositingMode.SourceCopy;
                g.DrawImage(full, new Rectangle(0, 0, small, small));
            }

            var bytes = ReadBgra(reduced);
            for (int i = 0; i < BoxPasses; i++) BoxBlur(bytes, small, BoxRadius);

            var source = BitmapSource.Create(small, small, 96, 96, PixelFormats.Bgra32, null,
                bytes, small * 4);
            source.Freeze();

            // 代表色取模糊图的平均色：取样真的不可用时（预览）用它，
            // 渲染结果才能与运行时保持一致。
            var average = Average(bytes);
            return new BackdropPattern { Image = source, FallbackColor = average };
        }
        catch (Exception ex)
        {
            DebugLog.Write($"背景抓图失败：{ex.GetType().Name} {ex.Message}");
            return null;
        }
    }

    /// <summary>把位图读成 BGRA 字节数组，并把 alpha 强制为 255。</summary>
    private static byte[] ReadBgra(Bitmap bmp)                                   // 读出 BGRA 字节 //
    {
        int w = bmp.Width, h = bmp.Height;
        var bytes = new byte[w * h * 4];
        var data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.ReadOnly,
            PixelFormat.Format32bppRgb);
        try
        {
            for (int y = 0; y < h; y++)
            {
                Marshal.Copy(data.Scan0 + y * data.Stride, bytes, y * w * 4, w * 4);
            }
        }
        finally
        {
            bmp.UnlockBits(data);
        }
        // 抓来的图一律视为不透明。
        for (int i = 3; i < bytes.Length; i += 4) bytes[i] = 255;
        return bytes;
    }

    /// <summary>对 BGRA 缓冲做一次可分离盒式模糊（水平 + 垂直）。</summary>
    private static void BoxBlur(byte[] pixels, int size, int radius)             // 可分离盒式模糊 //
    {
        if (radius <= 0) return;
        var temp = new byte[pixels.Length];

        // 水平
        for (int y = 0; y < size; y++)
        {
            int row = y * size * 4;
            for (int x = 0; x < size; x++)
            {
                int r = 0, g = 0, b = 0, n = 0;
                for (int k = -radius; k <= radius; k++)
                {
                    int sx = x + k;
                    if (sx < 0 || sx >= size) continue;
                    int i = row + sx * 4;
                    b += pixels[i]; g += pixels[i + 1]; r += pixels[i + 2]; n++;
                }
                int o = row + x * 4;
                temp[o] = (byte)(b / n); temp[o + 1] = (byte)(g / n);
                temp[o + 2] = (byte)(r / n); temp[o + 3] = 255;
            }
        }

        // 垂直
        for (int x = 0; x < size; x++)
        {
            for (int y = 0; y < size; y++)
            {
                int r = 0, g = 0, b = 0, n = 0;
                for (int k = -radius; k <= radius; k++)
                {
                    int sy = y + k;
                    if (sy < 0 || sy >= size) continue;
                    int i = (sy * size + x) * 4;
                    b += temp[i]; g += temp[i + 1]; r += temp[i + 2]; n++;
                }
                int o = (y * size + x) * 4;
                pixels[o] = (byte)(b / n); pixels[o + 1] = (byte)(g / n);
                pixels[o + 2] = (byte)(r / n); pixels[o + 3] = 255;
            }
        }
    }

    /// <summary>求整幅图的平均色，作为「取样不可用」时的代表色。</summary>
    private static ArgbColor Average(byte[] bgra)                               // 求平均色 //
    {
        long b = 0, g = 0, r = 0;
        int n = bgra.Length / 4;
        if (n == 0) return new ArgbColor(255, 27, 29, 35);
        for (int i = 0; i < bgra.Length; i += 4)
        {
            b += bgra[i]; g += bgra[i + 1]; r += bgra[i + 2];
        }
        return new ArgbColor(255, (byte)(r / n), (byte)(g / n), (byte)(b / n));
    }
}
