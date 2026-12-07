using System.IO;
using System.Text.Json;
using System.Threading;

namespace ConvenientRightClick.Core;

/// <summary>配置读写与落盘位置管理，运行时与设置程序共用同一份文件。</summary>
public static class ConfigStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.Never,
    };

    /// <summary>配置目录：由 <see cref="DataLocation"/> 决定 —— 注册表
    /// HKLM\CONVENIENT_RIGHT_CLICK 的 DATA_DIR；未设置时用 %APPDATA%\ConvenientRightClick。
    /// 存档、载入前备份、背景图全部挂在它下面，所以改这一个属性全套跟着走。</summary>
    public static string ConfigDirectory                                        // 返回配置所在目录 //
        => DataLocation.Directory;

    /// <summary>配置文件完整路径：&lt;数据目录&gt;\config.json。</summary>
    public static string ConfigPath => Path.Combine(ConfigDirectory, "config.json");

    /// <summary>读写互斥：运行时每 50ms 轮询一次配置，与设置程序的写入必须串行化。</summary>
    private static readonly object Gate = new();

    /// <summary>读取配置，忽略「是否被收敛过」的信息。</summary>
    public static WheelConfig Load() => Load(out _);

    /// <summary>读取配置。读不出来时返回内存里的默认值，**绝不覆盖用户的配置文件**。
    ///
    /// <paramref name="normalized"/> 指出读出来的配置是否被收敛/取整改动过。
    /// 需要把结果写回磁盘的调用方（设置程序）据此决定要不要保存 ——
    /// 不写回的话会出现「界面上是整数、文件里还是 167.188」，
    /// 导出配置时会带着小数跑到别的机器上。</summary>
    public static WheelConfig Load(out bool normalized)                         // 从磁盘读取配置 //
    {
        normalized = false;
        lock (Gate)
        {
            // 可能正好撞上另一个进程在写（写了一半、文件被占用），稍等再试一次。
            for (int attempt = 0; attempt < 2; attempt++)
            {
                try
                {
                    if (!File.Exists(ConfigPath)) break;
                    string json = File.ReadAllText(ConfigPath);
                    var loaded = JsonSerializer.Deserialize<WheelConfig>(json, Options);
                    if (loaded != null)
                    {
                        normalized = loaded.Normalize();
                        return loaded;
                    }
                }
                catch (Exception)
                {
                    // 落到下一轮重试。
                }
                if (attempt == 0) Thread.Sleep(80);
            }

            var fallback = WheelConfig.CreateDefault();
            fallback.Normalize();

            // 只有「确实还没有配置文件」这一种情况才落一份默认值。
            //
            // 旧实现在**任何**读取失败时都 TrySave 默认配置 —— 而运行时每 50ms 就会读一次，
            // 一旦撞上设置程序正在写入的半截文件，解析失败就会把默认配置盖到用户配置上：
            // 用户的设置（含背景）会莫名全部回到默认。这是实测遇到过的「配置自己变了」。
            if (!File.Exists(ConfigPath)) TrySave(fallback);
            return fallback;
        }
    }

    /// <summary>保存配置到磁盘，返回是否成功。采用「先写临时文件再原子替换」。</summary>
    public static bool TrySave(WheelConfig config)                              // 把配置写回磁盘 //
    {
        lock (Gate)
        {
            try
            {
                config.Normalize();
                Directory.CreateDirectory(ConfigDirectory);
                string json = JsonSerializer.Serialize(config, Options);

                // 原子替换：File.WriteAllText 会先截断再写，
                // 这中间读到配置的进程会拿到一个残缺的 JSON（随即触发上面的解析失败）。
                string tmp = ConfigPath + ".tmp";
                File.WriteAllText(tmp, json);
                if (File.Exists(ConfigPath)) File.Replace(tmp, ConfigPath, null);
                else File.Move(tmp, ConfigPath);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }
    }

    /// <summary>取得配置文件的最后写入时间戳，用于判断是否需要热重载。</summary>
    public static long GetStamp()                                               // 取得配置修改时间戳 //
    {
        try
        {
            if (!File.Exists(ConfigPath)) return 0;
            return File.GetLastWriteTimeUtc(ConfigPath).Ticks;
        }
        catch (Exception)
        {
            return 0;
        }
    }

    /// <summary>把默认配置写入磁盘，仅用于首次运行或手动重置。</summary>
    public static bool ResetToDefault()                                         // 重置为默认配置 //
        => TrySave(WheelConfig.CreateDefault());
}
