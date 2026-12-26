using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;

namespace YtmWindows.Core.Tests;

public partial class SymbolsTests
{
    /// <summary>In Segoe Fluent Icons, but not in Segoe MDL2 Assets; Windows 10 shows an empty box for them.</summary>
    private static readonly int[] OnlyWindows11 = [0xE733, 0xF3BF, 0xF3C0];

    /// <summary>Whoever adds a symbol should have looked whether Windows 10 has it, too (docs/architecture.md, "Look").</summary>
    [Fact]
    public void Symbols_that_Windows_10_lacks_are_only_used_where_there_is_a_replacement()
    {
        var app = Path.Combine(Path.GetDirectoryName(ThisFile())!, "..", "..", "src");
        var files = Directory.EnumerateFiles(app, "*.*", SearchOption.AllDirectories)
            .Where(f => f.EndsWith(".xaml", StringComparison.Ordinal) || f.EndsWith(".cs", StringComparison.Ordinal))
            .Where(f => !f.Split('/', '\\').Any(part => part is "obj" or "bin")).ToList();

        var found = files.Where(f => Path.GetFileName(f) != "Ui.cs")
            .Where(f => Symbol().Matches(File.ReadAllText(f))
                .Any(m => OnlyWindows11.Contains(int.Parse(m.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture))))
            .Select(Path.GetFileName);

        Assert.Contains(files, f => Path.GetFileName(f) == "Ui.cs");
        Assert.Empty(found);
    }

    [GeneratedRegex(@"(?:\\u|&#x)([EF][0-9A-F]{3})", RegexOptions.IgnoreCase)]
    private static partial Regex Symbol();

    private static string ThisFile([CallerFilePath] string path = "") => path;
}
