using System.Runtime.InteropServices;

/// <summary>
/// Presses keys in one program. <c>SendInput</c> only works on the desktop on the screen, so the messages of a keyboard go to the window
/// with the focus, and the state of the keys is set along with them, as programs ask for it (Shift, and which key moved the focus).
/// </summary>
internal sealed class Keyboard(uint thread)
{
    private static readonly Dictionary<string, byte> Names = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Tab"] = 0x09,
        ["Enter"] = 0x0D,
        ["Shift"] = 0x10,
        ["Ctrl"] = 0x11,
        ["Alt"] = 0x12,
        ["Esc"] = 0x1B,
        ["Space"] = 0x20,
        ["PageUp"] = 0x21,
        ["PageDown"] = 0x22,
        ["End"] = 0x23,
        ["Home"] = 0x24,
        ["Left"] = 0x25,
        ["Up"] = 0x26,
        ["Right"] = 0x27,
        ["Down"] = 0x28,
        ["Delete"] = 0x2E,
        ["Apps"] = 0x5D,
        ["Backspace"] = 0x08,
    };

    /// <param name="keys">For example <c>Shift+Tab</c>, <c>Ctrl+F</c> or <c>F10</c>.</param>
    public void Press(string keys)
    {
        var codes = keys.Split('+').Select(Code).ToArray();
        var own = GetCurrentThreadId();
        AttachThreadInput(own, thread, true);
        try
        {
            var state = new byte[256];
            GetKeyboardState(state);
            var alt = codes.Contains((byte)0x12);
            foreach (var code in codes)
            {
                state[code] = 0x80;
                SetKeyboardState(state);
                Send(alt ? WM_SYSKEYDOWN : WM_KEYDOWN, code, 1);
            }
            Thread.Sleep(15);
            foreach (var code in codes.Reverse())
            {
                Send(alt ? WM_SYSKEYUP : WM_KEYUP, code, unchecked((int)0xC0000001));
                Thread.Sleep(5);
                state[code] = 0;
                SetKeyboardState(state);
            }
        }
        finally { AttachThreadInput(own, thread, false); }
    }

    public void Type(string text)
    {
        foreach (var c in text) PostMessage(Focus, 0x0102, c, 1);
    }

    /// <summary>The window of the program that gets the keys, also if the one with the focus has just been closed.</summary>
    public nint Focus
    {
        get
        {
            var info = new GuiThreadInfo { Size = Marshal.SizeOf<GuiThreadInfo>() };
            GetGUIThreadInfo(thread, ref info);
            return info.Focus != 0 ? info.Focus : info.Active;
        }
    }

    private void Send(uint message, byte code, int flags) =>
        PostMessage(Focus, message, code, (nint)(uint)(flags | (int)(MapVirtualKey(code, 0) << 16) | (code is >= 0x21 and <= 0x2E ? 1 << 24 : 0)
            | (message is WM_SYSKEYDOWN or WM_SYSKEYUP ? 1 << 29 : 0)));

    private static byte Code(string name) =>
        Names.TryGetValue(name, out var code) ? code
        : name.Length > 1 && name[0] is 'F' or 'f' && byte.TryParse(name[1..], out var number) ? (byte)(0x6F + number)
        : name.Length == 1 ? (byte)char.ToUpperInvariant(name[0])
        : throw new ArgumentException($"Unknown key: {name}");

    private const uint WM_KEYDOWN = 0x100, WM_KEYUP = 0x101, WM_SYSKEYDOWN = 0x104, WM_SYSKEYUP = 0x105;

    [StructLayout(LayoutKind.Sequential)]
    private struct GuiThreadInfo
    {
        public int Size, Flags;
        public nint Active, Focus, Capture, MenuOwner, MoveSize, Caret;
        public int Left, Top, Right, Bottom;
    }

    [DllImport("user32.dll")] private static extern bool GetGUIThreadInfo(uint thread, ref GuiThreadInfo info);
    [DllImport("user32.dll", EntryPoint = "PostMessageW")] private static extern bool PostMessage(nint window, uint message, nint wParam, nint lParam);
    [DllImport("user32.dll", EntryPoint = "MapVirtualKeyW")] private static extern uint MapVirtualKey(uint code, uint kind);
    [DllImport("user32.dll")] private static extern bool AttachThreadInput(uint from, uint to, bool attach);
    [DllImport("user32.dll")] private static extern bool GetKeyboardState(byte[] state);
    [DllImport("user32.dll")] private static extern bool SetKeyboardState(byte[] state);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();
}
