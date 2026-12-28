using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using YtmWindows.App.Helpers;

namespace YtmWindows.App.Controls;

/// <summary>
/// Thumbs up or down. The shape comes from the design: <c>YtmThumbData</c>, a 24 × 24 path of a thumbs up, or the Windows
/// symbols when it is "-".
/// </summary>
public sealed partial class ThumbIcon : UserControl
{
    public static readonly DependencyProperty IsOnProperty = DependencyProperty.Register(
        nameof(IsOn), typeof(bool), typeof(ThumbIcon), new PropertyMetadata(false, (d, _) => { ((ThumbIcon)d)._changed = Environment.TickCount64; ((ThumbIcon)d).Update(); }));

    /// <summary>Liked or disliked.</summary>
    public bool IsOn
    {
        get => (bool)GetValue(IsOnProperty);
        set => SetValue(IsOnProperty, value);
    }

    /// <summary>Thumbs down instead of up.</summary>
    public bool Down { get; set; }

    /// <summary>The colour of a button of its own instead of the one for icons in rows.</summary>
    public bool OnFill { get; set; }

    public ThumbIcon()
    {
        IsHitTestVisible = false;
        IsTabStop = false;
        HorizontalAlignment = HorizontalAlignment.Center;
        VerticalAlignment = VerticalAlignment.Center;
        FontSize = 16;
        Loaded += (_, _) =>
        {
            Update();
            if (_button is not null) return;
            DependencyObject? above = this;
            while (above is not (null or ButtonBase)) above = VisualTreeHelper.GetParent(above);
            _button = above as ButtonBase;
            if (_button is not null) _button.Click += (_, _) => { if (IsOn && Environment.TickCount64 - _changed < 100) Pop(); };
        };
    }

    private ButtonBase? _button;
    private long _changed;

    /// <summary>The answer to a click that turned it on. Not when only the song changes.</summary>
    private void Pop()
    {
        if (!Motion.IsOn) return;
        if (RenderTransform is not ScaleTransform size)
        {
            RenderTransformOrigin = new(0.5, 0.5);
            RenderTransform = size = new ScaleTransform();
        }
        Motion.Start(size, nameof(size.ScaleX), 0.6, 1, rest: 0.01, Motion.Quick);
        Motion.Start(size, nameof(size.ScaleY), 0.6, 1, rest: 0.01, Motion.Quick);
    }

    private void Update()
    {
        var icon = Create(Down, IsOn);
        icon.Foreground = Ui.ThumbIcon(IsOn, OnFill);
        if (icon is FontIcon font) font.FontSize = FontSize;
        if (_button is StateButton state) state.IsOn = IsOn;
        Content = icon is PathIcon ? new Viewbox { Width = FontSize * 1.2, Height = FontSize * 1.2, Child = icon } : icon;
    }

    /// <summary>For Windows 10, whose symbols only have the outline: nobody would see whether a song is liked.</summary>
    private const string FilledThumb =
        "M2.4,11.9 Q2.4,10.4 3.9,10.4 L4.9,10.4 Q6.4,10.4 6.4,11.9 L6.4,19.1 Q6.4,20.6 4.9,20.6 L3.9,20.6 Q2.4,20.6 2.4,19.1 Z " +
        "M8,11.5 Q8,10.2 8.59,9.04 L11.12,4.11 Q11.9,2.6 13.58,2.85 L13.92,2.9 Q15.9,3.2 15.46,5.15 L14.8,8.12 Q14.6,9 15.5,9 " +
        "L19.3,9 Q21.9,9 21.39,11.55 L20.18,17.66 Q19.6,20.6 16.6,20.6 L9.5,20.6 Q8,20.6 8,19.1 Z";

    /// <summary>The icon alone, for menus.</summary>
    public static IconElement Create(bool down, bool on)
    {
        var data = Designs.Get<string>("YtmThumbData");
        if (data == "-")
        {
            if (!on || Ui.HasFluentIcons) return new FontIcon { Glyph = down ? Ui.DislikeGlyph(on) : Ui.LikeGlyph(on) };
            data = FilledThumb;
        }
        var shape = (Geometry)XamlBindingHelper.ConvertValue(typeof(Geometry), data);
        if (down) shape.Transform = new RotateTransform { Angle = 180, CenterX = 12, CenterY = 12 };
        return new PathIcon { Data = shape, Width = 24, Height = 24 };
    }
}
