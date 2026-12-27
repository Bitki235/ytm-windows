using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using YtmWindows.App.Styles;
using YtmWindows.Core;
using YtmWindows.Core.Demo;
using YtmWindows.Core.Settings;

namespace YtmWindows.App.Helpers;

/// <summary>
/// Loads the chosen design into the app resources. A design is one file in Styles/Designs with colours, corners, fonts
/// and the measures of the frame; Styles/Theme.xaml and Styles/Templates.xaml build the control styles from it. Styles/Contrast
/// stands between them: with a contrast theme of Windows it replaces the colours of any design.
/// </summary>
public static class Designs
{
    private static ResourceDictionary[] _loaded = [];
    private static LivePalette? _palette;
    private static int _coverRequest;

    /// <summary>
    /// Everything in here is resolved while XAML loads, so elements that already exist keep the old look: after a change
    /// the shell has to be built again (<see cref="MainWindow.ApplyDesign"/>).
    /// </summary>
    public static void Load(AppDesign design)
    {
        LoadedFor = Wanted;
        var merged = Application.Current.Resources.MergedDictionaries;
        // The new files go on top and the old ones leave at the end: controls on screen look up resources in between, and a
        // key that is missing for a moment ends the app
        var before = _loaded;
        // One after the other: each file looks up its StaticResources in the ones that are already there, also those in
        // its templates
        var values = Add(new ResourceDictionary { Source = new Uri($"ms-appx:///Styles/Designs/{design}.xaml") });
        var contrast = Add(new ResourceDictionary { Source = new Uri($"ms-appx:///Styles/Contrast/{(Contrast.IsOn ? "On" : "Off")}.xaml") });
        var theme = Add(new ResourceDictionary { Source = new Uri("ms-appx:///Styles/Theme.xaml") });
        _loaded = [values, contrast, theme];
        if (DemoMode.IsWindows10)
        {
            var symbols = new FontFamily("Segoe MDL2 Assets");
            _loaded = [.. _loaded, Add(new ResourceDictionary
            {
                ["SymbolThemeFontFamily"] = symbols,
                [typeof(FontIcon)] = new Style(typeof(FontIcon)) { Setters = { new Setter(FontIcon.FontFamilyProperty, symbols) } },
                ["YtmTextFont"] = OldFont("YtmTextFont"),
                ["YtmHeadingFont"] = OldFont("YtmHeadingFont"),
            })];
        }
        if (Ui.TextScale is > 1 and var text)
        {
            // The labels of the side bar need more room; it does not take as much as they would like, the page needs some, too
            _loaded = [.. _loaded, Add(new ResourceDictionary
            {
                ["YtmSideBarWidth"] = Get<double>("YtmSideBarWidth") * (1 + (text - 1) * 0.2),
                ["YtmSideBarMiniWidth"] = Get<double>("YtmSideBarMiniWidth") * (1 + (text - 1) * 0.6),
            })];
        }
        // Styles and templates of one design only; they replace those with the same key
        ResourceDictionary? own = design switch
        {
            AppDesign.Islands => new IslandsStyles(),
            AppDesign.Apple => new AppleStyles(),
            _ => null,
        };
        if (own is not null) _loaded = [.. _loaded, Add(own)];
        // Read last, so that the shared templates find the styles of the design, but behind them in the search order
        var templates = new Templates();
        merged.Insert(merged.IndexOf(theme) + 1, templates);
        _loaded = [.. _loaded, templates];
        foreach (var old in before) merged.Remove(old);
        _coverRequest++;
        _palette = null;
        if (!Get<bool>("YtmColorsFromCover")) return;
        _palette = new LivePalette(values, _loaded);
        _loaded = [.. _loaded, Add(_palette.Values)];

        ResourceDictionary Add(ResourceDictionary dictionary)
        {
            merged.Add(dictionary);
            return dictionary;
        }
    }

    /// <summary>
    /// What Windows asks for beyond the design: the contrast theme and the text size. A page that was loaded for another one has to be
    /// built again.
    /// </summary>
    public static string Wanted => $"{Contrast.Current} {Ui.TextScale}";

    /// <summary><see cref="Wanted"/> when the design was loaded.</summary>
    public static string LoadedFor { get; private set; } = "";

    /// <summary>Segoe UI Variable only comes with Windows 11; the next one in the list takes over.</summary>
    private static FontFamily OldFont(string key) => new(Get<FontFamily>(key).Source.Split(',')[^1]);

    /// <summary>Colours the app after a cover, if the design wants that. Without one it shows the colours of the design.</summary>
    public static async Task FollowCoverAsync(string? url)
    {
        var request = ++_coverRequest;
        if (_palette is not { } palette) return;
        byte[]? pixels = null;
        try { if (!string.IsNullOrEmpty(url)) pixels = await CoverPixels.LoadAsync(url); }
        catch (Exception ex) { Log.Error("Cover colours not available", ex); }
        if (request == _coverRequest) palette.Show(pixels is null ? null : CoverPalette.FromPixels(pixels));
    }

    /// <summary>The colours on screen stay until the next cover is known; one that is still loading comes too late.</summary>
    public static void KeepColors() => _coverRequest++;

    public static T Get<T>(string key) => (T)Application.Current.Resources[key];
}
