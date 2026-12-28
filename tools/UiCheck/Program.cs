using System.Text;
using System.Windows.Automation;

// Uses the app in demo mode with the keyboard and reads it like a screen reader, on a desktop that is not on the screen:
//
//   UiCheck <YtmWindows.exe> <demo folder> <output folder> [--design Islands] [--language de-DE] [--contrast Aquatic] [--text 200] [--set NAME=value]... <step>...
//
// Steps: "keys Tab", "keys Ctrl+F", "tab 12" (says where the focus is each time), "goto name", "type text", "wait 500", "focus", "list [text]",
// "names" (controls without a proper name), "walk" (all the way round with Tab), "marks" (headings and landmarks), "listen" (what the app says from now on),
// "invoke name", "until name", "shot name [mini|tray]", "size 960x600", "contrast Desert" (or Aquatic, Dusk, NightSky, off).
// See docs/architecture.md, "Accessibility".
if (args.Length < 4)
{
    Console.WriteLine("UiCheck <YtmWindows.exe> <demo folder> <output folder> [--design name] [--language tag] [--contrast theme] [--text percent] [--set NAME=value]... <step>...");
    return 87;
}
Console.OutputEncoding = Encoding.UTF8;
if (args[0] != "--here")
{
    var line = string.Join(' ', new[] { Environment.ProcessPath!, "--here" }.Concat(args).Select(a => $"\"{a.Replace("\"", "\\\"")}\""));
    return Desktop.Run(line);
}

string Option(string name, string otherwise) => Array.IndexOf(args, name) is > 0 and var i ? args[i + 1] : otherwise;
var output = Path.GetFullPath(args[3]);
Directory.CreateDirectory(output);
var steps = new List<string>();
var variables = new List<string>();
for (var i = 4; i < args.Length; i++)
{
    if (args[i] == "--set") variables.Add(args[++i]);
    else if (args[i].StartsWith("--", StringComparison.Ordinal)) i++;
    else steps.Add(args[i]);
}

