using System.Runtime.InteropServices;
using System.Runtime.InteropServices.WindowsRuntime;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;
using YtmWindows.Core.Demo;

namespace YtmWindows.App.Helpers;

/// <summary>
/// UI work without a screen: in demo mode, <c>YTM_SNAPSHOT=&lt;file.png&gt;</c> makes the app save its window
/// content every two seconds, with open menus, flyouts and dialogs. It works while the display is off or the window is
/// covered, where a screen capture only shows black. Nobody at the computer sees the windows: Windows draws them but does not
/// put them on the screen, and they are neither on the taskbar nor in Alt+Tab nor do they take the focus.
/// <c>YTM_SNAPSHOT=-</c> does only that: saving holds up the UI thread, which would show in films of animations.
/// </summary>
public static class DevSnapshot
{
    // Held here: a timer only its own Tick handler refers to gets collected and stops ticking
    private static DispatcherQueueTimer? _timer;

    private static string? FilePath { get; } =
        DemoMode.IsOn && Environment.GetEnvironmentVariable("YTM_SNAPSHOT") is { Length: > 0 } path ? path == "-" ? path : Path.GetFullPath(path) : null;

    public static bool IsOn => FilePath is not null;

    /// <summary>Shows and activates a window; for pictures it stays out of sight.</summary>
    public static void Show(Window window)
    {
        if (FilePath is null || IsOnOwnDesktop)
        {
            window.Activate();
            return;
        }
        // XAML gives the focus to dialogs and menus, and Windows would then bring their window to the front, cloaked or not
        if (_hook == 0) _hook = SetWindowsHookEx(WH_CBT, RefuseFocus, 0, GetCurrentThreadId());
        // Before it is shown for the first time. What belongs to it, like open menus, is cloaked along with it
        var cloak = 1;
        var result = DwmSetWindowAttribute(Win32Interop.GetWindowFromWindowId(window.AppWindow.Id), DWMWA_CLOAK, ref cloak, sizeof(int));
        if (_hook == 0 || result != 0)
        {
            Core.Log.Error($"The window cannot be kept out of sight and stays closed ({result:X8})");
            return;
        }
        window.AppWindow.IsShownInSwitchers = false;
        window.AppWindow.Show(activateWindow: false);
        window.AppWindow.MoveInZOrderAtBottom();
    }

    /// <summary>
    /// <c>tools/UiCheck</c> runs the app on a desktop that is not on the screen. Nobody is disturbed there, so the window may have the
    /// focus, which the keyboard needs.
    /// </summary>
    private static bool IsOnOwnDesktop
    {
        get
        {
            var name = new char[64];
            return GetUserObjectInformation(GetThreadDesktop(GetCurrentThreadId()), UOI_NAME, name, name.Length * sizeof(char), out var size)
                && new string(name, 0, Math.Max(0, size / sizeof(char) - 1)) != "Default";
        }
    }

    private static nint _hook;
    private static readonly HookProc RefuseFocus = (code, wParam, lParam) =>
        code is HCBT_ACTIVATE or HCBT_SETFOCUS ? 1 : CallNextHookEx(0, code, wParam, lParam);

    private delegate nint HookProc(int code, nint wParam, nint lParam);

    private const int DWMWA_CLOAK = 13, WH_CBT = 5, HCBT_ACTIVATE = 5, HCBT_SETFOCUS = 9, UOI_NAME = 2;

