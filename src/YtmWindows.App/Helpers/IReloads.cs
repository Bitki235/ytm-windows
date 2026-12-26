namespace YtmWindows.App.Helpers;

/// <summary>A page that shows an error with "Try again". Once the connection is back it does that by itself.</summary>
public interface IReloads
{
    /// <summary>Also while it is still loading: the request may hang since before the connection was lost.</summary>
    bool NeedsReload { get; }
    void Reload();
}
