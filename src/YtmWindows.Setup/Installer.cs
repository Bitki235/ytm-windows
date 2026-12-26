using System.Diagnostics;
using System.IO;
using Microsoft.Win32;
using YtmWindows.Core.Instances;

namespace YtmWindows.Setup;

/// <param name="code">See <see cref="Setup.ExitCode"/>.</param>
internal sealed class InstallException(string message, int code = ExitCode.Failed) : Exception(message)
{
    public int Code { get; } = code;
    /// <summary>Another folder would help.</summary>
    public bool IsAboutFolder => Code is ExitCode.AccessDenied or ExitCode.DiskFull or ExitCode.FolderNotEmpty;
}

/// <summary>
/// Runs Velopack's Setup.exe, which this program carries, without its own window. Velopack does the installation itself:
/// files, shortcuts, the entry under "Installed apps", and putting the old version back if something goes wrong.
/// </summary>
internal static class Installer
{
    private const long Reserve = 50_000_000; // what Velopack wants on top

    public static string LogFile { get; private set; } = Path.Combine(Path.GetTempPath(), Package.Id + "-setup.log");

    private static string DesktopShortcut =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), Package.Title + ".lnk");
    public static bool HasDesktopShortcut => File.Exists(DesktopShortcut);

    /// <summary>The existing installation wherever it is, else the usual folder.</summary>
    public static InstallTarget FindTarget()
    {
        using var entry = Registry.CurrentUser.OpenSubKey($@"{UninstallEntry.KeyPath}\{Package.Id}");
        if (entry?.GetValue("InstallLocation") is string { Length: > 0 } folder
            && InstallTarget.Inspect(folder, Package.Id) is { State: TargetState.Installed } existing) return existing;
        return InstallTarget.Default(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), Package.Id);
    }

    /// <param name="progress">From 0 to 1. Null if nobody is watching.</param>
    public static async Task RunAsync(InstallTarget target, bool desktopShortcut, IProgress<double>? progress)
    {
        // Looked at again: the choice may be a while ago
        if (!target.CanInstall || (target.State == TargetState.Free && InstallTarget.Inspect(target.Folder, Package.Id).State == TargetState.Foreign))
            throw new InstallException(Texts.FolderNotEmpty(target.Folder), ExitCode.FolderNotEmpty);
        await Task.Run(() => { CheckWritable(target.Folder); CheckSpace(target.Folder); });

        var temp = Path.Combine(Path.GetTempPath(), $"{Package.Id}-setup-{Guid.NewGuid():N}");
        try
        {
            const double unpacked = 0.12, installed = 0.97;
            var setup = await ExtractAsync(temp, progress is null ? null : new Progress<double>(p => progress.Report(p * unpacked)));
            await Task.Run(() => CloseApp(target.Folder));
            var started = DateTime.UtcNow;
            using var process = Start(setup, $"--silent --installto \"{target.Folder}\" --log \"{LogFile}\"");
            var exited = Task.Run(process.WaitForExit);
            while (progress is not null && await Task.WhenAny(exited, Task.Delay(120)) != exited)
            {
                var done = await Task.Run(() => InstalledShare(target.Folder, started));
                progress.Report(unpacked + (done * (installed - unpacked)));
            }
            await exited;
            var result = InstallTarget.Inspect(target.Folder, Package.Id);
            if (process.ExitCode != 0 || result.InstalledVersion != Package.Version) throw new InstallException(Texts.Failed(LastError()));
        }
        finally { Delete(temp); }

        // Velopack always makes one. It does not come back with an update: those leave shortcuts alone that are gone
        if (!desktopShortcut) await TryDeleteAsync(DesktopShortcut);
        UninstallEntry.Register(target.Folder, Package.Id);
        progress?.Report(1);
    }

    /// <summary>
    /// For scripts and package managers: the arguments of Velopack's Setup.exe and no window, but the same care as with one.
    /// Returns an <see cref="ExitCode"/>.
    /// </summary>
    public static int RunSilently(string[] args)
    {
        if (SilentInstall.Parse(args) is not { } wanted)
        {
            WriteError("Unknown or incomplete argument: " + string.Join(" ", args));
            return ExitCode.InvalidArgument;
        }
        LogFile = wanted.Log ?? LogFile;
        try
        {
            var target = wanted.Target(FindTarget(), Package.Id);
            // Like in the window: an update does not bring back a shortcut that the user has deleted
            RunAsync(target, target.State != TargetState.Installed || HasDesktopShortcut, progress: null).GetAwaiter().GetResult();
            return ExitCode.Success;
        }
        catch (InstallException e)
        {
            WriteError(e.Message);
            return e.Code;
        }
        // Without this, Windows would show a box about a program that has stopped working
        catch (Exception e)
        {
            WriteError(e.ToString());
            return ExitCode.Failed;
        }
    }

    /// <summary>
    /// Velopack kills an app that is running, also one that only sits in the notification area. Asked first, it saves what it has
    /// to and takes its symbol away. Versions before 0.9 do not answer.
    /// </summary>
    public static void CloseApp(string folder)
    {
        if (!RunningApp.IsThere(Uninstaller.DataFolder)) return;
        Process? app = null;
        try
        {
            if (RunningApp.Ask(Uninstaller.DataFolder, RunningApp.Quit, TimeSpan.FromSeconds(3), IsFromHere)) app?.WaitForExit(10_000);
        }
        finally { app?.Dispose(); }

        // The portable version has the same data, but nobody wants to replace or remove it
        bool IsFromHere(int id)
        {
            try
            {
                app = Process.GetProcessById(id);
                return app.MainModule.FileName.StartsWith(Path.GetFullPath(folder).TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception e) when (e is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception) { return false; }
        }
    }

    public static void StartApp(string folder)
    {
        var current = Path.Combine(folder, "current");
        Process.Start(new ProcessStartInfo(Path.Combine(current, "YtmWindows.exe")) { WorkingDirectory = current, UseShellExecute = false });
    }

    public static Process Start(string file, string arguments) =>
        Process.Start(new ProcessStartInfo(file, arguments) { UseShellExecute = false, CreateNoWindow = true });

    private static async Task<string> ExtractAsync(string folder, IProgress<double>? progress)
    {
        using var payload = Package.OpenPayload() ?? throw new InstallException("This build carries no app (see tools/pack.ps1).");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, "Setup.exe");
        using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 20);
        var buffer = new byte[1 << 20];
        int read;
        while ((read = await payload.ReadAsync(buffer, 0, buffer.Length).ConfigureAwait(false)) > 0)
        {
            await file.WriteAsync(buffer, 0, read).ConfigureAwait(false);
            progress?.Report((double)payload.Position / payload.Length);
        }
        return path;
    }

    /// <summary>Velopack says nothing when it is silent, so this looks at how much of the app is there already.</summary>
    private static double InstalledShare(string folder, DateTime started)
    {
        var current = new DirectoryInfo(Path.Combine(folder, "current"));
        try
        {
            // An older one is the version that is about to be replaced
            if (!current.Exists || current.CreationTimeUtc < started || Package.UnpackedBytes <= 0) return 0;
            var bytes = current.EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length);
            return Math.Min(1, (double)bytes / Package.UnpackedBytes);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return 0; }
    }

    private static void CheckWritable(string folder)
    {
        // The folders that this check creates go again: an empty one left behind would be strange if it fails
        var missing = new Stack<string>();
        for (var f = folder; f is not null && !Directory.Exists(f); f = Path.GetDirectoryName(f)) missing.Push(f);
        try
        {
            Directory.CreateDirectory(folder);
            var probe = Path.Combine(folder, $".{Guid.NewGuid():N}");
            using (new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose)) { }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            throw new InstallException(Texts.FolderNotWritable(folder), ExitCode.AccessDenied);
        }
        finally
        {
            foreach (var created in missing.Reverse())
            {
                try { Directory.Delete(created); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException) { break; }
            }
        }
    }

    private static void CheckSpace(string folder)
    {
        using var payload = Package.OpenPayload();
        var needed = Package.UnpackedBytes + (payload?.Length ?? 0) + Reserve;
        long free;
        try { free = new DriveInfo(Path.GetPathRoot(folder)).AvailableFreeSpace; }
        catch (Exception e) when (e is ArgumentException or IOException or UnauthorizedAccessException) { return; } // a network share
        if (free < needed) throw new InstallException(Texts.NoSpace(Path.GetPathRoot(folder), needed, free), ExitCode.DiskFull);
    }

    /// <summary>Adds to what Velopack has written: without a window, the log is the only place to look.</summary>
    private static void WriteError(string message)
    {
        try { File.AppendAllText(LogFile, $"[ERROR] {message}{Environment.NewLine}"); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    public static void ShowLog()
    {
        try { Process.Start(new ProcessStartInfo("notepad.exe", $"\"{LogFile}\"") { UseShellExecute = true }); }
        catch (System.ComponentModel.Win32Exception) { }
    }

    /// <summary>What Velopack wrote about the failure.</summary>
    public static string? LastError()
    {
        try
        {
            using var log = new StreamReader(new FileStream(LogFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
            var line = log.ReadToEnd().Split('\n').LastOrDefault(l => l.Contains("[ERROR]"));
            return line?.Substring(line.IndexOf("[ERROR]", StringComparison.Ordinal) + "[ERROR]".Length).Trim();
        }
        catch (IOException) { return null; }
    }

    public static void Delete(string folder)
    {
        try { if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // a virus scanner still has it open
    }

    /// <summary>More than one attempt: Windows and virus scanners look at a new shortcut and keep it open for a moment.</summary>
    private static async Task TryDeleteAsync(string file)
    {
        for (var attempt = 0; attempt < 10; attempt++)
        {
            if (attempt > 0) await Task.Delay(100);
            try
            {
                File.Delete(file);
                return;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }
}
