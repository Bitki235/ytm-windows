using System.Runtime.InteropServices;

namespace YtmWindows.App.Helpers;

/// <summary>
/// The contrast themes of Windows (Settings > Accessibility). While one is on, <see cref="Designs.Load"/> takes
/// <c>Styles/Contrast/On.xaml</c>, whatever the design.
/// </summary>
public static class Contrast
{
    public static bool IsOn
    {
        get
        {
            var info = new HighContrast { Size = (uint)Marshal.SizeOf<HighContrast>() };
            return SystemParametersInfo(SPI_GETHIGHCONTRAST, info.Size, ref info, 0) && (info.Flags & HCF_HIGHCONTRASTON) != 0;
        }
    }

    /// <summary>Tells one theme from another, also when the user only changes a colour of it.</summary>
    public static string Current => !IsOn ? "" : string.Join(',', new[] { 5, 8, 26, 17, 13, 14, 15, 18 }.Select(GetSysColor));

    /// <summary>One of the messages that Windows sends to every window when that changes. Several come in a row.</summary>
    public static bool IsNews(uint message) => message is 0x001A or 0x0015 or 0x031A; // WM_SETTINGCHANGE, WM_SYSCOLORCHANGE, WM_THEMECHANGED

    private const uint SPI_GETHIGHCONTRAST = 0x42, HCF_HIGHCONTRASTON = 1;

    [StructLayout(LayoutKind.Sequential)]
    private struct HighContrast
    {
        public uint Size, Flags;
        public nint Scheme;
    }

    [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
    private static extern bool SystemParametersInfo(uint action, uint size, ref HighContrast info, uint flags);
    [DllImport("user32.dll")] private static extern uint GetSysColor(int index);
}
