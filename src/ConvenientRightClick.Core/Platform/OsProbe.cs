using System.Runtime.InteropServices;

namespace ConvenientRightClick.Core;

/// <summary>真实系统版本探测，按 Build 号判断系统能力，不信任注册表的 ProductName。</summary>
public static class OsProbe
{
    [StructLayout(LayoutKind.Sequential)]
    private struct OSVERSIONINFOEXW
    {
        public int dwOSVersionInfoSize;
        public int dwMajorVersion;
        public int dwMinorVersion;
        public int dwBuildNumber;
        public int dwPlatformId;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string szCSDVersion;
        public ushort wServicePackMajor;
        public ushort wServicePackMinor;
        public ushort wSuiteMask;
        public byte wProductType;
        public byte wReserved;
    }

    [DllImport("ntdll.dll", SetLastError = true)]
    private static extern int RtlGetVersion(ref OSVERSIONINFOEXW versionInfo);

    /// <summary>取得真实系统 Build 号，取不到时回退到 Environment.OSVersion。</summary>
    public static int GetBuildNumber()                                          // 取真实系统 Build 号 //
    {
        try
        {
            var info = new OSVERSIONINFOEXW();
            info.dwOSVersionInfoSize = Marshal.SizeOf<OSVERSIONINFOEXW>();
            if (RtlGetVersion(ref info) == 0 && info.dwBuildNumber > 0) return info.dwBuildNumber;
        }
        catch (Exception)
        {
        }
        return Environment.OSVersion.Version.Build;
    }

    /// <summary>取得真实系统版本文本，形如 10.0 Build 26200。</summary>
    public static string GetVersionText()                                       // 取真实系统版本文本 //
    {
        try
        {
            var info = new OSVERSIONINFOEXW();
            info.dwOSVersionInfoSize = Marshal.SizeOf<OSVERSIONINFOEXW>();
            if (RtlGetVersion(ref info) == 0)
            {
                return $"{info.dwMajorVersion}.{info.dwMinorVersion} Build {info.dwBuildNumber}";
            }
        }
        catch (Exception)
        {
        }
        return Environment.OSVersion.Version.ToString();
    }

    /// <summary>是否为 Windows 11（Build 22000 及以上）。</summary>
    public static bool IsWindows11 => GetBuildNumber() >= 22000;               // 判断是否为 Win11 //

    /// <summary>是否支持 Win11 官方系统背景材质（Build 22621 及以上）。</summary>
    public static bool SupportsSystemBackdrop => GetBuildNumber() >= 22621;    // 判断是否支持系统亚克力 //

    /// <summary>是否支持未公开的 SetWindowCompositionAttribute 模糊路径。</summary>
    public static bool SupportsCompositionAccent => GetBuildNumber() >= 17134; // 判断是否支持合成属性模糊 //

    /// <summary>按系统能力给出应采用的材质层级。</summary>
    public static WheelMaterial RecommendMaterial()                             // 推荐材质层级 //
    {
        if (SupportsSystemBackdrop || SupportsCompositionAccent) return WheelMaterial.Acrylic;
        return WheelMaterial.Solid;
    }
}
