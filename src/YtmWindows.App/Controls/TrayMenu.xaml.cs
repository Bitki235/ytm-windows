using System.ComponentModel;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using YtmWindows.App.Helpers;
using YtmWindows.App.Services;
using YtmWindows.App.Views;

namespace YtmWindows.App.Controls;

/// <summary>
/// Menu of the symbol in the notification area (<see cref="TrayWindow"/>): the song with its buttons, and the ways to window,
/// miniplayer and out. A new one each time, so it always has the current design.
/// </summary>
public sealed partial class TrayMenu : UserControl
{
    public PlaybackService Player { get; } = App.Services.GetRequiredService<PlaybackService>();

    public TrayMenu()
    {
        InitializeComponent();
        AutomationProperties.SetName(OpenEntry, OpenText.Text);
        AutomationProperties.SetName(MiniEntry, MiniText.Text);
        AutomationProperties.SetName(QuitEntry, QuitText.Text);
        MiniEntry.IsEnabled = ShellPage.Current is not null; // nothing to control before the sign-in
        Song.Height += (Ui.TextScale - 1) * 28; // title and artist above the buttons, 16 and 13 high
        Update();
        Loaded += (_, _) => Player.PropertyChanged += OnPlayerChanged;
        Unloaded += (_, _) => Player.PropertyChanged -= OnPlayerChanged;
    }

    /// <summary>What the keyboard starts at: play or pause, or the way to the window while there is nothing to play.</summary>
    public Control First => Player.HasTrack ? PlayButton : OpenEntry;

    /// <summary>An entry was chosen: close the menu, then do this. The buttons of the song leave it open.</summary>
    public event EventHandler<Action>? Chosen;

    private void OnPlayerChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(PlaybackService.Current) or nameof(PlaybackService.IsPlaying)) Update();
    }

    private void Update()
    {
        Cover.Source = Ui.SquareCover(Player.Current?.Thumbnails, 96);
        var name = Loc.Get(Player.IsPlaying ? "Taskbar.Pause" : "Taskbar.Play");
        if (AutomationProperties.GetName(PlayButton) == name) return;
        AutomationProperties.SetName(PlayButton, name);
        ToolTipService.SetToolTip(PlayButton, name);
    }

    private void Previous_Click(object sender, RoutedEventArgs e) => Player.Previous();
    private void PlayPause_Click(object sender, RoutedEventArgs e) => Player.TogglePlayPause();
    private void Next_Click(object sender, RoutedEventArgs e) => Player.Next();

    private void Open_Click(object sender, RoutedEventArgs e) => Chosen?.Invoke(this, App.MainWindow.BringToFront);
    private void Mini_Click(object sender, RoutedEventArgs e) => Chosen?.Invoke(this, MiniPlayerWindow.Open);
    private void Quit_Click(object sender, RoutedEventArgs e) => Chosen?.Invoke(this, App.MainWindow.Quit);
}
