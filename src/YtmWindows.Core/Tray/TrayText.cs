using YtmWindows.Core.Models;

namespace YtmWindows.Core.Tray;

/// <summary>What the symbol in the notification area says when the pointer rests on it. Screen readers read the same text.</summary>
public static class TrayText
{
    /// <summary>Windows has room for 128 characters with the zero at the end, and cuts off the rest anywhere.</summary>
    public const int MaxLength = 127;

    private const int MinArtists = 40;

    /// <summary>Title, artists and the name of the app, each in a line; only the name while nothing plays.</summary>
    public static string For(Track? track, string appName)
    {
        if (track is null) return Cut(appName, MaxLength);
        var artists = OneLine(track.ArtistsText);
        var room = MaxLength - appName.Length - 1;
        // The title may take what the artists do not need
        var title = Cut(OneLine(track.Title), artists.Length == 0 ? room : room - 1 - Math.Min(artists.Length, MinArtists));
        artists = Cut(artists, room - title.Length - 1);
        return string.Join('\n', new[] { title, artists, appName }.Where(line => line.Length > 0));
    }

    private static string OneLine(string text) => string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private static string Cut(string text, int length)
    {
        if (text.Length <= length) return text;
        if (length < 1) return "";
        var end = length - 1;
        if (end > 0 && char.IsHighSurrogate(text[end - 1])) end--; // half an emoji would show as a box
        return text[..end].TrimEnd() + "…";
    }
}
