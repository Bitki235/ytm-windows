using YtmWindows.Core.Streams;

namespace YtmWindows.Core.Tests;

public sealed class JsRuntimesTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"ytm-js-{Guid.NewGuid():N}");
    private readonly Dictionary<string, Version?> _versions = [];
    private readonly List<string> _folders = [];

    public JsRuntimesTests() => Directory.CreateDirectory(_dir);

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string Install(string folder, string name, string? version)
    {
        var path = Path.Combine(_dir, folder, name + ".exe");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, "");
        _versions[path] = version is null ? null : Version.Parse(version);
        if (!_folders.Contains(Path.GetDirectoryName(path)!)) _folders.Add(Path.GetDirectoryName(path)!);
        return path;
    }

    private JsRuntimeStatus Detect() => JsRuntimes.Detect(_folders, (_, path) => _versions[path]);

    [Fact]
    public void Nothing_installed_is_missing()
    {
        _folders.Add(Path.Combine(_dir, "gone"));
        Assert.Equal(JsRuntimeStatus.Missing, Detect());
        Assert.Equal("not found", Detect().ToString());
    }

    [Theory]
    [InlineData("node", "22.0.0", JsRuntimeState.Ready)]
    [InlineData("node", "20.19.5", JsRuntimeState.Outdated)]
    [InlineData("deno", "2.3.0", JsRuntimeState.Ready)]
    [InlineData("deno", "2.2.12", JsRuntimeState.Outdated)]
    [InlineData("node", null, JsRuntimeState.Ready)]
    public void Version_must_be_one_that_ytdlp_accepts(string name, string? version, JsRuntimeState expected)
    {
        var path = Install("a", name, version);
        var status = Detect();
        Assert.Equal(expected, status.State);
        Assert.Equal(path, status.Runtime!.Path);
    }

    [Fact]
    public void Deno_comes_first_but_only_if_it_is_current()
    {
        var node = Install("node", "node", "24.0.0");
        var deno = Install("deno", "deno", "2.5.0");
        Assert.Equal(deno, Detect().Runtime!.Path);
        _versions[deno] = new(1, 40, 0);
        Assert.Equal(node, Detect().Runtime!.Path);
    }

    [Fact]
    public void A_newer_version_further_back_wins_over_an_outdated_one()
    {
        Install("old", "node", "18.20.4");
        var current = Install("new", "node", "22.18.0");
        Assert.Equal(current, Detect().Runtime!.Path);
    }

    [Fact]
    public void The_own_copy_only_fills_the_gap()
    {
        JsRuntimeStatus Both() => JsRuntimes.Detect(_folders, Path.Combine(_dir, "own"), (_, path) => _versions[path]);
        var own = Install("own", "deno", "2.5.0");
        _folders.Clear();
        Assert.Equal(own, Both().Runtime!.Path);
        var node = Install("node", "node", "18.20.4");
        Assert.Equal(own, Both().Runtime!.Path);
        _versions[node] = new(22, 18, 0);
        Assert.Equal(node, Both().Runtime!.Path);
        _versions[own] = _versions[node] = new(1, 0, 0); // then what the user has installed is worth a word
        Assert.Equal((JsRuntimeState.Outdated, node), (Both().State, Both().Runtime!.Path));
    }

    [Fact]
    public void Text_for_the_details_has_no_path()
    {
        Install("a", "node", "18.20.4");
        Assert.Equal("Node.js 18.20.4 (too old, 22.0.0 or later is needed)", Detect().ToString());
    }

    [Theory]
    [InlineData(0xC00D36FA, StreamProblem.NoSound)]
    [InlineData(0xC00D4E84, StreamProblem.NoSound)]
    [InlineData(0xC00D36C4, StreamProblem.Other)] // MF_E_UNSUPPORTED_BYTESTREAM_TYPE
    [InlineData(null, StreamProblem.Other)]
    public void Errors_of_the_player_are_understood(uint? code, StreamProblem expected) =>
        Assert.Equal(expected, PlayerErrors.Classify(unchecked((int?)code)));

    [Theory]
    [InlineData("This content isn't available, the current session has been rate-limited by YouTube", StreamProblem.RateLimited)]
    [InlineData("Sign in to confirm you’re not a bot", StreamProblem.RateLimited)]
    [InlineData("[youtube] x: Private video. Please sign in", StreamProblem.Private)]
    [InlineData("[youtube] x: Video unavailable. This video is not available", StreamProblem.Unavailable)]
    [InlineData("yt-dlp timed out.", StreamProblem.TimedOut)]
    [InlineData(@"[PYI-54164:ERROR] Failed to extract entry: Cryptodome\Cipher\_ARC4.pyd.", StreamProblem.NoSpace)]
    [InlineData("[Errno 28] No space left on device", StreamProblem.NoSpace)]
    [InlineData("Requested format is not available", StreamProblem.Other)]
    public void Messages_of_ytdlp_are_understood(string message, StreamProblem expected) =>
        Assert.Equal(expected, new StreamResolveException(message).Problem);
}
