using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using YtmWindows.App.Helpers;

namespace YtmWindows.App.Controls;

/// <summary>
/// Says once where the app is after its window was closed, right beside the symbol. Goes by itself after a while, but not under the
/// pointer.
/// </summary>
public sealed partial class TrayHint : UserControl
{
    private static readonly TimeSpan Time = TimeSpan.FromSeconds(20);

    private readonly DispatcherQueueTimer _timer;

    public TrayHint(bool isPlaying)
    {
        InitializeComponent();
        Heading.Text = Title = Loc.Get(isPlaying ? "TrayHint_Playing" : "TrayHint_Title");
        AutomationProperties.SetHelpText(OkButton, Body.Text); // read together with the button, which has the focus
        _timer = DispatcherQueue.CreateTimer();
        _timer.Interval = Time;
        _timer.IsRepeating = false;
        _timer.Tick += (_, _) => Done?.Invoke(this, EventArgs.Empty);
        Loaded += (_, _) => _timer.Start();
        Unloaded += (_, _) => _timer.Stop();
        PointerEntered += (_, _) => _timer.Stop();
        PointerExited += (_, _) => _timer.Start();
    }

    public string Title { get; }
    public Control First => OkButton;

    public event EventHandler? Done;

    private void Ok_Click(object sender, RoutedEventArgs e) => Done?.Invoke(this, EventArgs.Empty);
}