var problems = 0;
Listener? listener = null; // held here, or it would be collected
try
{
    using var app = new AppCopy(Path.GetFullPath(args[1]), Path.GetFullPath(args[2]), output, Option("--design", "YouTube"), Option("--language", "en-US"),
        Option("--contrast", "off"), Option("--text", "100"), variables);
    foreach (var step in steps)
    {
        var parts = step.Split(' ', 2);
        var what = parts.Length > 1 ? parts[1] : "";
        switch (parts[0])
        {
            case "wait": app.Pause(int.Parse(what)); break;
            case "keys":
                app.Keyboard.Press(what);
                app.Pause(150);
                Console.WriteLine($"{what,-10} -> {app.Focused()}");
                break;
            case "tab":
                for (var i = 0; i < int.Parse(what); i++)
                {
                    app.Keyboard.Press("Tab");
                    app.Pause(80);
                    Console.WriteLine($"{i + 1,3} {app.Focused()}");
                }
                break;
            case "goto": // like a screen reader; the next key makes the frame visible
                if (Find(what) is { } goal) goal.Element.SetFocus();
                else Problem($"nothing to go to: {what}");
                app.Pause(200);
                break;
            case "type": app.Keyboard.Type(what); app.Pause(150); break;
            case "focus": Console.WriteLine($"focus: {app.Focused()}"); break;
            case "list":
                foreach (var item in app.Items()) if (item.ToString().Contains(what, StringComparison.OrdinalIgnoreCase)) Console.WriteLine($"  {item}");
                break;
            case "names":
                foreach (var item in app.Items())
                {
                    if (item.Problem is not { } problem) continue;
                    Console.WriteLine($"PROBLEM {problem}: {item} class {item.Element.Cached.ClassName}");
                    problems++;
                }
                break;
            case "marks":
                foreach (var window in app.Windows())
                    foreach (var mark in new Listener().Marks(window)) Console.WriteLine($"  {mark}");
                break;
            case "listen":
                listener = new Listener();
                foreach (var window in app.Windows()) listener.Watch(window);
                break;
            case "walk": Walk(what); break;
            case "invoke":
                if (!Invoke(what))
                {
                    Console.WriteLine($"PROBLEM nothing to invoke: {what}");
                    problems++;
                }
                app.Pause(400);
                break;
            case "until":
                for (var i = 0; ; i++)
                {
                    if (Find(what) is not null) break;
                    if (i == 100)
                    {
                        Console.WriteLine($"PROBLEM never appeared: {what}");
                        problems++;
                        break;
                    }
                    app.Pause(100);
                }
                break;
            case "shot":
                var shot = what.Split(' ');
                app.Shoot(Path.Combine(output, shot[0] + ".png"), shot.Length > 1 ? shot[1] : "");
                break;
            case "contrast":
                app.SetContrast(what);
                app.Pause(1500);
                break;
            case "size":
                var size = what.Split('x').Select(int.Parse).ToArray();
                app.Resize(size[0], size[1]);
                app.Pause(400);
                break;
            default: throw new ArgumentException($"Unknown step: {step}");
        }
    }

    // All the way round with Tab: nothing without a frame of its own on the screen, no dead end, and an end at all
    void Walk(string mode)
    {
        var seen = new List<string>();
        string? last = null;
        for (var i = 0; i < 200; i++)
        {
            app.Keyboard.Press("Tab");
            app.Pause(60);
            var item = app.Focused();
            if (item is null)
            {
                app.Pause(150);
                item = app.Focused();
            }
            var key = item?.Key;
            if (key is not null && seen.Contains(key))
            {
                if (key != seen[0]) Problem(key == last ? $"Tab stays on {item}" : $"Tab goes back to {item} instead of the start");
                Console.WriteLine($"{seen.Count} stops with Tab");
                return;
            }
            if (mode != "quiet") Console.WriteLine($"{i + 1,3} {item}");
            if (item is null) Problem($"the focus is nowhere after {i + 1} steps");
            else if (item.Place.IsEmpty || item.Element.Cached.IsOffscreen) Problem($"the focus cannot be seen on {item}");
            else if (item.Problem is { } problem) Problem($"{problem}: {item}");
            seen.Add(last = key ?? $"none{i}");
        }
        Problem("Tab finds no end");
    }

    void Problem(string text)
    {
        Console.WriteLine($"PROBLEM {text}");
        problems++;
    }

    Item? Find(string name) => app.Items().FirstOrDefault(i => i.Name == name || i.Id == name)
        ?? app.Items().FirstOrDefault(i => i.Name.StartsWith(name, StringComparison.OrdinalIgnoreCase));

    bool Invoke(string name)
    {
        foreach (var item in app.Items().Where(i => i.Name == name || i.Id == name || i.Name.StartsWith(name, StringComparison.OrdinalIgnoreCase)).OrderBy(i => i.Name != name && i.Id != name))
        {
            if (item.Element.TryGetCurrentPattern(InvokePattern.Pattern, out var invoke)) ((InvokePattern)invoke).Invoke();
            else if (item.Element.TryGetCurrentPattern(TogglePattern.Pattern, out var toggle)) ((TogglePattern)toggle).Toggle();
            else if (item.Element.TryGetCurrentPattern(SelectionItemPattern.Pattern, out var select)) ((SelectionItemPattern)select).Select();
            else if (item.Element.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out var expand)) ((ExpandCollapsePattern)expand).Expand();
            else continue;
            return true;
        }
        return false;
    }
}
catch (Exception e)
{
    Console.WriteLine($"PROBLEM {e.GetType().Name}: {e.Message}\n{e.StackTrace}");
    problems++;
}
GC.KeepAlive(listener);
var log = Path.Combine(output, "data", "log.txt");
if (File.Exists(log))
{
    foreach (var line in File.ReadLines(log).Where(l => l.Contains(" ERROR ")))
    {
        Console.WriteLine($"PROBLEM {line}");
        problems++;
    }
}
return problems == 0 ? 0 : 1;
