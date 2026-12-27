using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Automation;
using System.Windows.Media.Imaging;

/// <summary>One copy of the app in demo mode, seen the way a screen reader sees it.</summary>
internal sealed class AppCopy : IDisposable
{
    private readonly Process _process;
    private readonly string _picture, _contrast;
    public Keyboard Keyboard { get; }

    public AppCopy(string exe, string demo, string folder, string design, string language, string contrast, string text, IEnumerable<string> variables)
    {
        var data = Path.Combine(folder, "data");
        if (Directory.Exists(data)) Directory.Delete(data, true);
        Directory.CreateDirectory(data);
        File.WriteAllText(Path.Combine(data, "settings.json"),
            $$"""{"Design":"{{design}}","UiLanguage":"{{language}}","Volume":0,"AutoUpdate":false,"ReportPlayback":false}""");
        _picture = Path.Combine(folder, "now.png");
        File.Delete(_picture);
        var start = new ProcessStartInfo(exe) { UseShellExecute = false };
        start.Environment["YTM_DEMO"] = demo;
        start.Environment["YTM_DATA_DIR"] = data;
        start.Environment["YTM_SNAPSHOT"] = _picture;
        foreach (var variable in variables)
        {
            var parts = variable.Split('=', 2);
            start.Environment[parts[0]] = parts[1];
        }
        _contrast = Path.Combine(folder, "contrast.txt");
        File.WriteAllText(_contrast, contrast);
        start.Environment["UICHECK_CONTRAST"] = _contrast;
        start.Environment["UICHECK_TEXT"] = text;
        start.Environment["DOTNET_STARTUP_HOOKS"] = Path.Combine(AppContext.BaseDirectory, "Pretend.dll");
        _process = Process.Start(start)!;
        for (var i = 0; i < 200 && Windows().Count == 0; i++) Pause(50);
        Keyboard = new Keyboard(GetWindowThreadProcessId(Windows()[0], out _));
    }

    public bool HasEnded => _process.HasExited;

    public void Pause(int milliseconds)
    {
        if (_process.WaitForExit(milliseconds)) throw new InvalidOperationException($"The app has ended with {_process.ExitCode:X8}");
    }

    /// <summary>Visible windows of the app, the one opened last first.</summary>
    public List<nint> Windows()
    {
        var found = new List<nint>();
        EnumWindows((window, _) =>
        {
            GetWindowThreadProcessId(window, out var process);
            if (process == _process.Id && IsWindowVisible(window) && ClassOf(window) is var name
                && (name.StartsWith("WinUIDesktop", StringComparison.Ordinal) || name.StartsWith("HwndWrapper", StringComparison.Ordinal) // the installer
                    || name.Contains("PopupWindowSiteBridge", StringComparison.Ordinal))) found.Add(window);
            return true;
        }, 0);
        return found;
    }

    public void Resize(int width, int height)
    {
        var window = Windows()[^1];
        var scale = GetDpiForWindow(window) / 96.0;
        SetWindowPos(window, 0, 0, 0, (int)(width * scale), (int)(height * scale), 0x16); // no move, no other order, no activation
    }

    /// <summary>As if somebody chose another contrast theme in the settings of Windows. Only the windows of this copy hear of it.</summary>
    public void SetContrast(string theme)
    {
        File.WriteAllText(_contrast, theme);
        foreach (var window in Windows())
        {
            PostMessage(window, WM_SYSCOLORCHANGE, 0, 0);
            PostMessage(window, WM_SETTINGCHANGE, SPI_SETHIGHCONTRAST, 0);
            PostMessage(window, WM_THEMECHANGED, 0, 0);
        }
    }

    private const uint WM_SYSCOLORCHANGE = 0x15, WM_SETTINGCHANGE = 0x1A, WM_THEMECHANGED = 0x31A;
    private const nint SPI_SETHIGHCONTRAST = 0x43;

    /// <summary>On the desktop of the user (<c>--here</c>): the app keeps its windows out of sight there and takes no keys.</summary>
    private readonly bool _isCloaked = Desktop.IsOfUser;

    private static List<nint> Contents(nint window)
    {
        var found = new List<nint>();
        EnumChildWindows(window, (child, _) =>
        {
            if (ClassOf(child).Contains("SiteBridge", StringComparison.Ordinal)) found.Add(child);
            return true;
        }, 0);
        return found;
    }

