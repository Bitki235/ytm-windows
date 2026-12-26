using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;

namespace YtmWindows.Core.Tests;

/// <summary>The release page of Deno with one release.</summary>
internal sealed class GitHubStub : HttpMessageHandler
{
    public byte[] Zip { get; } = MakeZip();
    public string? Sum { get; set; }
    public bool IsDown { get; set; }
    public bool BreakOff { get; set; }
    /// <summary>Holds the file back until it is released.</summary>
    public TaskCompletionSource? Gate { get; set; }
    public List<string> Requests { get; } = [];

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var address = request.RequestUri!.AbsoluteUri;
        lock (Requests) Requests.Add(address);
        if (IsDown) return new(HttpStatusCode.ServiceUnavailable);
        if (address.EndsWith("/latest"))
        {
            Assert.Equal(HttpMethod.Head, request.Method);
            return new(HttpStatusCode.OK) { RequestMessage = new(HttpMethod.Head, "https://github.com/denoland/deno/releases/tag/v2.9.10") };
        }
        if (address.EndsWith(".sha256sum"))
        {
            // Written by PowerShell for the Windows files
            var text = Sum ?? $"\r\nAlgorithm : SHA256\r\nHash      : {Convert.ToHexString(SHA256.HashData(Zip))}\r\nPath      : C:\\a\\deno.zip\r\n\r\n";
            return new(HttpStatusCode.OK) { Content = new StringContent(text) };
        }
        Assert.EndsWith("-pc-windows-msvc.zip", address);
        if (Gate is { } gate) await gate.Task.WaitAsync(ct);
        return new(HttpStatusCode.OK) { Content = BreakOff ? new StreamContent(new BrokenStream()) : new ByteArrayContent(Zip) };
    }

    private static byte[] MakeZip()
    {
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create))
        using (var entry = archive.CreateEntry("deno.exe").Open())
            entry.Write(Encoding.UTF8.GetBytes("deno 2.9.10"));
        return stream.ToArray();
    }

    private sealed class BrokenStream : MemoryStream
    {
        public BrokenStream() : base(new byte[10]) { }
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default) =>
            Position > 0 ? throw new IOException("connection reset") : base.ReadAsync(buffer, ct);
    }
}
