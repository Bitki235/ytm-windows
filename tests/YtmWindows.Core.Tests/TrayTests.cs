using YtmWindows.Core.Models;
using YtmWindows.Core.Tray;

namespace YtmWindows.Core.Tests;

public class TrayTests
{
    private const string App = "YTM for Windows";

    private static Track Song(string title, params string[] artists) =>
        new("id", title, [.. artists.Select(a => new ArtistRef(a, null))], null, null, []);

    [Fact]
    public void Tooltip_names_song_artists_and_app() =>
        Assert.Equal("Midnight Drive\nNova, Echo Lane\nYTM for Windows", TrayText.For(Song("Midnight Drive", "Nova", "Echo Lane"), App));

    [Fact]
    public void Without_a_song_there_is_only_the_app() => Assert.Equal(App, TrayText.For(null, App));

    [Fact]
    public void A_song_without_artists_leaves_no_empty_line() => Assert.Equal("Midnight Drive\n" + App, TrayText.For(Song("Midnight Drive"), App));

    [Fact]
    public void Line_breaks_in_a_title_do_not_count() => Assert.Equal("One Two\nNova\n" + App, TrayText.For(Song("One\r\n Two", "Nova"), App));

    [Theory]
    [InlineData(200, 10)]
    [InlineData(10, 200)]
    [InlineData(200, 200)]
    [InlineData(110, 0)]
    public void Long_names_are_cut_so_that_all_lines_stay(int title, int artist)
    {
        var text = TrayText.For(Song(new string('t', title), artist == 0 ? [] : [new string('a', artist)]), App);

        Assert.InRange(text.Length, 100, TrayText.MaxLength);
        var lines = text.Split('\n');
        Assert.Equal(artist == 0 ? 2 : 3, lines.Length);
        Assert.StartsWith("t", lines[0]);
        if (artist > 0) Assert.StartsWith(new string('a', Math.Min(artist, 39)), lines[1]);
        Assert.Equal(App, lines[^1]);
    }

    [Fact]
    public void An_emoji_at_the_cut_goes_as_a_whole()
    {
        for (var before = 60; before < 64; before++)
        {
            var text = TrayText.For(Song(new string('x', before) + string.Concat(Enumerable.Repeat("🎧", 60)), new string('a', 50)), App);
            Assert.DoesNotContain('\uFFFD', System.Text.Encoding.UTF8.GetString(System.Text.Encoding.UTF8.GetBytes(text)));
        }
    }

    // ---------- Place of the menu ----------

    private static readonly PixelRect Screen = new(0, 0, 1920, 1080);

    [Fact]
    public void Taskbar_at_the_bottom_puts_the_menu_above_it() =>
        Assert.Equal((1920 - 8 - 300, 1032 - 8 - 400, ScreenEdge.Bottom),
            TrayPlacement.Place(new(1800, 1044, 1824, 1068), Screen, new(0, 0, 1920, 1032), 300, 400, 8));

    [Fact]
    public void It_stands_over_the_middle_of_the_symbol_where_there_is_room() =>
        Assert.Equal(1412 - 150, TrayPlacement.Place(new(1400, 1044, 1424, 1068), Screen, new(0, 0, 1920, 1032), 300, 400, 8).X);

    [Fact]
    public void Taskbar_at_the_top() =>
        Assert.Equal((1920 - 8 - 300, 48 + 8, ScreenEdge.Top),
            TrayPlacement.Place(new(1800, 12, 1824, 36), Screen, new(0, 48, 1920, 1080), 300, 400, 8));

    [Fact]
    public void Taskbar_on_the_left() =>
        Assert.Equal((62 + 8, 1080 - 8 - 400, ScreenEdge.Left),
            TrayPlacement.Place(new(20, 980, 44, 1004), Screen, new(62, 0, 1920, 1080), 300, 400, 8));

    [Fact]
    public void Taskbar_on_the_right() =>
        Assert.Equal((1858 - 8 - 300, 1080 - 8 - 400, ScreenEdge.Right),
            TrayPlacement.Place(new(1876, 980, 1900, 1004), Screen, new(0, 0, 1858, 1080), 300, 400, 8));

    [Fact]
    public void A_symbol_in_the_corner_belongs_to_the_side_with_the_taskbar() =>
        // Closer to the right edge than to the lower one
        Assert.Equal(ScreenEdge.Bottom, TrayPlacement.Place(new(1890, 1044, 1914, 1068), Screen, new(0, 0, 1920, 1032), 300, 400, 8).From);

    [Fact]
    public void A_taskbar_that_hides_itself_takes_no_room() =>
        Assert.Equal((1712 - 150, 1044 - 8 - 400, ScreenEdge.Bottom),
            TrayPlacement.Place(new(1700, 1044, 1724, 1068), Screen, Screen, 300, 400, 8));

    [Fact]
    public void In_the_box_for_hidden_symbols_the_menu_stands_above_the_symbol() =>
        Assert.Equal((1700 - 150, 940 - 8 - 400, ScreenEdge.Bottom),
            TrayPlacement.Place(new(1688, 940, 1712, 964), Screen, new(0, 0, 1920, 1032), 300, 400, 8));

    [Fact]
    public void A_monitor_left_of_the_main_one_has_negative_numbers() =>
        Assert.Equal((-2560 + 2560 - 12 - 450, 1368 - 12 - 600, ScreenEdge.Bottom),
            TrayPlacement.Place(new(-80, 1386, -44, 1422), new(-2560, 0, 0, 1440), new(-2560, 0, 0, 1368), 450, 600, 12));

    [Fact]
    public void On_a_screen_that_is_too_small_the_beginning_stays_visible() =>
        Assert.Equal((8, 8, ScreenEdge.Bottom),
            TrayPlacement.Place(new(180, 190, 196, 198), new(0, 0, 200, 200), new(0, 0, 200, 188), 300, 400, 8));
}
