using System.Net;
using System.Net.Sockets;
using YtmWindows.Core.Auth;
using YtmWindows.Core.InnerTube;
using YtmWindows.Core.Streams;

namespace YtmWindows.Core.Tests;

/// <summary>What happens without a connection to YouTube, and once it is back.</summary>
public class ConnectionTests
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(20);

    [Fact]
    public async Task Asks_only_after_a_loss_and_tells_once_that_it_is_back()
    {
        var asked = 0;
        var isUp = false;
        using var monitor = new ConnectionMonitor(_ => { Interlocked.Increment(ref asked); return Task.FromResult(Volatile.Read(ref isUp)); });
        var returned = new SemaphoreSlim(0);
        monitor.Returned += () => returned.Release();
        monitor.Hurry();
        Assert.Equal(0, asked);

        monitor.Lost();
        monitor.Lost();
        monitor.Hurry();
        for (var i = 0; i < 200 && Volatile.Read(ref asked) == 0; i++) await Task.Delay(10);
        Assert.True(monitor.IsLost);

        Volatile.Write(ref isUp, true);
        monitor.Hurry(); // instead of waiting for the next try
        Assert.True(await returned.WaitAsync(Limit));
        Assert.False(monitor.IsLost);
        Assert.Equal(0, returned.CurrentCount);
    }

    [Fact]
    public async Task A_probe_that_fails_counts_as_no_answer()
    {
        using var monitor = new ConnectionMonitor(_ => throw new HttpRequestException("no route"));
        Assert.False(await monitor.IsOnlineAsync());
    }

    public static TheoryData<Exception, bool> Errors => new()
    {
        { new HttpRequestException("no such host"), true },
        { new HttpRequestException("not found", null, HttpStatusCode.NotFound), false },
        { new TimeoutException(), true },
        { new TaskCanceledException("time limit of HttpClient", new TimeoutException()), true },
        { new OperationCanceledException(), false }, // by the user
        { new IOException("reset", new SocketException()), true },
        { new IOException("disk"), false },
        { new StreamResolveException("Failed to resolve 'www.youtube.com' ([Errno 11001] getaddrinfo failed)"), true },
        { new StreamResolveException("Private video"), false },
        { new AuthExpiredException(), false },
    };

    [Theory]
    [MemberData(nameof(Errors), DisableDiscoveryEnumeration = true)]
    public void Knows_a_lost_connection_from_other_errors(Exception error, bool expected) =>
        Assert.Equal(expected, ConnectionMonitor.IsConnectionError(error));

    [Theory]
    // As yt-dlp 2026.12.12 words it without a network, and behind a proxy that is down
    [InlineData("[youtube] a: Unable to download API page: HTTPSConnection(host='www.youtube.com', port=443): Failed to resolve 'www.youtube.com' ([Errno 11001] getaddrinfo failed)", StreamProblem.NoConnection)]
    [InlineData("[youtube] a: Unable to download API page: ('Unable to connect to proxy', NewConnectionError(\"Failed to establish a new connection: [WinError 10061]\"))", StreamProblem.NoConnection)]
    [InlineData("[youtube] a: Unable to download API page: HTTP Error 403: Forbidden", StreamProblem.Other)]
    [InlineData("[youtube] a: Unable to download API page: Read timed out.", StreamProblem.TimedOut)]
    public void The_words_of_ytdlp_are_understood(string message, StreamProblem expected) =>
        Assert.Equal(expected, new StreamResolveException(message).Problem);

    [Fact]
    public async Task A_page_that_gets_no_answer_in_time_fails_instead_of_looking_cancelled()
    {
        using var http = new HttpClient(new Server { Hangs = true }) { Timeout = TimeSpan.FromMilliseconds(100) };
        var client = new InnerTubeClient(http, new SessionService(new NoStore()));
        await Assert.ThrowsAsync<HttpRequestException>(() => client.BrowseAsync("FEmusic_home"));
        using var cancelled = new CancellationTokenSource(20);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.BrowseAsync("FEmusic_home", cancelled.Token));
    }

    // ---------- The song that is playing ----------

    private const int Size = 300_000;
    private static readonly Uri Url = new("https://x.googlevideo.com/videoplayback?a=1");

    [Fact]
    public async Task A_song_waits_for_the_connection_and_goes_on()
    {
        var server = new Server { IsDown = true };
        await using var stream = new RangedHttpStream(new HttpClient(server), Url, Size) { WaitsForConnection = true };
        var lost = new TaskCompletionSource();
        stream.ConnectionLost += () => lost.TrySetResult();
        var reading = stream.ReadExactlyAsync(new byte[Size]).AsTask();
        await lost.Task.WaitAsync(Limit);
        Assert.True(stream.IsWaiting);
        Assert.False(reading.IsCompleted);

        server.IsDown = false;
        await reading.WaitAsync(Limit);
        for (var i = 0; i < 200 && stream.IsWaiting; i++) await Task.Delay(10); // the other blocks
        Assert.False(stream.IsWaiting);
    }

    [Fact]
    public async Task A_song_that_is_told_to_give_up_fails()
    {
        await using var stream = new RangedHttpStream(new HttpClient(new Server { IsDown = true }), Url, Size) { WaitsForConnection = true };
        var lost = new TaskCompletionSource();
        stream.ConnectionLost += () => lost.TrySetResult();
        var reading = stream.ReadExactlyAsync(new byte[Size]).AsTask();
        await lost.Task.WaitAsync(Limit);
        stream.WaitsForConnection = false;
        await Assert.ThrowsAsync<HttpRequestException>(() => reading.WaitAsync(Limit));
    }

    [Fact]
    public async Task An_answer_that_stops_in_the_middle_is_asked_for_again()
    {
        var server = new Server { StallsOnce = true };
        await using var stream = new RangedHttpStream(new HttpClient(server), Url, 1000) { StallTimeout = TimeSpan.FromMilliseconds(200) };
        await stream.ReadExactlyAsync(new byte[1000]).AsTask().WaitAsync(Limit);
        Assert.Equal(2, server.Requests);
    }

    private sealed class Server : HttpMessageHandler
    {
        public volatile bool IsDown, Hangs, StallsOnce;
        public int Requests;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Interlocked.Increment(ref Requests);
            if (Hangs) await Task.Delay(Timeout.Infinite, ct);
            if (IsDown) throw new HttpRequestException("no such host");
            var range = request.RequestUri!.Query.Split("range=")[1].Split('-').Select(int.Parse).ToArray();
            var bytes = new byte[range[1] - range[0] + 1];
            if (!StallsOnce) return new(HttpStatusCode.OK) { Content = new ByteArrayContent(bytes) };
            StallsOnce = false;
            return new(HttpStatusCode.OK) { Content = new StreamContent(new Stalling()) };
        }
    }

    /// <summary>A few bytes and then nothing more.</summary>
    private sealed class Stalling() : MemoryStream(new byte[10])
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            if (Position == Length) await Task.Delay(Timeout.Infinite, ct);
            return await base.ReadAsync(buffer, ct);
        }
    }

    private sealed class NoStore : ISessionStore
    {
        public CookieSession? Load() => null;
        public void Save(CookieSession session) { }
        public void Delete() { }
    }
}
