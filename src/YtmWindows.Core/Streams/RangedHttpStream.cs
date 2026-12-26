using System.Collections.Concurrent;

namespace YtmWindows.Core.Streams;

/// <summary>
/// Readable, seekable stream over a googlevideo URL. For some clients YouTube rejects
/// the HTTP range header (403) but accepts the range as the query parameter "range=a-b".
/// So the stream loads blocks through this parameter, reads a few blocks ahead
/// and keeps loaded blocks in memory (audio files are only a few MB in size).
/// In the first block the header of fragmented MP4 files is corrected (<see cref="FragmentedMp4"/>).
/// </summary>
public sealed class RangedHttpStream : Stream
{
    public const int BlockSize = 512 * 1024;
    /// <summary>The first block is smaller, so the first sound does not wait for half a megabyte (2 s of audio).</summary>
    public const int FirstBlockSize = 64 * 1024;
    private const int ReadAhead = 3;

    private readonly HttpClient _http;
    private readonly Task<Source> _source;
    private readonly long _firstSize;
    private readonly ConcurrentDictionary<long, Task<byte[]>> _blocks = new();
    private readonly CancellationTokenSource _disposeCts = new();
    private long _position;
    private int _waiting;

    /// <summary>Time without a single byte after which a request starts over.</summary>
    internal TimeSpan StallTimeout { get; init; } = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan LongestPause = TimeSpan.FromSeconds(3);

    /// <summary>
    /// Without a connection reading waits until it is back instead of failing, which would end the song. For the player; whoever
    /// loads ahead of time gives up and tries another time.
    /// </summary>
    public bool WaitsForConnection { get; set; }

    /// <summary>A part of the song cannot be loaded because there is no connection. The player may still have some seconds.</summary>
    public bool IsWaiting => Volatile.Read(ref _waiting) > 0;

    /// <summary>The connection was lost just now. Not on the UI thread.</summary>
    public event Action? ConnectionLost;

    /// <summary>Where the bytes come from.</summary>
    /// <param name="AvailableAt">See <see cref="StreamInfo.AvailableAt"/>.</param>
    public sealed record Source(Uri Url, IReadOnlyDictionary<string, string>? Headers, DateTimeOffset? AvailableAt = null);

    /// <summary>
    /// Between two tries during the ads. YouTube releases the song a second or more before the time yt-dlp says, so it pays to ask.
    /// </summary>
    private static readonly TimeSpan AdPause = TimeSpan.FromMilliseconds(400);

    /// <param name="head">The beginning of the file if it was loaded before.</param>
    public RangedHttpStream(HttpClient http, Uri url, long length, IReadOnlyDictionary<string, string>? headers = null,
        byte[]? head = null, DateTimeOffset? availableAt = null) : this(http, Task.FromResult(new Source(url, headers, availableAt)), length, head) { }

    /// <summary>
    /// Plays <paramref name="head"/> while the URL is still being fetched. If that fails, reading past the head waits
    /// until the stream is disposed: whoever fetches the URL knows the reason and decides how to go on.
    /// </summary>
    public RangedHttpStream(HttpClient http, Task<Source> source, long length, byte[]? head)
    {
        if (length <= 0) throw new ArgumentOutOfRangeException(nameof(length));
        _http = http;
        _source = source;
        Length = length;
        _firstSize = head?.Length ?? FirstBlockSize;
        if (head is not null) _blocks[0] = Task.FromResult(head);
    }

    /// <summary>Loads the beginning of a file before anyone plays the song.</summary>
    public static async Task<byte[]> LoadHeadAsync(HttpClient http, Uri url, long length,
        IReadOnlyDictionary<string, string>? headers, CancellationToken ct = default)
    {
        using var stream = new RangedHttpStream(http, url, length, headers);
        return await stream.ReadHeadAsync(ct).ConfigureAwait(false);
    }

    /// <summary>The first <see cref="StreamHeads.HeadSize"/> bytes, without moving the position.</summary>
    public async Task<byte[]> ReadHeadAsync(CancellationToken ct = default)
    {
        var head = new byte[Math.Min(Length, StreamHeads.HeadSize)];
        for (long index = 0; StartOf(index) < head.Length; index++)
        {
            var block = await GetBlock(index).WaitAsync(ct).ConfigureAwait(false);
            var start = (int)StartOf(index);
            block.AsSpan(0, Math.Min(block.Length, head.Length - start)).CopyTo(head.AsSpan(start));
        }
        return head;
    }

    public override long Length { get; }
    public override bool CanRead => true;
    public override bool CanSeek => true;
    public override bool CanWrite => false;

    public override long Position
    {
        get => _position;
        set => _position = Math.Clamp(value, 0, Length);
    }

    public override long Seek(long offset, SeekOrigin origin) => Position = origin switch
    {
        SeekOrigin.Begin => offset,
        SeekOrigin.Current => _position + offset,
        SeekOrigin.End => Length + offset,
        _ => throw new ArgumentOutOfRangeException(nameof(origin)),
    };

