using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace ConvenientRightClick.Core;

/// <summary>背景文件的命名规则：**文件名由形状指纹派生**。
///
/// 为什么这样定：
///   · 指纹是图片的唯一索引 —— 同形状就是同名，不存在"同一个形状挂两张图"的歧义；
///   · 想让同一形状换一张裁剪内容，直接把同名文件换掉即可（放进存档再载入，就是换了一整套）；
///   · 配置里只有形状，没有"图 A 还是图 B"这种多余状态，导出/导入天然自洽。
///
/// 指纹本身含 `|`（Windows 文件名不允许），所以取哈希。
/// 前缀 `s1` 是指纹格式版本：将来改了指纹算法，改前缀即可让新旧文件并存、各认各的。</summary>
public static class BackgroundFileNaming
{
    /// <summary>指纹格式版本，参与文件名。</summary>
    private const string Version = "s1";

    /// <summary>设置界面背景的索引（它不随轮盘形状变）。</summary>
    public const string SettingsIndex = "settings";

    /// <summary>按索引算出背景文件名。</summary>
    public static string FileNameFor(string? index)                             // 由索引派生文件名 //
    {
        if (string.IsNullOrWhiteSpace(index)) return "bg-settings.png";
        if (string.Equals(index.Trim(), SettingsIndex, StringComparison.Ordinal)) return "bg-settings.png";

        // 归一化：统一小数位、去掉首尾空白，避免浮点尾数变化导致换成另一个文件。
        string normalized = Normalize(index);
        byte[] hash = SHA1.HashData(Encoding.UTF8.GetBytes(normalized));
        var sb = new StringBuilder(24);
        sb.Append("bg-").Append(Version).Append('-');
        for (int i = 0; i < 6; i++) sb.Append(hash[i].ToString("x2", CultureInfo.InvariantCulture));
        sb.Append(".png");
        return sb.ToString();
    }

    /// <summary>归一化指纹：把每个数值字段统一成三位小数。</summary>
    private static string Normalize(string signature)                           // 归一化指纹 //
    {
        var parts = signature.Split('|');
        var sb = new StringBuilder(signature.Length);
        var inv = CultureInfo.InvariantCulture;
        for (int i = 0; i < parts.Length; i++)
        {
            string part = parts[i].Trim();
            if (i > 0) sb.Append('|');

            // 四角那种 "19.958/2" 的写法：数值归一化，单位原样保留。
            int slash = part.IndexOf('/');
            string head = slash >= 0 ? part[..slash] : part;
            string tail = slash >= 0 ? part[slash..] : string.Empty;

            if (double.TryParse(head, NumberStyles.Float, inv, out double value))
            {
                // 整数值不写小数点，避免 "270" 与 "270.000" 归一化后仍不同。
                sb.Append(value == Math.Floor(value)
                    ? ((long)value).ToString(inv)
                    : value.ToString("0.###", inv));
            }
            else
            {
                sb.Append(head);
            }
            sb.Append(tail);
        }
        return sb.ToString();
    }
}
