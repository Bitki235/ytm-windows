using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;
using Microsoft.UI.Xaml.Controls;
using YtmWindows.App.Helpers;

namespace YtmWindows.App.Controls;

/// <summary>What <see cref="StateButton.IsOn"/> means to a screen reader.</summary>
public enum StateKind
{
    /// <summary>On or off: thumbs, shuffle.</summary>
    Toggle,
    /// <summary>The selected one of several: chips, places of the side bar.</summary>
    Choice,
    /// <summary>Something is open or closed: queue, player page.</summary>
    Expander,
}

/// <summary>
/// A button that shows a state only by its colour or symbol, and tells it to screen readers as well. The state comes from
/// <see cref="Connected.IsSelectedProperty"/>, from a <see cref="ThumbIcon"/> inside, or is set directly.
/// </summary>
public sealed partial class StateButton : Button
{
    public static readonly DependencyProperty IsOnProperty = DependencyProperty.Register(
        nameof(IsOn), typeof(bool), typeof(StateButton), new PropertyMetadata(false, (d, e) => ((StateButton)d).Tell((bool)e.NewValue)));

    public bool IsOn
    {
        get => (bool)GetValue(IsOnProperty);
        set => SetValue(IsOnProperty, value);
    }

    public StateKind Kind { get; set; }

    protected override AutomationPeer OnCreateAutomationPeer() => new StateButtonPeer(this);

    private void Tell(bool on)
    {
        if (FrameworkElementAutomationPeer.FromElement(this) is not { } peer) return; // nobody listens
        switch (Kind)
        {
            case StateKind.Toggle:
                peer.RaisePropertyChangedEvent(TogglePatternIdentifiers.ToggleStateProperty, StateButtonPeer.Toggled(!on), StateButtonPeer.Toggled(on));
                break;
            case StateKind.Choice:
                peer.RaisePropertyChangedEvent(SelectionItemPatternIdentifiers.IsSelectedProperty, !on, on);
                break;
            case StateKind.Expander:
                peer.RaisePropertyChangedEvent(ExpandCollapsePatternIdentifiers.ExpandCollapseStateProperty, StateButtonPeer.Expanded(!on), StateButtonPeer.Expanded(on));
                break;
        }
    }
}

public sealed partial class StateButtonPeer(StateButton owner) : ButtonAutomationPeer(owner), IToggleProvider, ISelectionItemProvider, IExpandCollapseProvider
{
    // Choices and expanders can be pressed like any button; one that toggles has its own way for that
    protected override object? GetPatternCore(PatternInterface pattern) => pattern switch
    {
        PatternInterface.Toggle => owner.Kind == StateKind.Toggle ? this : null,
        PatternInterface.Invoke => owner.Kind == StateKind.Toggle ? null : this,
        PatternInterface.SelectionItem => owner.Kind == StateKind.Choice ? this : null,
        PatternInterface.ExpandCollapse => owner.Kind == StateKind.Expander ? this : null,
        _ => base.GetPatternCore(pattern),
    };

    internal static ToggleState Toggled(bool on) => on ? ToggleState.On : ToggleState.Off;
    internal static ExpandCollapseState Expanded(bool on) => on ? ExpandCollapseState.Expanded : ExpandCollapseState.Collapsed;

    public ToggleState ToggleState => Toggled(owner.IsOn);
    public void Toggle() => Invoke();

    public bool IsSelected => owner.IsOn;
    public IRawElementProviderSimple? SelectionContainer => null;
    public void Select() => Invoke();
    public void AddToSelection() => Invoke();
    public void RemoveFromSelection() { }

    public ExpandCollapseState ExpandCollapseState => Expanded(owner.IsOn);
    public void Expand() { if (!owner.IsOn) Invoke(); }
    public void Collapse() { if (owner.IsOn) Invoke(); }
}
