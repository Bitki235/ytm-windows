using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using YtmWindows.Core.Auth;
using YtmWindows.Core.Streams;

namespace YtmWindows.Core.Tests;

public sealed class DenoManagerTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"ytm-deno-{Guid.NewGuid():N}");
    private readonly GitHub _github = new();
    private bool _runs = true;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string Bin => Directory.CreateDirectory(Path.Combine(_dir, "bin")).FullName;
    private string Exe => Path.Combine(Bin, "deno.exe");

    private DenoManager Create() => new(new HttpClient(_github), Bin) { Runs = (_, _) => Task.FromResult(_runs) };

    [Fact]
    public async Task Unpacks_the_latest_release_and_leaves_nothing_else_behind()
    {
        var progress = new List<DownloadProgress>();
        await Create().DownloadAsync(new Progress(progress.Add));
        Assert.Equal("deno 2.9.10", File.ReadAllText(Exe));
        Assert.Equal(["deno.exe", "deno.lastcheck"], Directory.GetFiles(Bin).Select(Path.GetFileName).Order());
        Assert.Equal(_github.Zip.Length, progress[^1].Received);
        Assert.Equal(_github.Zip.Length, progress[^1].Total);
        Assert.All(_github.Requests.Skip(1), r => Assert.Contains("/download/v2.9.10/", r)); // not "latest", that may change meanwhile
    }

    [Fact]
    public async Task Wrong_checksum_or_no_checksum_is_not_used()
    {
        _github.Sum = $"Hash : {new string('0', 64)}";
        await Assert.ThrowsAsync<StreamResolveException>(() => Create().DownloadAsync());
        _github.Sum = "not found";
        await Assert.ThrowsAsync<StreamResolveException>(() => Create().DownloadAsync());
        Assert.Empty(Directory.GetFiles(Bin));
    }

    [Fact]
    public async Task A_download_that_breaks_off_keeps_the_old_copy()
    {
        File.WriteAllText(Exe, "old");
        _github.BreakOff = true;
        await Assert.ThrowsAnyAsync<Exception>(() => Create().DownloadAsync());
        Assert.Equal("old", File.ReadAllText(Exe));
        Assert.Single(Directory.GetFiles(Bin));
    }

    [Fact]
    public async Task A_file_that_Windows_blocks_is_not_kept()
    {
        _runs = false;
        await Assert.ThrowsAsync<StreamResolveException>(() => Create().DownloadAsync());
        Assert.Empty(Directory.GetFiles(Bin));
    }

    [Fact]
    public async Task Updates_once_a_month_and_only_to_something_newer()
    {
        File.WriteAllText(Exe, "old");
        var deno = Create();
        await deno.UpdateIfDueAsync(new(2, 9, 10));
        Assert.Equal("old", File.ReadAllText(Exe));
        await deno.UpdateIfDueAsync(new(2, 9, 9)); // looked just now
        Assert.Equal("old", File.ReadAllText(Exe));
        Assert.Single(_github.Requests);

        File.SetLastWriteTimeUtc(Path.Combine(Bin, "deno.lastcheck"), DateTime.UtcNow.AddDays(-31));
        await deno.UpdateIfDueAsync(new(2, 9, 9));
        Assert.Equal("deno 2.9.10", File.ReadAllText(Exe));
    }

    [Fact]
    public async Task An_update_that_fails_is_tried_again()
    {
        File.WriteAllText(Exe, "old");
        _github.IsDown = true;
        await Create().UpdateIfDueAsync(new(2, 9, 9));
        Assert.Equal("old", File.ReadAllText(Exe));
        _github.IsDown = false;
        await Create().UpdateIfDueAsync(new(2, 9, 9));
        Assert.Equal("deno 2.9.10", File.ReadAllText(Exe));
    }

    // ---------- Together with yt-dlp ----------

    private YtDlpManager Manager(Func<JsRuntimeStatus>? installed = null) => new(new HttpClient(_github), Bin)
    {
        Deno = Create(),
        DetectJsRuntime = () => installed?.Invoke() ?? (File.Exists(Exe)
            ? new(JsRuntimeState.Ready, new("deno", Exe, new(2, 9, 10))) : JsRuntimeStatus.Missing),
    };

    [Fact]
    public async Task Nothing_is_downloaded_if_the_PC_has_a_runtime()
    {
        var node = new JsRuntimeStatus(JsRuntimeState.Ready, new("node", "node.exe", new(24, 0, 0)));
        Assert.Equal(node, await Manager(() => node).ProvideJsRuntimeAsync());
        Assert.Empty(_github.Requests);
    }

    [Fact]
    public async Task Everyone_waits_for_the_same_download()
    {
        _github.Gate = new();
        var manager = Manager();
        var progress = 0;
        manager.RuntimeProgress += _ => progress++;
        var first = manager.ProvideJsRuntimeAsync();
        var second = manager.ProvideJsRuntimeAsync();
        _github.Gate.SetResult();
        Assert.Equal(Exe, (await first).Runtime!.Path);
        Assert.Same(await first, await second);
        Assert.Equal(3, _github.Requests.Count); // latest version, checksum, file
        Assert.True(progress > 0);
    }

    [Fact]
    public async Task After_a_failure_the_next_try_starts_over()
    {
        _github.IsDown = true;
        var manager = Manager();
        await Assert.ThrowsAsync<HttpRequestException>(manager.ProvideJsRuntimeAsync);
        _github.IsDown = false;
        Assert.True((await manager.ProvideJsRuntimeAsync()).IsReady);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_song_waits_for_the_download_but_not_forever(bool arrives)
    {
        _github.Gate = new();
        var manager = Manager();
        File.WriteAllText(manager.ExePath, "");
        var session = new SessionService(new MemoryStore());
        session.SignIn(CookieSession.FromCookieHeader("SAPISID=secret"));
        var used = new List<IReadOnlyList<string>>();
        var resolver = new YtDlpResolver(manager, session, Path.Combine(_dir, "tmp"))
        {
            MaxRuntimeWait = arrives ? TimeSpan.FromMinutes(1) : TimeSpan.FromMilliseconds(50),
            Launcher = (_, args) => new Process(args, used),
        };
        var download = manager.ProvideJsRuntimeAsync();
        var song = resolver.ResolveAsync("a");
        if (arrives)
        {
            await Task.Delay(50);
            Assert.Empty(used);
            _github.Gate.SetResult();
        }
        await song;
        Assert.Equal(arrives, used[0].Contains($"deno:{Exe}"));
        if (!arrives) _github.Gate.SetResult();
        await download;
    }

    [Fact]
    public void Own_copy_keeps_its_files_in_the_folder_of_the_app()
    {
        var ytDlp = Path.Combine(Bin, "yt-dlp.exe");
        Assert.Equal(Path.Combine(Bin, "deno-cache"),
            ProcessRunner.StartInfo(ytDlp, ["--js-runtimes", $"deno:{Exe}"]).Environment["DENO_DIR"]);
        Assert.False(ProcessRunner.StartInfo(ytDlp, ["--js-runtimes", @"deno:C:\deno\deno.exe"]).Environment.ContainsKey("DENO_DIR"));
    }

    private sealed class Progress(Action<DownloadProgress> report) : IProgress<DownloadProgress>
    {
        public void Report(DownloadProgress value) => report(value);
    }

    private sealed class MemoryStore : ISessionStore
    {
        public CookieSession? Load() => null;
        public void Save(CookieSession session) { }
        public void Delete() { }
    }

    private sealed class Process(IReadOnlyList<string> args, List<IReadOnlyList<string>> used) : IYtDlpProcess
    {
        public bool HasExited => false;

        public Task<ProcessRunner.Result> RunAsync(string url, TimeSpan timeout, CancellationToken ct)
        {
            used.Add(args);
            return Task.FromResult(new ProcessRunner.Result(0, """{"url":"https://x.googlevideo.com/videoplayback?expire=1800000000"}""", ""));
        }

        public Task FinishAsync() => Task.CompletedTask;
    }

    /// <summary>The release page of Deno with one release.</summary>
    private sealed class GitHub : HttpMessageHandler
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
    }

    private sealed class BrokenStream : MemoryStream
    {
        public BrokenStream() : base(new byte[10]) { }
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default) =>
            Position > 0 ? throw new IOException("connection reset") : base.ReadAsync(buffer, ct);
    }
}
