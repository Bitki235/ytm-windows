using System.ComponentModel;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using YtmWindows.App.Controls;
using YtmWindows.App.Helpers;
using YtmWindows.App.Services;
using YtmWindows.Core.Demo;
using YtmWindows.Core.Settings;
using YtmWindows.Core.Tray;

namespace YtmWindows.App;

/// <summary>
/// The app in the notification area: symbol, its menu and the hint of the first time. The symbol is there as long as the setting is
/// on, not only while the window is hidden: closing no longer ends the app then, so "Quit" needs a place that is always there, and
/// a symbol the user has pulled out of the overflow of Windows 11 stays where it was put.
/// </summary>
public sealed class Tray : IDisposable
{
    public const string AppName = "YTM for Windows";

    private readonly MainWindow _main;
    private readonly PlaybackService _playback;
    private readonly SettingsStore _settings;
    private readonly TrayIcon _icon;
    private TrayWindow? _window; // made for the first menu

    public Tray(MainWindow main, PlaybackService playback, SettingsStore settings)
    {
        _main = main;
        _playback = playback;
        _settings = settings;
        _icon = new TrayIcon(Win32Interop.GetWindowFromWindowId(main.AppWindow.Id));
        _icon.Chosen += () =>
        {
            Dismiss();
            _main.BringToFront();
        };
        _icon.MenuWanted += OpenMenu;
        playback.PropertyChanged += OnPlaybackChanged;
        settings.Changed += OnSettingsChanged;
        UpdateText();
        if (settings.Current.KeepInTray) _icon.Show();
        DevSnapshot.Tray = () => _window?.Shown;
        if (DemoMode.Tray is { } demo) StartDemo(demo);
    }

    private DispatcherQueueTimer? _demo;

    private void StartDemo(string what)
    {
        _demo = _main.DispatcherQueue.CreateTimer();
        _demo.Interval = TimeSpan.FromSeconds(3);
        _demo.IsRepeating = false;
        _demo.Tick += (_, _) =>
        {
            if (what == "menu") OpenMenu(_icon.Place);
            else if (what == "hint") ShowHint();
            else _main.HideWindow();
        };
        _demo.Start();
    }

    /// <summary>Closing the window hides it. False also if Windows does not show the symbol: then nothing would lead back.</summary>
    public bool KeepsRunning => _settings.Current.KeepInTray && _icon.Show();

    private void OnSettingsChanged(AppSettings s) => _main.DispatcherQueue.TryEnqueue(() =>
    {
        if (_main.IsClosed) return;
        if (_settings.Current.KeepInTray)
        {
            _icon.Show();
            return;
        }
        Dismiss();
        _icon.Hide();
        if (_main.IsHidden) _main.BringToFront();
    });

    private void OnPlaybackChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PlaybackService.Current)) UpdateText();
    }

    private void UpdateText() => _icon.Text = TrayText.For(_playback.Current, AppName);

    private TrayWindow Window
    {
        get
        {
            if (_window is not null) return _window;
            _window = new TrayWindow();
            _window.Escaped += _icon.Focus;
            return _window;
        }
    }

    private void OpenMenu(PixelRect icon)
    {
        var menu = new TrayMenu();
        menu.Chosen += (_, action) =>
        {
            Dismiss();
            // Not in the middle of the click: the window with the button goes with it
            _main.DispatcherQueue.TryEnqueue(() =>
            {
                if (!_main.IsClosed) action();
            });
        };
        Window.Open(menu, menu.First, icon, _icon.Text.Replace("\n", ", "));
    }

    /// <summary>The window has gone here for the first time.</summary>
    public void ShowHintOnce()
    {
        if (_settings.Current.TrayHintShown) return;
        _settings.Update(s => s with { TrayHintShown = true });
        ShowHint();
    }

    private void ShowHint()
    {
        var hint = new TrayHint(_playback.IsPlaying);
        hint.Done += (_, _) => Dismiss();
        Window.Open(hint, hint.First, _icon.Place, hint.Title, stays: true);
    }

    public void Dismiss() => _window?.Dismiss();

    public void Dispose()
    {
        _playback.PropertyChanged -= OnPlaybackChanged;
        _settings.Changed -= OnSettingsChanged;
        _demo?.Stop();
        _icon.Dispose();
        // The app ends with its last window, and this one counts, too
        Dismiss();
        _window?.Close();
        _window = null;
    }
}