    /// <summary>Everything a screen reader can get to, in all windows of the app.</summary>
    public List<Item> Items()
    {
        var request = new CacheRequest { TreeScope = TreeScope.Element, TreeFilter = Automation.ControlViewCondition };
        foreach (var property in new[]
                 {
                     AutomationElement.NameProperty, AutomationElement.ControlTypeProperty, AutomationElement.AutomationIdProperty,
                     AutomationElement.BoundingRectangleProperty, AutomationElement.IsKeyboardFocusableProperty,
                     AutomationElement.HasKeyboardFocusProperty, AutomationElement.IsOffscreenProperty, AutomationElement.IsEnabledProperty,
                     AutomationElement.ClassNameProperty, AutomationElement.HelpTextProperty, AutomationElement.LocalizedControlTypeProperty,
                     AutomationElement.ItemStatusProperty, TogglePattern.ToggleStateProperty, SelectionItemPattern.IsSelectedProperty,
                     ExpandCollapsePattern.ExpandCollapseStateProperty, RangeValuePattern.ValueProperty, ValuePattern.ValueProperty,
                 }) request.Add(property);
        foreach (var pattern in new[]
                 {
                     TogglePattern.Pattern, SelectionItemPattern.Pattern, ExpandCollapsePattern.Pattern, RangeValuePattern.Pattern,
                     ValuePattern.Pattern, InvokePattern.Pattern,
                 }) request.Add(pattern);
        var items = new List<Item>();
        foreach (var window in Windows())
        {
            for (var i = 0; i < 3; i++)
            {
                try
                {
                    using (request.Activate())
                    {
                        // A cloaked window shows nothing to screen readers, the XAML content inside does
                        foreach (var part in _isCloaked ? Contents(window) : [window])
                            items.AddRange(AutomationElement.FromHandle(part).FindAll(TreeScope.Descendants, Automation.ControlViewCondition)
                                .Cast<AutomationElement>().Select(e => new Item(e)));
                    }
                    break;
                }
                catch (Exception e) when (e is ElementNotAvailableException or COMException or ArgumentException) { Pause(20); } // a part of it has just gone
            }
        }
        return items;
    }

    public Item? Focused()
    {
        for (var i = 0; i < 4; i++) // the page may just be changing
        {
            try
            {
                if (Items().LastOrDefault(i => i.Element.Cached.HasKeyboardFocus && i.Type is not ("window" or "pane")) is { } item) return item;
            }
            catch (Exception e) when (e is COMException or ElementNotAvailableException) { }
            Pause(60);
        }
        return null;
    }

    /// <summary>The picture the app saves of itself, one that was begun after now.</summary>
    /// <param name="part"><c>mini</c> or <c>tray</c> for the window of that name instead of the main one.</param>
    public void Shoot(string file, string part = "")
    {
        if (part.Length > 0)
        {
            Pause(1200); // these come after the main window
            File.Copy(Path.ChangeExtension(_picture, null) + $"-{part}.png", file, true);
            return;
        }
        var now = DateTime.UtcNow;
        for (var seen = 0; seen < 2;) // the first one may show the moment before
        {
            Pause(30);
            if (!File.Exists(_picture) || File.GetLastWriteTimeUtc(_picture) <= now) continue;
            now = File.GetLastWriteTimeUtc(_picture);
            seen++;
        }
        for (var i = 0; ; i++)
        {
            try
            {
                Crop(File.ReadAllBytes(_picture), file);
                return;
            }
            catch (IOException) when (i < 20) { Pause(30); }
        }
    }

    /// <summary>What sticks out of the window, like the end of a shelf, makes the picture larger than the window.</summary>
    private void Crop(byte[] picture, string file)
    {
        var frame = BitmapFrame.Create(new MemoryStream(picture), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        GetClientRect(Windows()[^1], out var size);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(new CroppedBitmap(frame,
            new System.Windows.Int32Rect(0, 0, Math.Min(size.Right, frame.PixelWidth), Math.Min(size.Bottom, frame.PixelHeight)))));
        using var stream = File.Create(file);
        encoder.Save(stream);
    }

    public void Dispose()
    {
        if (!_process.HasExited) _process.Kill();
        _process.WaitForExit();
        foreach (var file in Directory.GetFiles(Path.GetTempPath(), $"uicheck-{_process.Id}.dat*")) File.Delete(file); // see StartupHook
    }

    private static string ClassOf(nint window)
    {
        var name = new StringBuilder(128);
        GetClassName(window, name, name.Capacity);
        return name.ToString();
    }

