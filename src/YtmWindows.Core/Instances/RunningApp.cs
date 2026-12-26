using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;

namespace YtmWindows.Core.Instances;

/// <summary>
/// Asks the app that is running with a data folder for something, over a named pipe that belongs to the folder. The other end is
/// <see cref="SingleInstance"/>. The programs for installing and uninstalling contain this file as well, so it only uses what the
/// .NET Framework 4.8 knows, too.
/// </summary>
public static class RunningApp
{
    /// <summary>Bring the window to the front.</summary>
    public const string Show = "show";
    /// <summary>End for good, also if closing only hides the window.</summary>
    public const string Quit = "quit";
    internal const string Yes = "ok";

    /// <summary>Name of lock and pipe. Two ways to write the same folder give the same name.</summary>
    public static string NameFor(string dataFolder)
    {
        var folder = Path.GetFullPath(dataFolder).TrimEnd('\\', '/').ToUpperInvariant();
        using var sha = SHA256.Create();
        return "ytm-windows-" + BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(folder)), 0, 12).Replace("-", "");
    }

    internal static string LockFor(string dataFolder) => @"Local\" + NameFor(dataFolder);

    /// <summary>Whether <see cref="Ask"/> is worth its waiting time.</summary>
    public static bool IsThere(string dataFolder)
    {
        try
        {
            if (!Mutex.TryOpenExisting(LockFor(dataFolder), out var mutex)) return false;
            mutex.Dispose();
            return true;
        }
        catch (UnauthorizedAccessException) { return false; }
    }

    /// <summary>True if there is an app and it does what it is asked for. False if there is none, or it is just closing.</summary>
    /// <param name="accepts">Gets the process ID of the app before it is asked; false leaves it alone.</param>
    public static bool Ask(string dataFolder, string request, TimeSpan patience, Func<int, bool>? accepts = null)
    {
        var time = Stopwatch.StartNew();
        try
        {
            using var pipe = new NamedPipeClientStream(".", NameFor(dataFolder), PipeDirection.InOut, PipeOptions.Asynchronous);
            pipe.Connect((int)patience.TotalMilliseconds);
            if (!int.TryParse(Read(), out var process) || accepts?.Invoke(process) == false) return false;
            var bytes = Encoding.ASCII.GetBytes(request + "\n");
            pipe.Write(bytes, 0, bytes.Length);
            return Read() == Yes;

            string Read()
            {
                var line = ReadLineAsync(pipe);
                var left = patience - time.Elapsed;
                return line.Wait(left > TimeSpan.Zero ? left : TimeSpan.Zero) ? line.Result : "";
            }
        }
        // Gone in the middle of it, or a program with other rights has the name
        catch (Exception ex) when (ex is TimeoutException or IOException or UnauthorizedAccessException or AggregateException)
        {
            return false;
        }
    }

    /// <summary>A few characters up to the end of the line; an empty text if the other end hangs up.</summary>
    internal static async Task<string> ReadLineAsync(Stream pipe)
    {
        var line = new StringBuilder();
        var one = new byte[1];
        while (line.Length < 32 && await pipe.ReadAsync(one, 0, 1).ConfigureAwait(false) == 1)
        {
            if (one[0] == (byte)'\n') return line.ToString();
            line.Append((char)one[0]);
        }
        return "";
    }
}
