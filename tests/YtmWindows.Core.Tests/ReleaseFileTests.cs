using System.Net;
using System.Security.Cryptography;
using YtmWindows.Core.Streams;

namespace YtmWindows.Core.Tests;

public sealed class ReleaseFileTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"ytm-file-{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    [Fact]
    public async Task A_slow_download_may_take_longer_than_the_client_allows_for_a_request()
    {
        var target = Path.Combine(_dir, "tool.exe");
        var sha256 = Convert.ToHexString(SHA256.HashData(new byte[8]));
        using var http = new HttpClient(new Slow(TimeSpan.FromMilliseconds(100))) { Timeout = TimeSpan.FromMilliseconds(400) };
        await ReleaseFile.DownloadAsync(http, "https://example.org/tool.exe", sha256, target, stallTimeout: TimeSpan.FromSeconds(20));
        Assert.Equal(8, new FileInfo(target).Length);
    }

    [Fact]
    public async Task A_download_that_stands_still_ends()
    {
        using var http = new HttpClient(new Slow(TimeSpan.FromMinutes(1)));
        var ex = await Assert.ThrowsAsync<StreamResolveException>(() => ReleaseFile.DownloadAsync(http, "https://example.org/tool.exe",
            new string('0', 64), Path.Combine(_dir, "tool.exe"), stallTimeout: TimeSpan.FromMilliseconds(100)));
        Assert.Equal(StreamProblem.TimedOut, ex.Problem);
        Assert.Empty(Directory.GetFiles(_dir));
    }

    [Theory]
    [InlineData(0x80070070)]
    [InlineData(0x80070027)]
    public async Task A_full_disk_has_a_name_and_leaves_nothing_behind(uint code)
    {
        using var http = new HttpClient(new Slow(TimeSpan.Zero, new IOException("There is not enough space on the disk.", unchecked((int)code))));
        var ex = await Assert.ThrowsAsync<StreamResolveException>(() => ReleaseFile.DownloadAsync(http, "https://example.org/tool.exe",
            new string('0', 64), Path.Combine(_dir, "tool.exe")));
        Assert.Equal(StreamProblem.NoSpace, ex.Problem);
        Assert.Empty(Directory.GetFiles(_dir));
    }

    [Theory]
    [InlineData("no sum")]
    [InlineData("0000000000000000000000000000000000000000000000000000000000000000 a\n1111111111111111111111111111111111111111111111111111111111111111 b")]
    public void Only_a_sum_that_stands_alone_is_trusted(string text) => Assert.Null(ReleaseFile.FindSha256(text));

    /// <summary>Eight bytes, one at a time.</summary>
    private sealed class Slow(TimeSpan pause, IOException? error = null) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new SlowStream(pause, error)) });
    }

    private sealed class SlowStream(TimeSpan pause, IOException? error) : MemoryStream(new byte[8])
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            await Task.Delay(pause, ct);
            if (error is not null && Position > 0) throw error;
            return await base.ReadAsync(buffer[..1], ct);
        }
    }
}