    [DllImport("user32.dll")] private static extern nint SetWindowsHookEx(int kind, HookProc proc, nint module, uint thread);
    [DllImport("user32.dll")] private static extern nint CallNextHookEx(nint hook, int code, nint wParam, nint lParam);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] private static extern nint GetThreadDesktop(uint thread);
    [DllImport("user32.dll", EntryPoint = "GetUserObjectInformationW", CharSet = CharSet.Unicode)]
    private static extern bool GetUserObjectInformation(nint handle, int what, [Out] char[] value, int size, out int needed);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);

    public static void Start(Window window)
    {
        if (FilePath is not { } path || path == "-") return;

        var timer = _timer = DispatcherQueue.GetForCurrentThread().CreateTimer();
        timer.Interval = TimeSpan.FromSeconds(IsOnOwnDesktop ? 0.3 : 2);
        var busy = false;
        timer.Tick += async (_, _) =>
        {
            if (busy || window.Content is not UIElement root) return;
            busy = true;
            try
            {
                if (window.AppWindow.IsVisible) await SaveAsync(root, path);
                await SaveOtherAsync(Tray?.Invoke(), path, "tray");
                await SaveOtherAsync(Mini?.Invoke(), path, "mini");
            }
            catch (Exception e) { Core.Log.Error("Snapshot failed", e); }
            finally { busy = false; }
        };
        timer.Start();
    }

    public static void Stop() => _timer?.Stop();

    /// <summary>What <see cref="TrayWindow"/> shows, as a file of its own beside the picture of the window (<c>…-tray.png</c>).</summary>
    public static Func<FrameworkElement?>? Tray { get; set; }
    /// <summary>The same for the miniplayer (<c>…-mini.png</c>).</summary>
    public static Func<FrameworkElement?>? Mini { get; set; }

    private static async Task SaveOtherAsync(FrameworkElement? shown, string path, string name)
    {
        if (shown is not { ActualWidth: > 0, Opacity: 1 } content) return;
        var (pixels, width, height) = await RenderAsync(content);
        await WriteAsync(pixels, width, height, content.XamlRoot.RasterizationScale, $"{Path.ChangeExtension(path, null)}-{name}.png");
    }

    private static async Task<(byte[] Pixels, int Width, int Height)> RenderAsync(UIElement element)
    {
        var bitmap = new RenderTargetBitmap();
        await bitmap.RenderAsync(element);
        return ((await bitmap.GetPixelsAsync()).ToArray(), bitmap.PixelWidth, bitmap.PixelHeight);
    }

    /// <summary>Draws a premultiplied BGRA picture over another one.</summary>
    private static void Blend(byte[] below, int width, int height, byte[] above, int aboveWidth, int aboveHeight, int left, int top)
    {
        for (var y = Math.Max(0, -top); y < aboveHeight && y + top < height; y++)
        {
            for (var x = Math.Max(0, -left); x < aboveWidth && x + left < width; x++)
            {
                int from = (y * aboveWidth + x) * 4, to = ((y + top) * width + x + left) * 4;
                var rest = 255 - above[from + 3];
                for (var i = 0; i < 4; i++) below[to + i] = (byte)Math.Min(255, above[from + i] + below[to + i] * rest / 255);
            }
        }
    }

    private static async Task SaveAsync(UIElement root, string path)
    {
        var (pixels, width, height) = await RenderAsync(root);
        var scale = root.XamlRoot.RasterizationScale;
        // Menus, flyouts and dialogs are trees of their own; the one opened last is the first of the list
        foreach (var popup in VisualTreeHelper.GetOpenPopupsForXamlRoot(root.XamlRoot).Reverse())
        {
            if (popup.Child is not FrameworkElement { ActualWidth: > 0, ActualHeight: > 0 } child) continue;
            var place = child.TransformToVisual(root).TransformPoint(default);
            var (top, topWidth, topHeight) = await RenderAsync(child);
            Blend(pixels, width, height, top, topWidth, topHeight, (int)Math.Round(place.X * scale), (int)Math.Round(place.Y * scale));
        }
        // What waits beyond the edge of the window is in the picture of the root as well
        var size = root.XamlRoot.Size;
        (pixels, width, height) = Crop(pixels, width, height, (int)Math.Round(size.Width * scale), (int)Math.Round(size.Height * scale));
        await WriteAsync(pixels, width, height, scale, path);
    }

    private static (byte[] Pixels, int Width, int Height) Crop(byte[] pixels, int width, int height, int maxWidth, int maxHeight)
    {
        if (width <= maxWidth && height <= maxHeight) return (pixels, width, height);
        var (newWidth, newHeight) = (Math.Min(width, maxWidth), Math.Min(height, maxHeight));
        var cropped = new byte[newWidth * newHeight * 4];
        for (var y = 0; y < newHeight; y++) System.Buffer.BlockCopy(pixels, y * width * 4, cropped, y * newWidth * 4, newWidth * 4);
        return (cropped, newWidth, newHeight);
    }

    private static async Task WriteAsync(byte[] pixels, int width, int height, double scale, string path)
    {
        using var stream = new InMemoryRandomAccessStream();
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, stream);
        var dpi = 96 * scale;
        encoder.SetPixelData(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied,
            (uint)width, (uint)height, dpi, dpi, pixels);
        await encoder.FlushAsync();

        var bytes = new byte[stream.Size];
        stream.Seek(0);
        await stream.ReadAsync(bytes.AsBuffer(), (uint)bytes.Length, InputStreamOptions.None);
        var temp = path + ".tmp";
        await File.WriteAllBytesAsync(temp, bytes);
        File.Move(temp, path, overwrite: true);
    }
}
