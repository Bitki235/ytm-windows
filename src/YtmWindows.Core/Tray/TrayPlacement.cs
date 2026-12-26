namespace YtmWindows.Core.Tray;

/// <summary>A rectangle in pixels of the screen; monitors left of or above the main one have negative numbers.</summary>
public readonly record struct PixelRect(int Left, int Top, int Right, int Bottom)
{
    public int Width => Right - Left;
    public int Height => Bottom - Top;
    public int CenterX => Left + Width / 2;
    public int CenterY => Top + Height / 2;

    public bool Contains(int x, int y) => x >= Left && x < Right && y >= Top && y < Bottom;
}

/// <summary>Edge of the screen with the taskbar. What opens there comes from this side.</summary>
public enum ScreenEdge { Bottom, Top, Left, Right }

/// <summary>Finds the place for the menu of the symbol in the notification area: beside the symbol, over everything but the taskbar.</summary>
public static class TrayPlacement
{
    /// <param name="icon">The symbol, or the arrow that hides it.</param>
    /// <param name="monitor">The whole monitor with the symbol.</param>
    /// <param name="workArea">The same without the taskbar. A taskbar that hides itself takes nothing away.</param>
    /// <param name="width">Of the menu, in pixels of this monitor.</param>
    /// <param name="height">As <paramref name="width"/>.</param>
    /// <param name="gap">Between the menu and the taskbar, and the least one to the other edges.</param>
    public static (int X, int Y, ScreenEdge From) Place(PixelRect icon, PixelRect monitor, PixelRect workArea, int width, int height, int gap)
    {
        var edge = EdgeOf(icon, monitor, workArea);
        // In the box that Windows 11 opens for hidden symbols the icon lies above the taskbar: then beside the icon
        var (x, y) = edge switch
        {
            ScreenEdge.Top => (icon.CenterX - width / 2, Math.Max(icon.Bottom, workArea.Top) + gap),
            ScreenEdge.Left => (Math.Max(icon.Right, workArea.Left) + gap, icon.CenterY - height / 2),
            ScreenEdge.Right => (Math.Min(icon.Left, workArea.Right) - gap - width, icon.CenterY - height / 2),
            _ => (icon.CenterX - width / 2, Math.Min(icon.Top, workArea.Bottom) - gap - height),
        };
        return (Keep(x, width, workArea.Left, workArea.Right, gap), Keep(y, height, workArea.Top, workArea.Bottom, gap), edge);
    }

    private static ScreenEdge EdgeOf(PixelRect icon, PixelRect monitor, PixelRect workArea)
    {
        // The taskbar is where the work area ends earlier. Other bars may take away room as well, so the thickest one counts that
        // has the symbol on its side
        var taken = new[]
        {
            (Edge: ScreenEdge.Bottom, Room: monitor.Bottom - workArea.Bottom, Away: monitor.Bottom - icon.CenterY),
            (Edge: ScreenEdge.Top, Room: workArea.Top - monitor.Top, Away: icon.CenterY - monitor.Top),
            (Edge: ScreenEdge.Left, Room: workArea.Left - monitor.Left, Away: icon.CenterX - monitor.Left),
            (Edge: ScreenEdge.Right, Room: monitor.Right - workArea.Right, Away: monitor.Right - icon.CenterX),
        };
        var inside = taken.Where(t => t.Room > 0 && t.Away <= t.Room).ToArray();
        if (inside.Length > 0) return inside.MinBy(t => t.Away).Edge;
        var bars = taken.Where(t => t.Room > 0).ToArray();
        return (bars.Length > 0 ? bars : taken).MinBy(t => t.Away).Edge;
    }

    /// <summary>A menu that is larger than the screen keeps its beginning.</summary>
    private static int Keep(int at, int size, int from, int to, int gap) => Math.Max(from + gap, Math.Min(at, to - gap - size));
}
