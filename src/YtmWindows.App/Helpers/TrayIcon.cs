using System.Runtime.InteropServices;
using YtmWindows.Core;
using YtmWindows.Core.Tray;

namespace YtmWindows.App.Helpers;

/// <summary>
/// The symbol in the notification area beside the clock. WinUI has nothing for it, so this talks to Windows directly
/// (Shell_NotifyIcon, version 4). It belongs to a window that lives as long as the app, hidden or not.
/// </summary>
public sealed class TrayIcon : IDisposable
{
    private const uint Id = 1;

    private readonly nint _hwnd;
    private readonly WindowMessages _messages;
    private readonly uint _clicked = RegisterWindowMessage("YtmWindowsTrayIcon");
    private readonly uint _taskbarCreated = RegisterWindowMessage("TaskbarCreated");
    private readonly string _file = Path.Combine(AppContext.BaseDirectory, "Assets", "AppIcon.ico");
    private nint _icon;
    private bool _wanted, _shown;
    private string _text = "";

    public TrayIcon(nint hwnd)
    {
        _hwnd = hwnd;
        _messages = new WindowMessages(hwnd, OnMessage);
        AppDomain.CurrentDomain.ProcessExit += OnExit; // the restart for an update does not close the window first
    }

    /// <summary>Clicked, or chosen with Enter.</summary>
    public event Action? Chosen;
    /// <summary>Right click, or the menu key, with the place of the symbol.</summary>
    public event Action<PixelRect>? MenuWanted;

    /// <summary>Shows the symbol. False if Windows does not take it right now; it comes as soon as there is a taskbar.</summary>
    public bool Show()
    {
        _wanted = true;
        return _shown || Add();
    }

    public void Hide()
    {
        _wanted = false;
        if (!_shown) return;
        _shown = false;
        var data = Data(0);
        Shell_NotifyIcon(NIM_DELETE, ref data);
    }

    /// <summary>At most <see cref="TrayText.MaxLength"/> characters.</summary>
    public string Text
    {
        get => _text;
        set
        {
            if (value == _text) return;
            _text = value;
            if (!_shown) return;
            var data = Data(NIF_TIP | NIF_SHOWTIP);
            Shell_NotifyIcon(NIM_MODIFY, ref data);
        }
    }

    /// <summary>Where the symbol is, or the arrow that hides it; the lower right corner if Windows does not say.</summary>
    public PixelRect Place
    {
        get
        {
            var id = new NOTIFYICONIDENTIFIER { cbSize = (uint)Marshal.SizeOf<NOTIFYICONIDENTIFIER>(), hWnd = _hwnd, uID = Id };
            if (_shown && Shell_NotifyIconGetRect(ref id, out var rect) == 0 && rect.Width > 0) return rect;
            if (GetWindowRect(FindWindow("Shell_TrayWnd", null), out var bar)) return new(bar.Right - 2, bar.Bottom - 2, bar.Right - 1, bar.Bottom - 1);
            return default;
        }
    }

    /// <summary>Gives the keyboard back to the notification area, after a menu that was left with Esc.</summary>
    public void Focus()
    {
        if (!_shown) return;
        var data = Data(0);
        Shell_NotifyIcon(NIM_SETFOCUS, ref data);
    }

    private bool Add()
    {
        LoadIcon();
        var data = Data(NIF_MESSAGE | NIF_ICON | NIF_TIP | NIF_SHOWTIP);
        if (!Shell_NotifyIcon(NIM_ADD, ref data)) return false;
        data.uVersion = NOTIFYICON_VERSION_4;
        Shell_NotifyIcon(NIM_SETVERSION, ref data);
        return _shown = true;
    }

    /// <summary>In the size the taskbar has on its monitor; Windows would scale another one and blur it.</summary>
    private void LoadIcon()
    {
        var taskbar = FindWindow("Shell_TrayWnd", null);
        var dpi = taskbar == 0 ? 0 : GetDpiForWindow(taskbar);
        var size = GetSystemMetricsForDpi(SM_CXSMICON, dpi == 0 ? 96 : dpi);
        var icon = LoadImage(0, _file, IMAGE_ICON, size, size, LR_LOADFROMFILE);
        if (icon == 0)
        {
            Log.Error($"Could not load the symbol for the notification area ({Marshal.GetLastPInvokeError()})");
            return;
        }
        if (_icon != 0) DestroyIcon(_icon);
        _icon = icon;
    }