    private struct Rect
    {
        public int Left, Top, Right, Bottom;
    }

    private delegate bool Found(nint window, nint unused);
    [DllImport("user32.dll")] private static extern bool EnumWindows(Found found, nint unused);
    [DllImport("user32.dll")] private static extern bool EnumChildWindows(nint parent, Found found, nint unused);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out int process);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll", EntryPoint = "GetClassNameW", CharSet = CharSet.Unicode)] private static extern int GetClassName(nint window, StringBuilder name, int length);
    [DllImport("user32.dll", EntryPoint = "PostMessageW")] private static extern bool PostMessage(nint window, uint message, nint wParam, nint lParam);
    [DllImport("user32.dll")] private static extern bool GetClientRect(nint window, out Rect rect);
    [DllImport("user32.dll")] private static extern uint GetDpiForWindow(nint window);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);
}

/// <summary>A control as it was when the list was made.</summary>
internal sealed class Item(AutomationElement element)
{
    public AutomationElement Element => element;
    public string Name => element.Cached.Name ?? "";
    public string Id => element.Cached.AutomationId;
    public string Type => element.Cached.ControlType?.ProgrammaticName["ControlType.".Length..].ToLowerInvariant() ?? "?";
    public bool IsFocusable => element.Cached.IsKeyboardFocusable && element.Cached.IsEnabled;
    public System.Windows.Rect Place => element.Cached.BoundingRectangle;

    /// <summary>What is wrong with the way a screen reader says it; null if nothing is.</summary>
    public string? Problem =>
        Type is "button" or "listitem" or "slider" or "edit" or "combobox" or "checkbox" or "radiobutton" or "hyperlink" or "menuitem" or "tabitem" or "splitbutton"
            or "image" or "custom" || IsFocusable
            ? string.IsNullOrWhiteSpace(Name) ? IsInside ? null : "has no name"
                : Name.StartsWith("YtmWindows.", StringComparison.Ordinal) || Name.StartsWith("Microsoft.", StringComparison.Ordinal) ? "is read as the name of a class"
                : Name.All(c => c is >= '\uE000' and <= '\uF8FF') ? "is read as a symbol" : null
            : Name.Length > 0 && Name.All(c => c is >= '\uE000' and <= '\uF8FF') ? "is read as a symbol" : null;

    /// <summary>Parts of the controls of Windows, which speak for themselves.</summary>
    private bool IsInside => element.Cached.ClassName is "ScrollViewer" or "Popup" or "ScrollBar" or "RepeatButton" or "Thumb" or "ItemsRepeater";

    /// <summary>The same control in two lists.</summary>
    public string Key => string.Join('.', element.GetRuntimeId());

    public string State
    {
        get
        {
            var states = new List<string>();
            if (element.TryGetCachedPattern(TogglePattern.Pattern, out var toggle)) states.Add(((TogglePattern)toggle).Cached.ToggleState.ToString());
            if (element.TryGetCachedPattern(SelectionItemPattern.Pattern, out var selection) && ((SelectionItemPattern)selection).Cached.IsSelected) states.Add("selected");
            if (element.TryGetCachedPattern(ExpandCollapsePattern.Pattern, out var expand) && ((ExpandCollapsePattern)expand).Cached.ExpandCollapseState is var e
                && e != ExpandCollapseState.LeafNode) states.Add(e.ToString());
            if (element.TryGetCachedPattern(RangeValuePattern.Pattern, out var range)) states.Add(((RangeValuePattern)range).Cached.Value.ToString("0.#"));
            if (element.TryGetCachedPattern(ValuePattern.Pattern, out var value) && ((ValuePattern)value).Cached.Value is { Length: > 0 } text) states.Add($"\"{text}\"");
            if (!element.Cached.IsEnabled) states.Add("disabled");
            if (element.Cached.HelpText is { Length: > 0 } help) states.Add($"help: {help}");
            if (element.Cached.ItemStatus is { Length: > 0 } status) states.Add($"status: {status}");
            return string.Join(", ", states);
        }
    }

    public override string ToString() =>
        $"{Type} \"{Name.ReplaceLineEndings(" ")}\"{(Id.Length > 0 ? $" #{Id}" : "")}{(State.Length > 0 ? $" ({State})" : "")}"
        + (Place.IsEmpty ? " nowhere" : $" [{Place.X:0},{Place.Y:0} {Place.Width:0}x{Place.Height:0}]");
}
