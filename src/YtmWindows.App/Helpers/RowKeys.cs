using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Input;
using Windows.System;
using YtmWindows.App.ViewModels;

namespace YtmWindows.App.Helpers;

/// <summary>Keys on the focused song row of a list.</summary>
public static class RowKeys
{
    /// <summary>The row that has the focus. With Ctrl or after a change of the list that is not always the selected one.</summary>
    public static object? RowOf(KeyRoutedEventArgs e) => (e.OriginalSource as SelectorItem)?.Content;

    /// <summary>
    /// Alt+Shift+arrow moves the focused row, as in every list of Windows that can be sorted by dragging. The list alone would only show it
    /// at its new place: it tells about rows that were dragged, but not about these.
    /// </summary>
    /// <param name="move">The row and by how many places; false if it stays where it is.</param>
    public static void MoveOnArrows(ListView list, Func<object, int, bool> move) => list.PreviewKeyDown += (_, e) =>
    {
        var by = e.Key switch { VirtualKey.Up => -1, VirtualKey.Down => 1, _ => 0 };
        if (by == 0 || !list.CanReorderItems || !IsDown(VirtualKey.Menu) || !IsDown(VirtualKey.Shift) || RowOf(e) is not { } row) return;
        e.Handled = true;
        if (!move(row, by)) return;
        list.SelectedItem = row;
        list.UpdateLayout();
        (list.ContainerFromItem(row) as Control)?.Focus(FocusState.Keyboard); // it may be another container now
    };

    /// <summary>Before the focused row is removed: the next one takes the focus over, or it would go to the other end of the window.</summary>
    public static void FocusNext<T>(ListView list, T row)
    {
        var at = list.Items.IndexOf(row);
        if (list.Items.Skip(at + 1).Concat(list.Items.Take(at).Reverse()).OfType<T>().FirstOrDefault() is { } next)
            (list.ContainerFromItem(next) as Control)?.Focus(FocusState.Keyboard);
    }

    private static bool IsDown(VirtualKey key) =>
        InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);

    /// <summary>
    /// Enter plays the focused row. A list marks Enter as handled itself, so a plain <c>KeyDown</c> handler never sees
    /// it; the buttons inside a row keep their own Enter.
    /// </summary>
    public static void PlayOnEnter(ListView list, Action<TrackItemViewModel> play) =>
        list.AddHandler(UIElement.KeyDownEvent, new KeyEventHandler((_, e) =>
        {
            if (e.Key != VirtualKey.Enter || e.KeyStatus.WasKeyDown) return;
            if (e.OriginalSource is not SelectorItem { Content: TrackItemViewModel item }) return;
            e.Handled = true;
            play(item);
        }), handledEventsToo: true);
}
