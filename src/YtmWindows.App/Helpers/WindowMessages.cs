using System.Runtime.InteropServices;
using YtmWindows.Core;

namespace YtmWindows.App.Helpers;

/// <summary>Listens to the messages Windows sends to a window and that WinUI has no event for.</summary>
public sealed class WindowMessages : IDisposable
{
    private const nuint SubclassId = 0x59544D31;

    private readonly nint _hwnd;
    private readonly Func<uint, nint, nint, bool> _handle;
    private readonly SubclassProc _proc; // keep a reference, otherwise the GC collects the callback

    /// <param name="handle">Message, wParam and lParam. True: nobody else gets it.</param>
    public WindowMessages(nint hwnd, Func<uint, nint, nint, bool> handle)
    {
        _hwnd = hwnd;
        _handle = handle;
        _proc = WndProc;
        SetWindowSubclass(hwnd, _proc, SubclassId, 0);
    }

    private nint WndProc(nint hwnd, uint message, nint wParam, nint lParam, nuint id, nuint data)
    {
        try
        {
            if (_handle(message, wParam, lParam)) return 0;
        }
        catch (Exception ex) { Log.Error($"Message 0x{message:X} failed", ex); } // Windows called: an exception would end the app
        return DefSubclassProc(hwnd, message, wParam, lParam);
    }

    public void Dispose() => RemoveWindowSubclass(_hwnd, _proc, SubclassId);

    private delegate nint SubclassProc(nint hwnd, uint message, nint wParam, nint lParam, nuint id, nuint data);

    [DllImport("comctl32.dll")] private static extern bool SetWindowSubclass(nint hwnd, SubclassProc proc, nuint id, nuint data);
    [DllImport("comctl32.dll")] private static extern bool RemoveWindowSubclass(nint hwnd, SubclassProc proc, nuint id);
    [DllImport("comctl32.dll")] private static extern nint DefSubclassProc(nint hwnd, uint message, nint wParam, nint lParam);
}
