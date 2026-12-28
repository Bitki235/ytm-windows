using System.Runtime.CompilerServices;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Navigation;

namespace YtmWindows.App.Helpers;

/// <summary>
/// Takes the keyboard along when the page changes. XAML gives the focus to the first button of the window as soon as the old page is
/// gone, so whoever opens an album with Enter would have to go through the whole side bar to get to its songs. Here the focus waits
/// for the new page, and on the way back it returns to where that page was left. Nothing of this happens after a click with the mouse.
/// </summary>
public sealed class PageFocus
{
    private static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(50), Patience = TimeSpan.FromSeconds(10);

    private readonly Frame _frame;
    private readonly DispatcherQueueTimer _timer;
    private readonly ConditionalWeakTable<object, Place> _left = [];
    private bool _goes, _back;
    private long _since;

    public PageFocus(Frame frame)
    {
        _frame = frame;
        _timer = frame.DispatcherQueue.CreateTimer();
        _timer.Interval = Interval;
        _timer.Tick += (_, _) => Look();
        frame.Navigating += OnNavigating;
        frame.Navigated += OnNavigated;
    }

    public void Stop()
    {
        _timer.Stop();
        _frame.IsTabStop = false;
    }

    private DependencyObject? Focused => _frame.XamlRoot is { } root ? FocusManager.GetFocusedElement(root) as DependencyObject : null;

    private void OnNavigating(object sender, NavigatingCancelEventArgs e)
    {
        _goes = false;
        if (FocusFrame.IsByPointer || Focused is not { } focused || !Contains(_frame, focused)) return;
        _goes = true;
        if (_frame.Content is { } page && focused != _frame) _left.AddOrUpdate(page, new Place(focused));
    }

    private void OnNavigated(object sender, NavigationEventArgs e)
    {
        if (!_goes) return;
        _back = e.NavigationMode == NavigationMode.Back;
        // It stays with the page meanwhile, not at the other end of the window
        _frame.IsTabStop = true;
        _frame.Focus(FocusState.Programmatic);
        _since = Environment.TickCount64;
        _timer.Start();
    }

    private void Look()
    {
        // The user has gone on alone, or there is nothing to come
        if (Focused is { } now && now != _frame && Contains(_frame.XamlRoot?.Content as DependencyObject, now)
            || Environment.TickCount64 - _since > Patience.TotalMilliseconds)
        {
            Stop();
            return;
        }
        if (_frame.Content is not FrameworkElement { IsLoaded: true } page) return;
        var late = Environment.TickCount64 - _since > 1000; // what it was left at may be gone
        if (_back && !late && _left.TryGetValue(page, out var left))
        {
            if (Give(left.Find())) Stop();
        }
        else if (Give(FocusManager.FindFirstFocusableElement(page))) Stop();
    }

    /// <summary>For anything that can have the focus: links in a text are no controls.</summary>
    public static bool Give(DependencyObject? target, FocusState state = FocusState.Programmatic) => target switch
    {
        Control control => control.Focus(state),
        Hyperlink link => link.Focus(state),
        _ => false,
    };

    /// <summary>Lists make new rows when their page comes back, so of those only the item counts.</summary>
    private sealed class Place
    {
        private readonly WeakReference<DependencyObject> _element;
        private readonly WeakReference<ItemsControl>? _list;
        private readonly object? _item;

        public Place(DependencyObject focused)
        {
            _element = new(focused);
            if (focused is not SelectorItem row || ItemsControl.ItemsControlFromItemContainer(row) is not { } list) return;
            _list = new(list);
            _item = list.ItemFromContainer(row);
        }

        public DependencyObject? Find() =>
            _list is null ? _element.TryGetTarget(out var element) ? element : null
            : _list.TryGetTarget(out var list) ? list.ContainerFromItem(_item) : null;
    }

    public static bool Contains(DependencyObject? above, DependencyObject? below)
    {
        for (; below is not null; below = VisualTreeHelper.GetParent(below))
            if (below == above) return true;
        return false;
    }
}
