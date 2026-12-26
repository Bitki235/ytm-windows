using YtmWindows.Core.Streams;

namespace YtmWindows.Core.Tests;

public sealed class RuntimeSetupTests : IDisposable
{
    private readonly string _bin = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), $"ytm-runtime-{Guid.NewGuid():N}")).FullName;
    private readonly GitHubStub _github = new();
    private readonly ManualTime _time = new();
    private readonly List<RuntimeStep> _steps = [];
    private bool _nodeInstalled;
    private bool _runs = true;
    private int _provided;

    public void Dispose() => Directory.Delete(_bin, recursive: true);

    private RuntimeSetup Create(TimeSpan? showAfter = null)
    {
        var http = new HttpClient(_github);
        var exe = Path.Combine(_bin, "deno.exe");
        var manager = new YtDlpManager(http, _bin)
        {
            Deno = new(http, _bin) { Runs = (_, _) => Task.FromResult(_runs) },
            DetectJsRuntime = () => _nodeInstalled ? new(JsRuntimeState.Ready, new("node", "node.exe", new(24, 0, 0)))
                : File.Exists(exe) ? new(JsRuntimeState.Ready, new("deno", exe, new(2, 9, 10))) : JsRuntimeStatus.Missing,
        };
        var setup = new RuntimeSetup(manager, _time) { ShowAfter = showAfter ?? TimeSpan.FromMinutes(1) };
        setup.Changed += () => { lock (_steps) if (_steps.LastOrDefault() != setup.State.Step) _steps.Add(setup.State.Step); };
        setup.Provided += () => _provided++;
        return setup;
    }

    [Fact]
    public async Task Says_nothing_if_the_PC_has_a_runtime()
    {
        _nodeInstalled = true;
        var setup = Create();
        await setup.StartAsync();
        await setup.ReturnAsync();
        Assert.Equal(RuntimeStep.None, setup.State.Step);
        Assert.Empty(_steps);
        Assert.Empty(_github.Requests);
        Assert.Equal(0, _provided);
    }

    [Fact]
    public async Task Downloads_a_missing_runtime_once()
    {
        var setup = Create();
        await setup.StartAsync();
        Assert.Equal([RuntimeStep.Downloading, RuntimeStep.None], _steps);
        Assert.Equal(1, _provided);
        var requests = _github.Requests.Count;
        await setup.StartAsync();
        await setup.ReturnAsync();
        Assert.Equal(requests, _github.Requests.Count);
    }

    [Fact]
    public async Task Shows_a_download_that_has_not_got_going_yet()
    {
        _github.Gate = new();
        var setup = Create(TimeSpan.Zero);
        var shown = new TaskCompletionSource();
        setup.Changed += () => shown.TrySetResult();
        var run = setup.StartAsync();
        await shown.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(new(RuntimeStep.Downloading), setup.State);
        _github.Gate.SetResult();
        await run;
        Assert.Equal(RuntimeStep.None, setup.State.Step);
    }

    [Fact]
    public async Task Without_a_connection_it_tries_again_after_a_minute_and_does_not_repeat_the_notice()
    {
        _github.IsDown = true;
        var setup = Create();
        await setup.StartAsync();
        var failure = setup.State;
        Assert.IsType<HttpRequestException>(failure.Error);

        await setup.ReturnAsync(); // too early
        await setup.StartAsync(); // another page
        Assert.Single(_github.Requests);
        _time.Now += RuntimeSetup.RetryAfter;
        await setup.ReturnAsync();
        Assert.Equal(2, _github.Requests.Count);
        Assert.Same(failure, setup.State);

        _github.IsDown = false;
        await setup.ReturnAsync(); // the last try was just now
        Assert.Same(failure, setup.State);
        _time.Now += RuntimeSetup.RetryAfter;
        await setup.ReturnAsync();
        Assert.Equal(RuntimeStep.None, setup.State.Step);
        Assert.Equal(1, _provided);
    }

    [Fact]
    public async Task Finds_a_runtime_the_user_has_installed_at_once()
    {
        _github.IsDown = true;
        var setup = Create();
        await setup.StartAsync();
        _nodeInstalled = true;
        await setup.ReturnAsync();
        Assert.Equal([RuntimeStep.Failed, RuntimeStep.None], _steps);
        Assert.Single(_github.Requests);
        Assert.Equal(1, _provided);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_file_that_is_no_good_is_only_downloaded_again_if_the_user_asks(bool blocked)
    {
        if (blocked) _runs = false;
        else _github.Sum = new string('0', 64);
        var setup = Create();
        await setup.StartAsync();
        Assert.Equal(RuntimeStep.Failed, setup.State.Step);
        var requests = _github.Requests.Count;
        _time.Now += TimeSpan.FromDays(1);
        await setup.ReturnAsync();
        Assert.Equal(requests, _github.Requests.Count);

        var failure = setup.State;
        await setup.RetryAsync();
        Assert.NotSame(failure, setup.State); // an answer for the click
        Assert.Equal(RuntimeStep.Failed, setup.State.Step);
        (_runs, _github.Sum) = (true, null);
        await setup.RetryAsync();
        Assert.Equal(RuntimeStep.None, setup.State.Step);
    }

    private sealed class ManualTime : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 26, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }
}
