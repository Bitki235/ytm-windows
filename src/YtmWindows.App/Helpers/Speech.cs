using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Automation.Peers;

namespace YtmWindows.App.Helpers;

/// <summary>Tells screen readers what changes somewhere else than at the focused control, such as the next song.</summary>
public static class Speech
{
    /// <param name="about">A control of the window it belongs to, one that screen readers know: panels and user controls are none.</param>
    /// <param name="topic">News about the same topic take the place of older ones that have not been read yet.</param>
    public static void Say(Control about, string text, string topic)
    {
        if (text.Length == 0) return;
        FrameworkElementAutomationPeer.CreatePeerForElement(about)?
            .RaiseNotificationEvent(AutomationNotificationKind.Other, AutomationNotificationProcessing.MostRecent, text, topic);
    }
}
