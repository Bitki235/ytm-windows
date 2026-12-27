using System.Runtime.CompilerServices;
using System.Xml.Linq;

namespace YtmWindows.Core.Tests;

/// <summary>What a screen reader gets to hear, as far as the XAML files show it. The rest is a matter for tools/UiCheck.</summary>
public class AccessibilityTests
{
    private static readonly XNamespace X = "http://schemas.microsoft.com/winfx/2006/xaml";

    private static string App([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", "src", "YtmWindows.App"));

    private static IEnumerable<(XElement Element, string Place)> Elements(string name) =>
        from file in Directory.EnumerateFiles(App(), "*.xaml", SearchOption.AllDirectories)
        let path = Path.GetRelativePath(App(), file)
        where !path.StartsWith("bin", StringComparison.Ordinal) && !path.StartsWith("obj", StringComparison.Ordinal)
        from element in XDocument.Load(file, LoadOptions.SetLineInfo).Descendants()
        where element.Name.LocalName == name
        select (element, $"{path}:{((System.Xml.IXmlLineInfo)element).LineNumber}");

    private static bool IsUnread(XElement element) => (string?)element.Attribute("AutomationProperties.AccessibilityView") == "Raw";

    /// <summary>Covers stand beside their title. A picture that says something of its own needs a name.</summary>
    [Fact]
    public void Pictures_have_a_name_or_are_not_read() =>
        Assert.Empty(Elements("Image").Where(i => !IsUnread(i.Element) && i.Element.Attribute("AutomationProperties.Name") is null
            && i.Element.Attribute(X + "Uid") is null).Select(i => i.Place));

    /// <summary>A plain button would keep to itself that a song is liked or a chip is chosen.</summary>
    [Fact]
    public void Buttons_that_show_a_state_also_tell_it() =>
        Assert.Empty(Elements("Button").Where(b => !IsUnread(b.Element)
            && (b.Element.Attributes().Any(a => a.Name.LocalName == "Connected.IsSelected") || b.Element.Descendants().Any(d => d.Name.LocalName == "ThumbIcon")))
            .Select(b => b.Place));
}
