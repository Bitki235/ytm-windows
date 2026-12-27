using System.Runtime.InteropServices;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Windows.Graphics;
using Windows.System;
using YtmWindows.App.Helpers;
using YtmWindows.Core.Tray;

namespace YtmWindows.App;

/// <summary>
/// Shows something beside the symbol in the notification area: its menu, or the hint where the app has gone. The window itself has
/// no size and cannot be seen; it carries a popup, because only a popup may have round corners of any size and lets the desktop
/// show through them, on Windows 10 as well. There is one at most, and it stays hidden for the next time.
/// </summary>
public sealed class TrayWindow : Window
{
    private const double Gap = 8;

    private readonly Popup _popup = new() { ShouldConstrainToRootBounds = false };
    private readonly Grid _root = new();
    private FrameworkElement? _content;
    private Control? _first;
    private PixelRect _icon;
    private bool _placed, _stays;

    public TrayWindow()
    {
        Content = _root;
        _root.Children.Add(_popup);
        try { AppWindow.IsShownInSwitchers = false; }
        catch (Exception e) { Core.Log.Info($"No taskbar to keep the menu away from: {e.Message.ReplaceLineEndings(" ")}"); } // Explorer is not running
        if (AppWindow.Presenter is OverlappedPresenter p)
        {
            p.SetBorderAndTitleBar(false, false);
            p.IsResizable = p.IsMaximizable = p.IsMinimizable = false;
            p.IsAlwaysOnTop = true; // the taskbar is that, too
        }
        // Without these styles it has no frame and may be as small as it wants
        SetWindowLongPtr(Handle, GWL_STYLE, unchecked((nint)WS_POPUP));
        // It would still be a dot on the taskbar. The popup is a window of its own and keeps its shape
        SetWindowRgn(Handle, CreateRectRgn(0, 0, 0, 0), false);
        Activated += (_, e) =>
        {
            if (e.WindowActivationState == WindowActivationState.Deactivated && !_stays) Dismiss(); // a click beside it
        };
    }

    /// <summary>Left with Esc, so the keyboard goes back to where it came from.</summary>
    public event Action? Escaped;

    /// <summary>What is open right now.</summary>
    public FrameworkElement? Shown => _popup.IsOpen ? _content : null;

    private nint Handle => Win32Interop.GetWindowFromWindowId(AppWindow.Id);

    /// <param name="icon">The symbol it opens at.</param>
    /// <param name="first">Gets the keyboard.</param>
    /// <param name="title">Screen readers read it when the window opens.</param>
    /// <param name="stays">Also while the user works elsewhere; whoever opens it has to close it.</param>
    public void Open(FrameworkElement content, Control first, PixelRect icon, string title, bool stays = false)
    {
        Dismiss();
        Title = title;
        _content = content;
        _first = first;
        _icon = icon;
        _stays = stays || DevSnapshot.IsOn; // never active then
        _placed = false;
        // On the monitor of the symbol before anything is measured, so that its scale counts
        AppWindow.MoveAndResize(new RectInt32(icon.CenterX, icon.CenterY, 1, 1));
        content.Opacity = 0;
        content.SizeChanged += OnSizeChanged;
        content.KeyDown += OnKeyDown;
        _popup.Child = content;
        DevSnapshot.Show(this);
        if (!DevSnapshot.IsOn) SetForegroundWindow(Handle); // Windows allows it after a click on the symbol
        if (_root.IsLoaded) _popup.IsOpen = true;
        else _root.Loaded += OnFirstLoaded;
    }

    private void OnFirstLoaded(object sender, RoutedEventArgs e)
    {
        _root.Loaded -= OnFirstLoaded;
        _root.XamlRoot.Changed += (_, _) => Place(); // another scale
        _popup.IsOpen = _content is not null;
    }

    private void OnSizeChanged(object sender, SizeChangedEventArgs e) => Place();

    private void Place()
    {
        if (_content is not { ActualHeight: > 0 } content || _root.XamlRoot is not { } root) return;
        var area = DisplayArea.GetFromPoint(new PointInt32(_icon.CenterX, _icon.CenterY), DisplayAreaFallback.Nearest);
        var scale = root.RasterizationScale;
        int width = (int)Math.Ceiling(content.ActualWidth * scale), height = (int)Math.Ceiling(content.ActualHeight * scale);
        var (x, y, _) = TrayPlacement.Place(_icon, Pixels(area.OuterBounds), Pixels(area.WorkArea), width, height, (int)Math.Round(Gap * scale));
        // Under the popup: Windows 11 draws a trace of a border even around a window without a shape
        AppWindow.Move(new PointInt32(x + width / 2, y + height / 2));
        var origin = default(PointInt32);
        ClientToScreen(Handle, ref origin);
        _popup.HorizontalOffset = (x - origin.X) / scale;
        _popup.VerticalOffset = (y - origin.Y) / scale;
        if (_placed) return;
        _placed = true;
        content.Opacity = 1;
        Fade.In(content);
        _first?.Focus(FocusState.Programmatic);
    }

    private static PixelRect Pixels(RectInt32 r) => new(r.X, r.Y, r.X + r.Width, r.Y + r.Height);

    private void OnKeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Escape) return;
        e.Handled = true;
        Dismiss();
        Escaped?.Invoke();
    }

    /// <summary>Closes what is open. The window only hides, a new one would take longer.</summary>
    public void Dismiss()
    {
        if (_content is not { } content) return;
        _content = null;
        content.SizeChanged -= OnSizeChanged;
        content.KeyDown -= OnKeyDown;
        _popup.IsOpen = false;
        _popup.Child = null;
        AppWindow.Hide();
    }

    private const int GWL_STYLE = -16;
    private const uint WS_POPUP = 0x80000000;

    [DllImport("user32.dll")] private static extern nint SetWindowLongPtr(nint hwnd, int index, nint value);
    [DllImport("user32.dll")] private static extern bool ClientToScreen(nint hwnd, ref PointInt32 point);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint hwnd);
    [DllImport("user32.dll")] private static extern int SetWindowRgn(nint hwnd, nint region, bool redraw);
    [DllImport("gdi32.dll")] private static extern nint CreateRectRgn(int left, int top, int right, int bottom);
}
