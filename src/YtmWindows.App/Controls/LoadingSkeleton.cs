using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using YtmWindows.App.Helpers;

namespace YtmWindows.App.Controls;

public enum SkeletonKind
{
    Shelves,
    Tiles,
    Rows,
    /// <summary>What an artist page has below the name: listeners, description and buttons.</summary>
    ArtistHead,
    /// <summary>What follows below that: the top songs and a shelf.</summary>
    ArtistShelves,
}

/// <summary>
/// Grey, pulsing stand-ins for the content of a page while it loads (6E.1), as on music.youtube.com, instead of a
/// spinning ring: shelves of tiles, a grid of tiles, a list of rows or the parts of an artist page. Shows only while <see cref="IsActive"/>.
/// It belongs into the content that scrolls, where the real one will appear, with <c>h:PageLayout.Centered="False"</c>.
/// Laid over a page, it takes the side margins itself and must be moved below everything that stays while it loads.
/// </summary>
public sealed partial class LoadingSkeleton : Grid
{
    public static readonly DependencyProperty IsActiveProperty = DependencyProperty.Register(
        nameof(IsActive), typeof(bool), typeof(LoadingSkeleton), new PropertyMetadata(false, (d, _) => ((LoadingSkeleton)d).Update()));

    public static readonly DependencyProperty KindProperty = DependencyProperty.Register(
        nameof(Kind), typeof(SkeletonKind), typeof(LoadingSkeleton), new PropertyMetadata(SkeletonKind.Shelves, (d, _) => ((LoadingSkeleton)d).Build()));

    public bool IsActive { get => (bool)GetValue(IsActiveProperty); set => SetValue(IsActiveProperty, value); }
    public SkeletonKind Kind { get => (SkeletonKind)GetValue(KindProperty); set => SetValue(KindProperty, value); }

    private readonly Storyboard _pulse = new();

    public LoadingSkeleton()
    {
        IsHitTestVisible = false;
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(this, Loc.Get("PageLoading"));
        Padding = new Thickness(0, 24, 0, 0);
        PageLayout.SetCentered(this, true);
        var animation = new DoubleAnimation
        {
            From = 1,
            To = 0.45,
            Duration = TimeSpan.FromMilliseconds(900),
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
        };
        Storyboard.SetTarget(animation, this);
        Storyboard.SetTargetProperty(animation, "Opacity");
        _pulse.Children.Add(animation);
        Build();
        Update();
    }

    private void Update()
    {
        Visibility = IsActive ? Visibility.Visible : Visibility.Collapsed;
        if (IsActive && Motion.IsOn) _pulse.Begin(); else _pulse.Stop();
    }

    private void Build()
    {
        Children.Clear();
        var content = new StackPanel { Spacing = 30 };
        switch (Kind)
        {
            case SkeletonKind.Shelves:
                for (var i = 0; i < 2; i++) content.Children.Add(Shelf());
                break;
            case SkeletonKind.Tiles:
                for (var i = 0; i < 2; i++) content.Children.Add(TileRow());
                break;
            case SkeletonKind.Rows:
                content.Children.Add(Rows(10));
                break;
            case SkeletonKind.ArtistHead:
                content.Children.Add(ArtistHead());
                break;
            case SkeletonKind.ArtistShelves:
                content.Children.Add(TopSongs());
                content.Children.Add(Shelf());
                break;
        }
        Children.Add(content);
    }

    private static UIElement Shelf()
    {
        var shelf = new StackPanel { Spacing = 16 };
        shelf.Children.Add(new Border { Child = Box(240, 28), Margin = new Thickness(PageLayout.ItemInset, 0, 0, 0) });
        shelf.Children.Add(TileRow());
        return shelf;
    }

