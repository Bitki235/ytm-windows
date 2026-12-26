using System.IO;

namespace YtmWindows.Setup;

/// <summary>
/// What an installation without a window returns. Error codes of Windows, so that they can be looked up; the winget manifest
/// (tools/winget) explains them to winget.
/// </summary>
public static class ExitCode
{
    public const int Success = 0;
    /// <summary>Anything else. The log says what.</summary>
    public const int Failed = 1;
    /// <summary>ERROR_ACCESS_DENIED: the folder cannot be written to.</summary>
    public const int AccessDenied = 5;
    /// <summary>ERROR_INVALID_PARAMETER: an argument is unknown or incomplete.</summary>
    public const int InvalidArgument = 87;
    /// <summary>ERROR_DISK_FULL</summary>
    public const int DiskFull = 112;
    /// <summary>ERROR_DIR_NOT_EMPTY: the folder holds files that are not ours.</summary>
    public const int FolderNotEmpty = 145;
}

/// <summary>
/// The arguments of an installation without a window, for scripts and package managers: the ones of Velopack's Setup.exe.
/// </summary>
/// <param name="folder">Null: the caller leaves the choice to us.</param>
/// <param name="log">Null: the usual place.</param>
public sealed class SilentInstall(string? folder, string? log)
{
    public string? Folder { get; } = folder;
    public string? Log { get; } = log;

    public static bool IsAskedFor(string[] args) => args.Any(a => a is "--silent" or "-s");

    /// <summary>
    /// Null if there is anything that is not understood. Going on without it could put the app into a folder that nobody asked for.
    /// </summary>
    public static SilentInstall? Parse(string[] args)
    {
        string? folder = null, log = null;
        for (var i = 0; i < args.Length; i++)
        {
            var equals = args[i].StartsWith("--", StringComparison.Ordinal) ? args[i].IndexOf('=') : -1;
            var name = equals < 0 ? args[i] : args[i].Substring(0, equals);
            if (name is "--silent" or "-s" or "--verbose" or "-v")
            {
                if (equals >= 0) return null;
                continue;
            }
            if (name is not ("--installto" or "-t" or "--log" or "-l")) return null;
            if (equals < 0 && ++i == args.Length) return null;
            if (FullPath(equals < 0 ? args[i] : args[i].Substring(equals + 1)) is not { } path) return null;
            if (name is "--installto" or "-t") folder = path;
            else log = path;
        }
        return new(folder, log);
    }

    /// <summary>
    /// The folder that was asked for, else the one of the installation that is there: an update must not become a second copy.
    /// </summary>
    /// <param name="usual">The existing installation, or the default folder.</param>
    public InstallTarget Target(InstallTarget usual, string packId)
    {
        if (Folder is null) return usual;
        var wanted = InstallTarget.Inspect(Folder, packId);
        // The usual one may be more: remains of our own do not count as foreign files in there
        return wanted.Folder.Equals(usual.Folder, StringComparison.OrdinalIgnoreCase) ? usual : wanted;
    }

    private static string? FullPath(string value)
    {
        // "C:\Folder\" on a command line arrives as C:\Folder" because the backslash escapes the quote behind it
        value = value.TrimEnd('"');
        if (value.Trim().Length == 0 || value.StartsWith("-", StringComparison.Ordinal) || value.Contains('"')) return null;
        try { return Path.GetFullPath(value); }
        catch (Exception e) when (e is ArgumentException or NotSupportedException or PathTooLongException) { return null; }
    }
}