    private bool OnMessage(uint message, nint wParam, nint lParam)
    {
        if (message == _clicked)
        {
            switch ((uint)(lParam & 0xFFFF))
            {
                case NIN_SELECT or NIN_KEYSELECT:
                    Chosen?.Invoke();
                    break;
                case WM_CONTEXTMENU:
                    int x = (short)(wParam & 0xFFFF), y = (short)((wParam >> 16) & 0xFFFF);
                    var place = Place;
                    // Out of the box for hidden symbols Windows may name the arrow instead
                    MenuWanted?.Invoke(place.Contains(x, y) ? place : new(x, y, x + 1, y + 1));
                    break;
            }
            return true;
        }
        if (message == _taskbarCreated)
        {
            // The Explorer was started again and knows nothing of the symbol. Windows also says this when the scale has changed; then the
            // symbol is still there, and adding it twice would fail
            var wanted = _wanted;
            Hide();
            if (wanted) Show();
        }
        else if (message == WM_DISPLAYCHANGE && _shown)
        {
            LoadIcon();
            var data = Data(NIF_ICON);
            Shell_NotifyIcon(NIM_MODIFY, ref data);
        }
        return false;
    }

    private NOTIFYICONDATA Data(uint flags) => new()
    {
        cbSize = (uint)Marshal.SizeOf<NOTIFYICONDATA>(),
        hWnd = _hwnd,
        uID = Id,
        uFlags = flags,
        uCallbackMessage = _clicked,
        hIcon = _icon,
        szTip = _text,
        szInfo = "",
        szInfoTitle = "",
    };

    private void OnExit(object? sender, EventArgs e) => Hide(); // otherwise it stays until the pointer crosses it

    public void Dispose()
    {
        AppDomain.CurrentDomain.ProcessExit -= OnExit;
        Hide();
        _messages.Dispose();
        if (_icon != 0) DestroyIcon(_icon);
        _icon = 0;
    }

    // ---------- Win32 ----------

    private const uint NIM_ADD = 0, NIM_MODIFY = 1, NIM_DELETE = 2, NIM_SETFOCUS = 3, NIM_SETVERSION = 4;
    private const uint NIF_MESSAGE = 0x01, NIF_ICON = 0x02, NIF_TIP = 0x04, NIF_SHOWTIP = 0x80, NOTIFYICON_VERSION_4 = 4;
    private const uint NIN_SELECT = 0x0400, NIN_KEYSELECT = 0x0401, WM_CONTEXTMENU = 0x007B, WM_DISPLAYCHANGE = 0x007E;
    private const uint IMAGE_ICON = 1, LR_LOADFROMFILE = 0x10;
    private const int SM_CXSMICON = 49;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NOTIFYICONDATA
    {
        public uint cbSize;
        public nint hWnd;
        public uint uID, uFlags, uCallbackMessage;
        public nint hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = TrayText.MaxLength + 1)] public string szTip;
        public uint dwState, dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szInfo;
        public uint uVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string szInfoTitle;
        public uint dwInfoFlags;
        public Guid guidItem;
        public nint hBalloonIcon;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NOTIFYICONIDENTIFIER
    {
        public uint cbSize;
        public nint hWnd;
        public uint uID;
        public Guid guidItem;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern bool Shell_NotifyIcon(uint message, ref NOTIFYICONDATA data);
    [DllImport("shell32.dll")] private static extern int Shell_NotifyIconGetRect(ref NOTIFYICONIDENTIFIER id, out PixelRect rect);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterWindowMessage(string message);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern nint FindWindow(string? className, string? title);
    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint hwnd, out PixelRect rect);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(nint hwnd);
    [DllImport("user32.dll")] private static extern int GetSystemMetricsForDpi(int index, uint dpi);
    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint LoadImage(nint instance, string name, uint type, int width, int height, uint flags);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(nint icon);
}