    private static UIElement TileRow()
    {
        var tiles = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16, Margin = new Thickness(PageLayout.ItemInset, 0, 0, 0) };
        for (var i = 0; i < 8; i++)
        {
            var tile = new StackPanel { Spacing = 10 };
            tile.Children.Add(Box(200, 200, Designs.Get<CornerRadius>("YtmCoverRadius")));
            tile.Children.Add(Box(150, 14));
            tile.Children.Add(Box(110, 12));
            tiles.Children.Add(tile);
        }
        return tiles;
    }

    private static UIElement Rows(int count)
    {
        var rows = new StackPanel { Spacing = 16, Margin = new Thickness(PageLayout.ItemInset, 0, 0, 0) };
        for (var i = 0; i < count; i++)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 16 };
            row.Children.Add(Box(48, 48, Designs.Get<CornerRadius>("YtmCoverSmallRadius")));
            var text = new StackPanel { Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(Box(220 - i % 3 * 30, 14));
            text.Children.Add(Box(140 - i % 2 * 20, 12));
            row.Children.Add(text);
            rows.Children.Add(row);
        }
        return rows;
    }

    // The sizes of ArtistPage.xaml, so that nothing moves when the real ones come

    private static UIElement ArtistHead()
    {
        var head = new StackPanel { Spacing = 8 };
        head.Children.Add(TextLine(150, new TextBlock { Style = Designs.Get<Style>("SecondaryTextStyle") }));
        var description = new StackPanel();
        foreach (var width in (double[])[600, 420, 40]) description.Children.Add(TextLine(width, new TextBlock { FontSize = 14 }));
        ((Grid)description.Children[^1]).Margin = new Thickness(0, 3, 0, 1); // "More" is a button
        head.Children.Add(description);
        var pill = new Button { Style = Designs.Get<Style>("PillPrimaryButtonStyle") };
        var round = new Button { Style = Designs.Get<Style>("CircleIconButtonStyle") };
        var pills = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Margin = new Thickness(0, 10, 0, 0) };
        foreach (var width in (double[])[132, 78, 158]) pills.Children.Add(Box(width, pill.MinHeight, pill.CornerRadius));
        pills.Children.Add(Box(round.Width, round.Height, round.CornerRadius));
        head.Children.Add(pills);
        return head;
    }

    private static UIElement TopSongs()
    {
        var songs = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        var title = TextLine(240, new TextBlock { Style = Designs.Get<Style>("ShelfTitleStyle") });
        // "Show all" stands beside it
        title.MinHeight = new Button { Style = Designs.Get<Style>("PillOutlineButtonStyle") }.MinHeight;
        title.Margin = new Thickness(PageLayout.ItemInset, 0, 0, 6);
        songs.Children.Add(title);
        var item = new ListViewItem { Style = Designs.Get<Style>("TrackRowStyle") };
        for (var i = 0; i < 5; i++)
        {
            var row = new Grid { Height = 64, ColumnSpacing = 12, Padding = Designs.Get<Thickness>("YtmArtistRowPadding"), Margin = item.Padding };
            UIElement[] parts = [Box(48, 48, Designs.Get<CornerRadius>("YtmCoverSmallRadius")), Box(180 - i % 3 * 30, 14), Box(100 + i % 2 * 30, 12), Box(130 - i % 3 * 20, 12)];
            foreach (var part in parts)
            {
                var column = row.ColumnDefinitions.Count;
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = column == 0 ? new GridLength(48) : new GridLength(column == 1 ? 3 : 2, GridUnitType.Star) });
                Grid.SetColumn((FrameworkElement)part, column);
                row.Children.Add(part);
            }
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(106) }); // thumbs and length
            songs.Children.Add(row);
        }
        return songs;
    }

    /// <summary>As high as a line of <paramref name="text"/>, also with the larger text of Windows.</summary>
    private static Grid TextLine(double width, TextBlock text)
    {
        text.Text = " ";
        var line = new Grid();
        line.Children.Add(text);
        line.Children.Add(Box(width, Math.Round(text.FontSize * 0.8)));
        return line;
    }

    private static Border Box(double width, double height, CornerRadius? radius = null) => new()
    {
        Width = width,
        Height = height,
        CornerRadius = radius ?? new CornerRadius(4),
        Background = (Brush)Application.Current.Resources["YtmSkeletonBrush"],
        HorizontalAlignment = HorizontalAlignment.Left,
    };
}
