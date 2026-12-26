using System.Runtime.CompilerServices;
using System.Xml.Linq;

namespace YtmWindows.Core.Tests;

/// <summary>A missing text or name only shows in one language or with a screen reader, so nobody would notice it.</summary>
public class StringFilesTests
{
    private const string ToolTip = ".ToolTipService.ToolTip", Name = ".AutomationProperties.Name";

    private static string App([CallerFilePath] string here = "") =>
        Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "YtmWindows.App");

    private static string[] Keys(string language) =>
        [.. XDocument.Load(Path.Combine(App(), "Strings", language, "Resources.resw"))
            .Root!.Elements("data").Select(e => e.Attribute("name")!.Value).Order()];

    [Fact]
    public void Both_languages_have_the_same_texts() => Assert.Equal(Keys("en-US"), Keys("de-DE"));

    /// <summary>Buttons with a tooltip mostly show only an icon; a screen reader has nothing to read without a name.</summary>
    [Fact]
    public void Everything_with_a_tooltip_has_a_name()
    {
        var keys = Keys("en-US");
        // Its name follows the state of the button (TrackListPage.xaml)
        Assert.Equal(["ToggleLibrary"], keys.Where(k => k.EndsWith(ToolTip)).Select(k => k[..^ToolTip.Length]).Where(k => !keys.Contains(k + Name)));
    }

    /// <summary>
    /// XAML sets everything behind the dot on the element with that x:Uid. A text for the code that is called like one, e.g.
    /// "Queue.AutoplayEnd", throws when the page is opened: nobody could sign in with such a build.
    /// </summary>
    [Fact]
    public void Texts_of_an_element_only_name_properties()
    {
        string[] properties = ["Text", "Content", "Header", "PlaceholderText", "Title", "Message", "Label", "OnContent", "OffContent"];
        var elements = new[] { "Views", "Controls", "Styles" }.Select(folder => Path.Combine(App(), folder))
            .SelectMany(folder => Directory.GetFiles(folder, "*.xaml", SearchOption.AllDirectories))
            .Append(Path.Combine(App(), "MainWindow.xaml"))
            .SelectMany(file => XDocument.Load(file).Descendants().Attributes(XName.Get("Uid", "http://schemas.microsoft.com/winfx/2006/xaml")))
            .Select(uid => uid.Value).ToHashSet();
        Assert.NotEmpty(elements);
        Assert.DoesNotContain(Keys("en-US"), k => k.Contains('.') && elements.Contains(k[..k.IndexOf('.')])
            && !k.EndsWith(ToolTip) && !k.EndsWith(Name) && !properties.Contains(k[(k.IndexOf('.') + 1)..]));
    }
}
