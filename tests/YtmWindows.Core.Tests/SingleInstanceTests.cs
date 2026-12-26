using System.Collections.Concurrent;
using YtmWindows.Core.Instances;

namespace YtmWindows.Core.Tests;

public sealed class SingleInstanceTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"ytm-instance-{Guid.NewGuid():N}");
    private readonly List<Copy> _copies = [];

    /// <summary>The lock belongs to a thread, so every copy of the app gets one of its own that lives as long as the copy.</summary>
    private sealed class Copy
    {
        private readonly BlockingCollection<Action> _work = [];
        private readonly Thread _thread;

        public Copy()
        {
            _thread = new Thread(() => { foreach (var next in _work.GetConsumingEnumerable()) next(); }) { IsBackground = true };
            _thread.Start();
        }

        public SingleInstance? Instance { get; private set; }

        public Task Do(Action action)
        {
            var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            _work.Add(() =>
            {
                try { action(); done.SetResult(); }
                catch (Exception ex) { done.SetException(ex); }
            });
            return done.Task;
        }

        public Task ClaimAsync(string folder, TimeSpan? patience = null) => Do(() => Instance = SingleInstance.Claim(folder, patience: patience));

        public Task CloseAsync() => Do(() => { Instance?.Dispose(); Instance = null; });

        /// <summary>As if the process was killed.</summary>
        public void Kill()
        {
            _work.CompleteAdding();
            _thread.Join();
        }
    }

    private Copy Start()
    {
        var copy = new Copy();
        _copies.Add(copy);
        return copy;
    }

    public void Dispose()
    {
        foreach (var copy in _copies)
        {
            try { copy.CloseAsync().Wait(); }
            catch (InvalidOperationException) { } // killed
        }
    }

    [Theory]
    [InlineData(@"C:\Users\me\AppData\Local\YtmWindows\")]
    [InlineData(@"c:\users\ME\appdata\local\ytmwindows")]
    [InlineData(@"C:\Users\me\AppData\Local\Other\..\YtmWindows")]
    public void The_same_folder_has_one_name_however_it_is_written(string folder) =>
        Assert.Equal(RunningApp.NameFor(@"C:\Users\me\AppData\Local\YtmWindows"), RunningApp.NameFor(folder));

    [Fact]
    public async Task A_second_start_shows_the_window_of_the_first_and_ends()
    {
        var (first, second) = (Start(), Start());
        await first.ClaimAsync(_folder);
        var requests = new ConcurrentQueue<string>();
        first.Instance!.Listen(request => { requests.Enqueue(request); return Task.FromResult(true); });

        await second.ClaimAsync(_folder);

        Assert.True(first.Instance.HasLock);
        Assert.Null(second.Instance);
        Assert.Equal([RunningApp.Show], requests);
    }

    [Fact]
    public async Task Another_data_folder_runs_beside_it()
    {
        var (first, second) = (Start(), Start());
        await first.ClaimAsync(_folder);
        await second.ClaimAsync(_folder + "-2");
        Assert.True(second.Instance!.HasLock);
    }

    [Fact]
    public async Task A_second_start_does_not_wait_for_a_first_one_without_a_window_yet()
    {
        var (first, second) = (Start(), Start());
        await first.ClaimAsync(_folder);
        await second.ClaimAsync(_folder);
        Assert.Null(second.Instance);

        // It may start without a window, so it has to hear of it later on
        var shown = new TaskCompletionSource<string>();
        first.Instance!.Listen(request => { shown.SetResult(request); return Task.FromResult(true); });
        Assert.Equal(RunningApp.Show, await shown.Task.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public async Task A_start_while_the_first_one_closes_waits_and_takes_over()
    {
        var (first, second) = (Start(), Start());
        await first.ClaimAsync(_folder);
        first.Instance!.Listen(_ => Task.FromResult(false)); // too late, the window is about to go

        var claim = second.ClaimAsync(_folder);
        await Task.Delay(300);
        Assert.False(claim.IsCompleted);
        await first.CloseAsync();
        await claim.WaitAsync(TimeSpan.FromSeconds(8));

        Assert.True(second.Instance!.HasLock);
    }

    [Fact]
    public async Task Whoever_closes_does_not_answer_any_more()
    {
        var (first, second) = (Start(), Start());
        await first.ClaimAsync(_folder);
        var asked = false;
        first.Instance!.Listen(_ => { asked = true; return Task.FromResult(true); });
        first.Instance.StopAnswering();

        await second.ClaimAsync(_folder, TimeSpan.FromMilliseconds(400));

        Assert.False(asked);
        Assert.False(second.Instance!.HasLock); // the first one hangs: the app starts all the same
    }

    [Fact]
    public async Task A_killed_app_leaves_the_folder_free()
    {
        var (first, second) = (Start(), Start());
        await first.ClaimAsync(_folder);
        first.Instance!.StopAnswering();
        first.Kill();
        await second.ClaimAsync(_folder);
        Assert.True(second.Instance!.HasLock);
    }

    [Fact]
    public async Task Several_starts_at_once_leave_one()
    {
        var copies = Enumerable.Range(0, 6).Select(_ => Start()).ToList();
        await Task.WhenAll(copies.Select(c => c.ClaimAsync(_folder)));
        Assert.Single(copies, c => c.Instance is not null);
    }

    [Fact]
    public async Task The_installer_only_asks_the_app_it_is_about_to_replace()
    {
        var first = Start();
        await first.ClaimAsync(_folder);
        var requests = new ConcurrentQueue<string>();
        first.Instance!.Listen(request => { requests.Enqueue(request); return Task.FromResult(true); });

        Assert.False(RunningApp.Ask(_folder, RunningApp.Quit, TimeSpan.FromSeconds(3), _ => false));
        Assert.Empty(requests);
        Assert.True(RunningApp.Ask(_folder, RunningApp.Quit, TimeSpan.FromSeconds(3), process => process == Environment.ProcessId));
        Assert.Equal([RunningApp.Quit], requests);
    }

    [Fact]
    public async Task An_app_is_only_there_while_it_runs()
    {
        Assert.False(RunningApp.IsThere(_folder));
        Assert.False(RunningApp.Ask(_folder, RunningApp.Quit, TimeSpan.FromMilliseconds(100)));
        var first = Start();
        await first.ClaimAsync(_folder);
        Assert.True(RunningApp.IsThere(_folder));
        await first.CloseAsync();
        Assert.False(RunningApp.IsThere(_folder));
    }
}
