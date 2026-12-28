using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shell;
using Microsoft.Win32;

namespace YtmWindows.Setup;

/// <summary>What the windows for installing and uninstalling have in common besides Styles.xaml.</summary>
internal static class WindowLook
{
    /// <summary>On Windows 11; Windows 10 does not know the attribute and keeps its square corners.</summary>
    public static void RoundCorners(Window window)
    {
        const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
        var round = 2;
        _ = DwmSetWindowAttribute(new WindowInteropHelper(window).Handle, DWMWA_WINDOW_CORNER_PREFERENCE, ref round, sizeof(int));
    }

    /// <summary>Call this once the window has its resources.</summary>
    public static void Follow(Window window)
    {
        if (SystemParameters.HighContrast) UseContrast(window);
        PropertyChangedEventHandler changed = (_, e) =>
        {
            if (e.PropertyName != nameof(SystemParameters.HighContrast)) return;
            if (SystemParameters.HighContrast) UseContrast(window);
            else foreach (var key in Contrast.Keys.Append("FillEdgeSize")) window.Resources.Remove(key); // back to those of Styles.xaml
        };
        SystemParameters.StaticPropertyChanged += changed;
        window.Closed += (_, _) => SystemParameters.StaticPropertyChanged -= changed;
        Enlarge(window);
    }

    /// <summary>For each colour of Styles.xaml the one of a contrast theme.</summary>
    private static readonly Dictionary<string, ResourceKey> Contrast = new()
    {
        ["Ground"] = SystemColors.WindowBrushKey,
        ["Text"] = SystemColors.WindowTextBrushKey,
        ["Secondary"] = SystemColors.WindowTextBrushKey,
        ["Tertiary"] = SystemColors.WindowTextBrushKey,
        ["Error"] = SystemColors.WindowTextBrushKey,
        ["Fill"] = SystemColors.WindowBrushKey,
        ["FillEdge"] = SystemColors.WindowTextBrushKey,
        ["Primary"] = SystemColors.HighlightBrushKey,
        ["OnPrimary"] = SystemColors.HighlightTextBrushKey,
        ["Brand"] = SystemColors.HighlightBrushKey,
        ["OnBrand"] = SystemColors.HighlightTextBrushKey,
        ["BoxEdge"] = SystemColors.WindowTextBrushKey,
        ["Track"] = SystemColors.GrayTextBrushKey,
        ["PictureEdge"] = SystemColors.WindowTextBrushKey,
        ["CaptionHover"] = SystemColors.WindowBrushKey,
        ["CloseHover"] = SystemColors.WindowBrushKey,
    };

    private static void UseContrast(Window window)
    {
        foreach (var color in Contrast) window.Resources[color.Key] = window.TryFindResource(color.Value);
        window.Resources["FillEdgeSize"] = new Thickness(1);
    }

    /// <summary>WPF does not know the text size of Windows. The windows have fixed measures, so all of it grows, as far as the screen allows.</summary>
    private static void Enlarge(Window window)
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Accessibility");
        if (key?.GetValue("TextScaleFactor") is int percent && percent > 100) Enlarge(window, percent / 100.0, SystemParameters.WorkArea.Size);
    }

    private static void Enlarge(Window window, double factor, Size screen)
    {
        factor = Math.Min(factor, Math.Min(screen.Width / window.Width, screen.Height / window.Height));
        if (factor <= 1) return;
        window.Width *= factor;
        window.Height *= factor;
        ((FrameworkElement)window.Content).LayoutTransform = new ScaleTransform(factor, factor);
        if (WindowChrome.GetWindowChrome(window) is { } chrome)
        {
            chrome = (WindowChrome)chrome.Clone();
            chrome.CaptionHeight *= factor;
            WindowChrome.SetWindowChrome(window, chrome);
        }
    }

    /// <summary>Reads out a text that has changed. The live setting alone does nothing in WPF.</summary>
    public static void Say(UIElement text) =>
        UIElementAutomationPeer.CreatePeerForElement(text)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);

    public static Visibility Visible(bool value) => value ? Visibility.Visible : Visibility.Collapsed;

    public static void FadeIn(UIElement element, int milliseconds = 250) =>
        element.BeginAnimation(UIElement.OpacityProperty,
            new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(SystemParameters.ClientAreaAnimation ? milliseconds : 0)));

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
}
