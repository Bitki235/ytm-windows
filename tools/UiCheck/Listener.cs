using Interop.UIAutomationClient;

/// <summary>Writes down what the app tells screen readers on its own: news, notices that open, headings of the page.</summary>
internal sealed class Listener : IUIAutomationNotificationEventHandler, IUIAutomationEventHandler
{
    private readonly CUIAutomation8 _automation = new();

    public void Watch(nint window)
    {
        var element = _automation.ElementFromHandle(window);
        ((IUIAutomation5)_automation).AddNotificationEventHandler(element, TreeScope.TreeScope_Subtree, null!, this);
        _automation.AddAutomationEventHandler(UIA_EventIds.UIA_LiveRegionChangedEventId, element, TreeScope.TreeScope_Subtree, null!, this);
    }

    public void HandleNotificationEvent(IUIAutomationElement sender, NotificationKind kind, NotificationProcessing processing, string text, string id) =>
        Console.WriteLine($"  says: {text} ({id})");

    public void HandleAutomationEvent(IUIAutomationElement sender, int id) => Console.WriteLine($"  live: {sender.CurrentName}");

    /// <summary>Headings and landmarks, the ways a screen reader jumps through a page.</summary>
    public IEnumerable<string> Marks(nint window)
    {
        var elements = _automation.ElementFromHandle(window).FindAll(TreeScope.TreeScope_Descendants, _automation.ControlViewCondition);
        for (var i = 0; i < elements.Length; i++)
        {
            var element = elements.GetElement(i);
            if (element.GetCurrentPropertyValue(UIA_PropertyIds.UIA_HeadingLevelPropertyId) is int level && level > UIA_HeadingLevelIds.HeadingLevel_None)
                yield return $"heading {level - UIA_HeadingLevelIds.HeadingLevel_None}: {element.CurrentName}";
            if (element.GetCurrentPropertyValue(UIA_PropertyIds.UIA_LandmarkTypePropertyId) is int landmark && landmark > 0)
                yield return $"landmark {landmark}: {element.CurrentName}";
        }
    }
}
