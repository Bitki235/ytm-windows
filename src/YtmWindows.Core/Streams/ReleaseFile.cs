using System.Security.Cryptography;
using System.Text.RegularExpressions;

namespace YtmWindows.Core.Streams;

/// <param name="Total">Null if the server does not say.</param>
public readonly record struct DownloadProgress(long Received, long? Total);

/// <summary>Downloads the tools that are not part of the app; nothing is used before its SHA-256 sum is right.</summary>
internal static partial class ReleaseFile
{
    /// <summary>
    /// Saves the file as <paramref name="target"/>, which stays as it was if anything goes wrong. There is no limit for the
    /// whole download, only for the time without a single byte: the files are large and some connections slow.
    /// </summary>
    public static async Task DownloadAsync(HttpClient http, string url, string sha256, string target,
        IProgress<DownloadProgress>? progress = null, TimeSpan? stallTimeout = null, CancellationToken ct = default)
    {
        var name = Path.GetFileName(target);
        var temp = target + ".download";
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        try
        {
            // The timeout of HttpClient ends with the headers
            using var response = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            var actual = await SaveAsync(response, temp, progress, stallTimeout ?? TimeSpan.FromSeconds(30), ct).ConfigureAwait(false);
            if (!actual.Equals(sha256, StringComparison.OrdinalIgnoreCase))
                throw new StreamResolveException($"{name}: checksum mismatch, download discarded.");
            await MoveAsync(temp, target, ct).ConfigureAwait(false);
        }
        catch (IOException ex) when (IsDiskFull(ex))
        {
            throw new StreamResolveException($"{name} could not be saved: the disk is full.", StreamProblem.NoSpace);
        }
        finally { Delete(temp); }
    }

    private static async Task<string> SaveAsync(HttpResponseMessage response, string path, IProgress<DownloadProgress>? progress,
        TimeSpan stallTimeout, CancellationToken ct)
    {
        using var stalled = CancellationTokenSource.CreateLinkedTokenSource(ct);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var total = response.Content.Headers.ContentLength;
        try
        {
            await using var from = await response.Content.ReadAsStreamAsync(stalled.Token).ConfigureAwait(false);
            await using var to = File.Create(path);
            var buffer = new byte[128 * 1024];
            for (long received = 0; ;)
            {
                stalled.CancelAfter(stallTimeout);
                var count = await from.ReadAsync(buffer, stalled.Token).ConfigureAwait(false);
                if (count == 0) break;
                hash.AppendData(buffer, 0, count);
                await to.WriteAsync(buffer.AsMemory(0, count), ct).ConfigureAwait(false);
                received += count;
                progress?.Report(new DownloadProgress(received, total));
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new StreamResolveException($"{Path.GetFileNameWithoutExtension(path)}: the download timed out.");
        }
        return Convert.ToHexString(hash.GetHashAndReset());
    }

    /// <summary>
    /// Windows and virus scanners may hold on to a program for a moment after it was written or has ended. That should not
    /// cost the whole download, so this tries again for about three seconds.
    /// </summary>
    public static async Task MoveAsync(string from, string to, CancellationToken ct)
    {
        for (var wait = 50; ; wait *= 2)
        {
            try
            {
                File.Move(from, to, overwrite: true);
                return;
            }
            catch (Exception ex) when (wait <= 1600 && IsInUse(ex)) { await Task.Delay(wait, ct).ConfigureAwait(false); }
        }
    }

    /// <summary>ERROR_SHARING_VIOLATION and ERROR_LOCK_VIOLATION; for a program that runs, Windows says "access denied".</summary>
    private static bool IsInUse(Exception ex) =>
        ex is UnauthorizedAccessException || ex.HResult is unchecked((int)0x80070020) or unchecked((int)0x80070021);

    /// <summary>The only SHA-256 sum in a text, whatever is written around it.</summary>
    public static string? FindSha256(string text) => Sha256().Matches(text) is [var match] ? match.Value : null;

    /// <summary>ERROR_HANDLE_DISK_FULL and ERROR_DISK_FULL.</summary>
    public static bool IsDiskFull(IOException ex) => ex.HResult is unchecked((int)0x80070027) or unchecked((int)0x80070070);

    public static void Delete(string path)
    {
        try { File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    [GeneratedRegex(@"\b[0-9A-Fa-f]{64}\b")]
    private static partial Regex Sha256();
}
