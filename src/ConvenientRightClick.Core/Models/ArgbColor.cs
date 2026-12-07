using System.Globalization;
using System.Text.Json.Serialization;

namespace ConvenientRightClick.Core;

/// <summary>颜色模型，自带 ARGB 分量，避免 Core 依赖 WPF 的 Color 类型。</summary>
public sealed class ArgbColor
{
    /// <summary>透明度分量，0 为全透明，255 为全不透明。</summary>
    [JsonPropertyName("a")]
    public byte A { get; set; } = 255;

    /// <summary>红色分量。</summary>
    [JsonPropertyName("r")]
    public byte R { get; set; }

    /// <summary>绿色分量。</summary>
    [JsonPropertyName("g")]
    public byte G { get; set; }

    /// <summary>蓝色分量。</summary>
    [JsonPropertyName("b")]
    public byte B { get; set; }

    /// <summary>无参构造，供 JSON 反序列化使用。</summary>
    public ArgbColor()
    {
    }

    /// <summary>以 ARGB 分量构造颜色。</summary>
    public ArgbColor(byte a, byte r, byte g, byte b)
    {
        A = a; R = r; G = g; B = b;
    }

    /// <summary>以 RGB 分量构造不透明颜色，供默认值使用。</summary>
    public ArgbColor(byte r, byte g, byte b) : this(255, r, g, b)
    {
    }

    /// <summary>返回同色但替换透明度后的新颜色。</summary>
    public ArgbColor WithAlpha(byte alpha) => new(alpha, R, G, B);

    /// <summary>按比例缩放透明度，比例会被夹紧到 0 到 1 之间。</summary>
    public ArgbColor ScaleAlpha(double factor)
    {
        double v = A * factor;
        if (v < 0) v = 0;
        if (v > 255) v = 255;
        return new ArgbColor((byte)Math.Round(v), R, G, B);
    }

    /// <summary>解析 #AARRGGBB 或 #RRGGBB 文本，失败时返回 null。</summary>
    public static ArgbColor? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        string s = text.Trim().TrimStart('#');
        if (s.Length == 6 && uint.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint rgb))
        {
            return new ArgbColor(
                (byte)((rgb >> 16) & 0xFF),
                (byte)((rgb >> 8) & 0xFF),
                (byte)(rgb & 0xFF));
        }
        if (s.Length == 8 && uint.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint argb))
        {
            return new ArgbColor(
                (byte)((argb >> 24) & 0xFF),
                (byte)((argb >> 16) & 0xFF),
                (byte)((argb >> 8) & 0xFF),
                (byte)(argb & 0xFF));
        }
        return null;
    }

    /// <summary>序列化为 #AARRGGBB 文本。</summary>
    public override string ToString() => $"#{A:X2}{R:X2}{G:X2}{B:X2}";

    /// <summary>创建该颜色的深拷贝。</summary>
    public ArgbColor Clone() => new(A, R, G, B);
}
