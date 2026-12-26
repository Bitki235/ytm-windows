using System.Text;
using System.Text.RegularExpressions;

namespace YtmWindows.Core.Reports;

/// <summary>
/// The text a user can copy into a bug report: what the program and the computer are, and the end of the log without
/// anything personal (<see cref="LogScrubber"/>). It is only put together here; nothing is sent.
/// </summary>
public sealed partial record ProblemReport
{
    /// <summary>Enough for the last songs, and little enough to be read before it is copied.</summary>
    internal const int MaxEntries = 40;
    /// <summary>Errors from further up, which would otherwise be hidden behind the songs that came after them.</summary>
    internal const int MaxErrors = 5;
    internal const int MaxLinesPerEntry = 12;

    /// <summary>Name and value, in the order of the report.</summary>
    public required IReadOnlyList<(string Name, string Value)> Facts { get; init; }
    public required string AppVersion { get; init; }
    public string Log { get; init; } = "";
    /// <summary>Names that only this computer knows, e.g. of the user.</summary>
    public IReadOnlyList<string> PrivateWords { get; init; } = [];

    /// <summary>In English like the bug reports, whatever the language of the app.</summary>
    public override string ToString()
    {
        var text = new StringBuilder();
        text.Append("YTM for Windows ").Append(AppVersion).Append('\n');
        foreach (var (name, value) in Facts) text.Append(name).Append(": ").Append(LogScrubber.Clean(value, PrivateWords)).Append('\n');
        text.Append("\nEnd of the log:\n");
        var entries = LastEntries(Log, AppVersion);
        text.Append(entries.Count == 0 ? "(empty)" : LogScrubber.Clean(string.Join('\n', entries), PrivateWords));
        return text.ToString();
    }

    /// <summary>
    /// Only what this version has written: the scrubber knows its messages, those of old versions looked different.
    /// </summary>
    internal static IReadOnlyList<string> LastEntries(string log, string version)
    {
        var entries = new List<List<string>>();
        string? writer = null; // unknown when the log was started afresh while the app was running
        foreach (var line in log.Split('\n').Select(l => l.TrimEnd('\r')))
        {
            var entry = Entry().Match(line);
            if (entry.Groups["start"].Success)
            {
                var starting = entry.Groups["version"].Value;
                if (writer != version || starting != version) entries.Clear();
                writer = starting;
            }
            if (writer is not null && writer != version) continue;
            if (entry.Success) entries.Add([line]);
            else if (entries.Count > 0 && line.Length > 0) entries[^1].Add(line);
        }

        var from = Math.Max(0, entries.Count - MaxEntries);
        var errors = entries.Take(from).Where(e => e[0].Contains(" ERROR ", StringComparison.Ordinal)).TakeLast(MaxErrors).ToList();
        var result = new List<string>();
        foreach (var entry in errors) result.AddRange(Short(entry));
        if (from > 0) result.Add("…");
        foreach (var entry in entries.Skip(from)) result.AddRange(Short(entry));
        return result;
    }

    private static IEnumerable<string> Short(List<string> entry) =>
        entry.Count <= MaxLinesPerEntry ? entry : entry.Take(MaxLinesPerEntry).Append("   …");

    /// <summary>Old versions wrote only "Start".</summary>
    [GeneratedRegex(@"^\d{4}-\d\d-\d\d \d\d:\d\d:\d\d\.\d{3} (?:INFO|ERROR) (?<start>Start(?: (?<version>\S+))?$)?")]
    private static partial Regex Entry();
}
