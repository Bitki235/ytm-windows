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

    private static HashSet<string> Keys(string file) =>
        [.. XDocument.Load(Path.Combine(App(), "Styles", file)).Root!.Elements().Select(e => (string?)e.Attribute(X + "Key")).OfType<string>()];

    /// <summary>A key that only the usual colours have ends the app as soon as a contrast theme of Windows is on.</summary>
    [Fact]
    public void A_contrast_theme_has_every_role() =>
        Assert.Empty(Keys("Contrast/Off.xaml").Except(Keys("Contrast/On.xaml")));

    /// <summary>The colours of the designs that a contrast theme forgets would stay on the screen.</summary>
    [Fact]
    public void A_contrast_theme_replaces_every_colour_of_a_design() =>
        Assert.Empty(XDocument.Load(Path.Combine(App(), "Styles", "Designs", "YouTube.xaml")).Root!.Elements()
            .Where(e => e.Name.LocalName is "Color" or "SolidColorBrush").Select(e => (string)e.Attribute(X + "Key")!).Except(Keys("Contrast/On.xaml")));

    [Fact]
    public void A_contrast_theme_only_has_colours_of_Windows() =>
        Assert.DoesNotContain("\"#", File.ReadAllText(Path.Combine(App(), "Styles", "Contrast", "On.xaml")));

    /// <summary>Such colours do not follow a contrast theme; they belong into Styles/Contrast or into the files of the designs.</summary>
    [Fact]
    public void Pages_and_styles_have_no_colours_of_their_own() =>
        Assert.Empty(from file in Directory.EnumerateFiles(App(), "*.xaml", SearchOption.AllDirectories)
                     let path = Path.GetRelativePath(App(), file).Replace('\\', '/')
                     where !path.StartsWith("bin/") && !path.StartsWith("obj/") && !path.StartsWith("Styles/Designs/") && path != "Styles/Contrast/Off.xaml"
                     from element in XDocument.Load(file).Descendants()
                         // With a contrast theme these make way for those of Windows
                     where !element.Ancestors().Any(a => (string?)a.Attribute(X + "Key") == "Default")
                     where element.Attributes().Any(a => a.Value.StartsWith('#') && a.Value.Length is 7 or 9)
                     select $"{path}: {element}");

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
