using System.Runtime.InteropServices;

/// <summary>
/// Lets the app that is being tested see other settings of Windows than the computer has: a contrast theme, larger text. .NET runs this before the app
/// (<c>DOTNET_STARTUP_HOOKS</c>), and it answers the questions about these settings inside this one process. The settings themselves
/// belong to the whole computer and to the person who works on it.
/// </summary>
internal static unsafe class StartupHook
{
    private const uint SPI_GETHIGHCONTRAST = 0x42, HCF_HIGHCONTRASTON = 1, HCF_AVAILABLE = 2;

    private static string? _file;
    private static delegate* unmanaged<uint, uint, void*, uint, int> _systemParametersInfo;
    private static readonly char* SchemeName = (char*)Marshal.StringToHGlobalUni("Contrast");

    public static void Initialize()
    {
        if (int.TryParse(Environment.GetEnvironmentVariable("UICHECK_TEXT"), out var size) && size > 100) EnlargeText(size);
        _file = Environment.GetEnvironmentVariable("UICHECK_CONTRAST");
        if (_file is null) return;
        var user = NativeLibrary.Load("user32.dll");
        var kernelCalls = NativeLibrary.Load("win32u.dll");
        _systemParametersInfo = (delegate* unmanaged<uint, uint, void*, uint, int>)Copy(NativeLibrary.GetExport(kernelCalls, "NtUserSystemParametersInfo"));
        Replace(NativeLibrary.GetExport(kernelCalls, "NtUserSystemParametersInfo"), (delegate* unmanaged<uint, uint, void*, uint, int>)&SystemParametersInfo);
        Replace(NativeLibrary.GetExport(user, "GetSysColor"), (delegate* unmanaged<int, uint>)&GetSysColor);
    }

    /// <summary>
    /// The text size of Windows is a value in the registry of the user. This process gets a registry of its own instead, from a file, with
    /// nothing in it but that value.
    /// </summary>
    private static void EnlargeText(int percent)
    {
        var file = Path.Combine(Path.GetTempPath(), $"uicheck-{Environment.ProcessId}.dat");
        if (RegLoadAppKey(file, out var own, 0xF003F, 0, 0) != 0) throw new InvalidOperationException("No registry for the text size");
        RegCreateKey(own, @"Software\Microsoft\Accessibility", out var key);
        RegSetValue(key, "TextScaleFactor", 0, 4, ref percent, 4);
        RegCloseKey(key);
        if (RegOverridePredefKey(unchecked((nint)(int)0x80000001), own) != 0) throw new InvalidOperationException("The registry cannot be replaced");
    }

    [DllImport("advapi32.dll", EntryPoint = "RegLoadAppKeyW", CharSet = CharSet.Unicode)]
    private static extern int RegLoadAppKey(string file, out nint key, int access, int options, int reserved);
    [DllImport("advapi32.dll", EntryPoint = "RegCreateKeyW", CharSet = CharSet.Unicode)] private static extern int RegCreateKey(nint key, string name, out nint result);
    [DllImport("advapi32.dll", EntryPoint = "RegSetValueExW", CharSet = CharSet.Unicode)]
    private static extern int RegSetValue(nint key, string name, int reserved, int kind, ref int value, int size);
    [DllImport("advapi32.dll")] private static extern int RegOverridePredefKey(nint key, nint other);
    [DllImport("advapi32.dll")] private static extern int RegCloseKey(nint key);

    /// <summary>Name of the theme in the file right now; it may change while the app runs. Null while it is off.</summary>
    private static uint[]? Theme()
    {
        string name;
        try { name = File.ReadAllText(_file!).Trim(); }
        catch (IOException) { return null; }
        return name switch
        {
            // Window, text, link, disabled text, selected text and fill, text and fill of buttons, as Windows 11 has them
            "Aquatic" => [0x202020, 0xFFFFFF, 0x75E9FC, 0xA6A6A6, 0x263B50, 0x8EE3F0, 0xFFFFFF, 0x202020],
            "Desert" => [0xFFFAEF, 0x3D3D3D, 0x1C5E75, 0x676767, 0xFFF5E3, 0x903909, 0x202020, 0xFFFAEF],
            "Dusk" => [0x2D3236, 0xFFFFFF, 0x70EBDE, 0xA6A6A6, 0x212D3B, 0xA1BFDE, 0xB6F6F0, 0x2D3236],
            "NightSky" => [0x000000, 0xFFFFFF, 0x8080FF, 0xA6A6A6, 0x2B2B2B, 0xD6B4FD, 0xFFEE32, 0x000000],
            _ => null,
        };
    }

    [UnmanagedCallersOnly]
    private static int SystemParametersInfo(uint action, uint number, void* value, uint flags)
    {
        if (action != SPI_GETHIGHCONTRAST) return _systemParametersInfo(action, number, value, flags);
        var on = Theme() is not null;
        // HIGHCONTRAST: size, flags, name of the theme
        ((uint*)value)[1] = HCF_AVAILABLE | (on ? HCF_HIGHCONTRASTON : 0);
        ((char**)value)[1] = SchemeName;
        return 1;
    }

    [UnmanagedCallersOnly]
    private static uint GetSysColor(int index)
    {
        var theme = Theme() ?? [0xFFFFFF, 0x000000, 0x0066CC, 0x6D6D6D, 0xFFFFFF, 0x0078D4, 0x000000, 0xF0F0F0];
        var rgb = theme[index switch
        {
            26 => 2, // COLOR_HOTLIGHT
            17 => 3, // COLOR_GRAYTEXT
            14 => 4, // COLOR_HIGHLIGHTTEXT
            13 => 5, // COLOR_HIGHLIGHT
            18 => 6, // COLOR_BTNTEXT
            15 => 7, // COLOR_BTNFACE
            7 or 8 or 9 or 6 or 10 or 11 => 1, // texts and frames
            _ => 0,
        }];
        return (rgb & 0xFF) << 16 | rgb & 0xFF00 | rgb >> 16;
    }

    /// <summary>A function of win32u.dll is a few bytes that hand over to Windows, so a copy of it works anywhere.</summary>
    private static void* Copy(nint function)
    {
        var copy = VirtualAlloc(0, 32, 0x3000, 0x40);
        Buffer.MemoryCopy((void*)function, copy, 32, 32);
        return copy;
    }

    /// <summary>The function begins with a jump to ours from now on: jmp [rip+0], and the address behind it.</summary>
    private static void Replace(nint function, void* ours)
    {
        VirtualProtect((void*)function, 14, 0x40, out var before);
        *(ushort*)function = 0x25FF;
        *(uint*)(function + 2) = 0;
        *(void**)(function + 6) = ours;
        VirtualProtect((void*)function, 14, before, out _);
    }

    [DllImport("kernel32.dll")] private static extern void* VirtualAlloc(nint address, nuint size, uint kind, uint protection);
    [DllImport("kernel32.dll")] private static extern bool VirtualProtect(void* address, nuint size, uint protection, out uint before);
}
