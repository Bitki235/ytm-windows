using System.ComponentModel;
using System.IO.Compression;
using System.Runtime.InteropServices;

namespace YtmWindows.Core.Streams;

/// <summary>
/// The app's own copy of Deno for PCs without a current Deno or Node.js: from the official GitHub releases, checked like
/// yt-dlp. A runtime the user has installed always comes first, see <see cref="JsRuntimes"/>.
/// </summary>
public sealed class DenoManager(HttpClient http, string binDirectory)
{
    private const string Releases = "https://github.com/denoland/deno/releases/";
    /// <summary>Over 40 MB each time, and an older Deno solves the challenges just as well.</summary>
    private static readonly TimeSpan UpdateInterval = TimeSpan.FromDays(30);
    private readonly SemaphoreSlim _gate = new(1, 1);

    private static string AssetName =>
        $"deno-{(RuntimeInformation.OSArchitecture == Architecture.Arm64 ? "aarch64" : "x86_64")}-pc-windows-msvc.zip";

    public string ExePath { get; } = Path.Combine(binDirectory, "deno.exe");
    private string StampPath => Path.Combine(binDirectory, "deno.lastcheck");

    /// <summary>
    /// Whether the file runs on this PC. Smart App Control or a virus scanner may block it; then the user has to hear
    /// about it instead of wondering about songs that do not play. Tests put in their own.
    /// </summary>
    internal Func<string, CancellationToken, Task<bool>> Runs { get; init; } = RunsAsync;

    /// <summary>Downloads the latest release, also over an existing copy.</summary>
    public async Task DownloadAsync(IProgress<DownloadProgress>? progress = null, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try { await DownloadAsync(await LatestTagAsync(ct).ConfigureAwait(false), progress, ct).ConfigureAwait(false); }
        finally { _gate.Release(); }
    }

    /// <summary>Looks for a newer release at most once a month. Only worth it while the app uses its own copy.</summary>
    public async Task UpdateIfDueAsync(Version? current, CancellationToken ct = default)
    {
        if (File.Exists(StampPath) && DateTime.UtcNow - File.GetLastWriteTimeUtc(StampPath) < UpdateInterval) return;
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var tag = await LatestTagAsync(ct).ConfigureAwait(false);
            if (Version.TryParse(tag.TrimStart('v'), out var latest) && latest > current)
                await DownloadAsync(tag, progress: null, ct).ConfigureAwait(false);
            else await StampAsync(ct).ConfigureAwait(false);
        }
        // Also when yt-dlp is using the old file right now: the next start tries again
        catch (Exception ex) when (ex is not OperationCanceledException) { Log.Error("Deno update failed", ex); }
        finally { _gate.Release(); }
    }

    private async Task DownloadAsync(string tag, IProgress<DownloadProgress>? progress, CancellationToken ct)
    {
        // With the version in the address, so that a release in between does not mix up file and checksum
        var address = $"{Releases}download/{tag}/{AssetName}";
        var sums = await http.GetStringAsync(address + ".sha256sum", ct).ConfigureAwait(false);
        var sha256 = ReleaseFile.FindSha256(sums) ?? throw new StreamResolveException($"Checksum for {AssetName} not found.");
        var zip = Path.Combine(binDirectory, AssetName);
        var fresh = Path.Combine(binDirectory, "deno-new.exe"); // must end in .exe to be tried out
        try
        {
            await ReleaseFile.DownloadAsync(http, address, sha256, zip, progress, ct: ct).ConfigureAwait(false);
            await UnpackAsync(zip, fresh, ct).ConfigureAwait(false);
            if (!await Runs(fresh, ct).ConfigureAwait(false)) throw new StreamResolveException("Windows does not let Deno start.");
            await ReleaseFile.MoveAsync(fresh, ExePath, ct).ConfigureAwait(false);
            await StampAsync(ct).ConfigureAwait(false);
            Log.Info($"Downloaded Deno {tag}");
        }
        finally
        {
            ReleaseFile.Delete(zip);
            ReleaseFile.Delete(fresh);
        }
    }

    private static async Task UnpackAsync(string zip, string target, CancellationToken ct)
    {
        try
        {
            await using var archive = await ZipFile.OpenReadAsync(zip, ct).ConfigureAwait(false);
            var entry = archive.GetEntry("deno.exe") ?? throw new StreamResolveException("There is no deno.exe in the download.");
            await entry.ExtractToFileAsync(target, overwrite: true, ct).ConfigureAwait(false);
        }
        catch (IOException ex) when (ReleaseFile.IsDiskFull(ex))
        {
            throw new StreamResolveException("Deno could not be unpacked: the disk is full.", StreamProblem.NoSpace);
        }
    }

    /// <summary>"v2.9.10": the page of the latest release forwards to it. The API of GitHub has a limit per address.</summary>
    private async Task<string> LatestTagAsync(CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Head, Releases + "latest");
        using var response = await http.SendAsync(request, ct).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var tag = response.RequestMessage?.RequestUri?.Segments[^1] ?? "";
        return tag.StartsWith('v') ? tag : throw new StreamResolveException("The latest version of Deno is unknown.");
    }

    private Task StampAsync(CancellationToken ct) => File.WriteAllTextAsync(StampPath, DateTime.UtcNow.ToString("O"), ct);

    private static async Task<bool> RunsAsync(string exe, CancellationToken ct)
    {
        try { return (await ProcessRunner.RunAsync(exe, ["--version"], TimeSpan.FromSeconds(30), ct).ConfigureAwait(false)).ExitCode == 0; }
        catch (Exception ex) when (ex is Win32Exception or StreamResolveException)
        {
            Log.Error("Deno does not start", ex);
            return false;
        }
    }
}
