using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;

namespace ConvenientRightClick.Core;

/// <summary>本机使用偏好。
///
/// 为什么和 <c>config.json</c> 分开：`config.json` 描述**轮盘长什么样**，
/// 这个文件描述**这个人的使用习惯**。导出配置包时只带 config + 背景图，
/// 不会把「别再提醒我」这种本机习惯带给别人。</summary>
public sealed class AppPreferences
{
    /// <summary>预览区是否跟随鼠标显示选中态。</summary>
    [JsonPropertyName("hoverPreview")]
    public bool HoverPreview { get; set; } = true;

    /// <summary>「保存并应用会删除背景图」的提醒是否不再弹出。</summary>
    [JsonPropertyName("suppressShapeDeleteWarning")]
    public bool SuppressShapeDeleteWarning { get; set; }

    /// <summary>「删除存档」的确认是否不再弹出。</summary>
    [JsonPropertyName("suppressArchiveDeleteWarning")]
    public bool SuppressArchiveDeleteWarning { get; set; }

    /// <summary>「载入存档会覆盖当前配置」的确认是否不再弹出。</summary>
    [JsonPropertyName("suppressArchiveLoadWarning")]
    public bool SuppressArchiveLoadWarning { get; set; }

    /// <summary>「首次运行把数据目录写入注册表」的确认是否不再弹出。</summary>
    [JsonPropertyName("suppressDataDirInitWarning")]
    public bool SuppressDataDirInitWarning { get; set; }
}

/// <summary>偏好的读写：位置、原子写、损坏回退。</summary>
public static class PreferencesStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    private static readonly object Gate = new();
    private static AppPreferences? _cached;

    /// <summary>偏好文件完整路径：%APPDATA%\ConvenientRightClick\preferences.json。</summary>
    public static string PreferencesPath                                        // 偏好文件路径 //
        => Path.Combine(ConfigStore.ConfigDirectory, "preferences.json");

    /// <summary>读取偏好。文件不存在或损坏时返回默认值。</summary>
    public static AppPreferences Load()                                         // 读取偏好 //
    {
        lock (Gate)
        {
            if (_cached != null) return _cached;
            try
            {
                if (File.Exists(PreferencesPath))
                {
                    var loaded = JsonSerializer.Deserialize<AppPreferences>(
                        File.ReadAllText(PreferencesPath), Options);
                    if (loaded != null)
                    {
                        _cached = loaded;
                        return loaded;
                    }
                }
            }
            catch (Exception)
            {
                // 损坏就回退默认值 —— 这里**绝不写盘**，理由同 ConfigStore.Load。
            }
            _cached = new AppPreferences();
            return _cached;
        }
    }

    /// <summary>写回偏好（原子写）。</summary>
    public static bool TrySave(AppPreferences preferences)                      // 保存偏好 //
    {
        lock (Gate)
        {
            try
            {
                System.IO.Directory.CreateDirectory(ConfigStore.ConfigDirectory);
                string json = JsonSerializer.Serialize(preferences, Options);
                string tmp = PreferencesPath + ".tmp";
                File.WriteAllText(tmp, json);
                if (File.Exists(PreferencesPath)) File.Replace(tmp, PreferencesPath, null);
                else File.Move(tmp, PreferencesPath);
                _cached = preferences;
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }
    }

    /// <summary>丢弃缓存，下次读取重新走磁盘（测试用）。</summary>
    public static void InvalidateCache()                                        // 丢弃缓存 //
    {
        lock (Gate) _cached = null;
    }
}
