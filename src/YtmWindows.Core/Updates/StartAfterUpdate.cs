namespace YtmWindows.Core.Updates;

/// <summary>
/// The user closes the app and opens it again at once, while an update is just being installed. Velopack stops every process from the
/// folder it replaces, so that start would come to nothing. It leaves this note first, and the app, which the updater runs once
/// it is done, looks for it: with a note it opens, without one it ends again, unseen.
/// </summary>
public sealed class StartAfterUpdate(string dataFolder, TimeProvider? time = null)
{
    /// <summary>For the start by the updater after the app was closed.</summary>
    public const string Argument = "--after-exit";

    /// <summary>Installing takes a few seconds. An old note is from a start that failed, and nobody expects a window any more.</summary>
    internal static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(2);

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly string _note = Path.Combine(dataFolder, "start-after-update");

    /// <summary>Somebody wants the app and may not get it now.</summary>
    public void Leave()
    {
        try { File.WriteAllText(_note, _time.GetUtcNow().ToUnixTimeMilliseconds().ToString(System.Globalization.CultureInfo.InvariantCulture)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>True for exactly one of those who ask, and only while the note is new.</summary>
    public bool Take()
    {
        var mine = $"{_note}-{Guid.NewGuid():N}";
        try
        {
            Patiently(() => File.Move(_note, mine)); // only one of them can
            // From here on it is ours, but another one that wanted to move it may still hold it open
            var text = "";
            Patiently(() => text = File.ReadAllText(mine));
            Patiently(() => File.Delete(mine));
            var left = long.TryParse(text, out var at) ? DateTimeOffset.FromUnixTimeMilliseconds(at) : default;
            var age = _time.GetUtcNow() - left;
            return age >= TimeSpan.Zero && age < Lifetime;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentOutOfRangeException) { return false; }
    }

    /// <summary>Two at the same moment, or a virus scanner, keep each other out for a blink. Gone means that somebody else has it.</summary>
    private static void Patiently(Action action)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                action();
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                && ex is not (FileNotFoundException or DirectoryNotFoundException) && attempt < 20)
            {
                Thread.Sleep(10);
            }
        }
    }
}