    public override int Read(byte[] buffer, int offset, int count) =>
        ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken ct) =>
        ReadAsync(buffer.AsMemory(offset, count), ct).AsTask();

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
    {
        var total = 0;
        var startPos = _position;
        try
        {
            while (buffer.Length > 0 && _position < Length)
            {
                var index = _position < _firstSize ? 0 : 1 + (_position - _firstSize) / BlockSize;
                var block = await GetBlock(index).WaitAsync(ct).ConfigureAwait(false);
                for (var i = 1; i <= ReadAhead; i++) _ = GetBlock(index + i);

                var inBlock = (int)(_position - StartOf(index));
                var n = Math.Min(buffer.Length, block.Length - inBlock);
                if (n <= 0) break;
                block.AsMemory(inBlock, n).CopyTo(buffer);
                buffer = buffer[n..];
                _position += n;
                total += n;
            }
        }
        catch (Exception ex)
        {
            Log.Error($"RangedHttpStream.Read at {startPos}", ex);
            throw;
        }
        return total;
    }

    private long StartOf(long index) => index == 0 ? 0 : _firstSize + (index - 1) * BlockSize;

    private Task<byte[]> GetBlock(long index)
    {
        if (StartOf(index) >= Length) return Task.FromResult(Array.Empty<byte>());
        var task = _blocks.GetOrAdd(index, Fetch);
        if (task.IsFaulted) // load failed blocks again on the next access
        {
            _blocks.TryRemove(new KeyValuePair<long, Task<byte[]>>(index, task));
            task = _blocks.GetOrAdd(index, Fetch);
        }
        return task;
    }

    private async Task<byte[]> Fetch(long index)
    {
        var start = StartOf(index);
        var end = Math.Min(Length, StartOf(index + 1)) - 1;
        Source source;
        try { source = await _source.WaitAsync(_disposeCts.Token).ConfigureAwait(false); }
        catch (Exception) when (!_disposeCts.IsCancellationRequested)
        {
            await Task.Delay(Timeout.Infinite, _disposeCts.Token).ConfigureAwait(false);
            throw;
        }
        var url = $"{source.Url}&range={start}-{end}";
        var isWaiting = false;
        try
        {
            for (var attempt = 1; ; attempt++)
            {
                try { return await RequestAsync(source, url, index, start, end).ConfigureAwait(false); }
                catch (IOException) when (DateTimeOffset.UtcNow < source.AvailableAt)
                {
                    attempt = 0; // no failure yet
                    await Task.Delay(AdPause, _disposeCts.Token).ConfigureAwait(false);
                    continue;
                }
                // Freshly resolved URLs sometimes return 403 for a moment before they are valid
                catch (IOException) when (attempt < 6) { }
                catch (HttpRequestException) when (attempt < 6 || WaitsForConnection)
                {
                    if (WaitsForConnection && !isWaiting && attempt > 1)
                    {
                        isWaiting = true;
                        if (Interlocked.Increment(ref _waiting) == 1) ConnectionLost?.Invoke();
                    }
                }
                var pause = TimeSpan.FromMilliseconds(250 * attempt);
                await Task.Delay(pause < LongestPause ? pause : LongestPause, _disposeCts.Token).ConfigureAwait(false);
            }
        }
        finally { if (isWaiting) Interlocked.Decrement(ref _waiting); }
    }

    /// <exception cref="HttpRequestException">There is no connection.</exception>
    /// <exception cref="IOException">The server refuses.</exception>
    private async Task<byte[]> RequestAsync(Source source, string url, long index, long start, long end)
    {
        using var stall = CancellationTokenSource.CreateLinkedTokenSource(_disposeCts.Token);
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            foreach (var (k, v) in source.Headers ?? new Dictionary<string, string>()) req.Headers.TryAddWithoutValidation(k, v);
            // Only the headers count for the time limit of the client: on a slow line half a megabyte takes longer than that
            stall.CancelAfter(StallTimeout);
            using var res = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, stall.Token).ConfigureAwait(false);
            if (!res.IsSuccessStatusCode)
                throw new IOException($"googlevideo returned {(int)res.StatusCode} for bytes {start}-{end}");
            using var body = await res.Content.ReadAsStreamAsync(stall.Token).ConfigureAwait(false);
            var bytes = new byte[end - start + 1];
            for (var filled = 0; filled < bytes.Length;)
            {
                stall.CancelAfter(StallTimeout);
                int read;
                try { read = await body.ReadAsync(bytes.AsMemory(filled), stall.Token).ConfigureAwait(false); }
                catch (IOException ex) { throw new HttpRequestException("The connection broke off.", ex); }
                if (read == 0) return bytes[..filled]; // the server has no more
                filled += read;
            }
            // Correct the file header of DASH m4a, otherwise Media Foundation reports the end at once
            if (index == 0 && FragmentedMp4.FixEditLists(bytes)) Log.Info("Fixed edit list in fragmented MP4");
            return bytes;
        }
        catch (OperationCanceledException ex) when (!_disposeCts.IsCancellationRequested)
        {
            throw new HttpRequestException("No more data arrives.", ex);
        }
    }

    public override void Flush() { }
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing && !_disposeCts.IsCancellationRequested)
        {
            _disposeCts.Cancel();
            _blocks.Clear();
        }
        base.Dispose(disposing);
    }
}
