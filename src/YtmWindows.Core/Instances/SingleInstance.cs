using System.IO.Pipes;
using System.Text;

namespace YtmWindows.Core.Instances;

/// <summary>
/// The app runs once per data folder: two of them would write the same settings and sign-in and play over each other. The one that
/// has the lock answers on a pipe (<see cref="RunningApp"/>), so that a second start brings its window to the front. Test copies
/// with a folder of their own run beside it.
/// </summary>
/// <remarks>The lock belongs to the thread that claimed it: dispose of it there. Windows gives it back if the process just ends.</remarks>
public sealed class SingleInstance : IDisposable
{
    /// <summary>Longer than the app needs to close. After that the old one hangs and must not keep the user from starting the app.</summary>
    public static readonly TimeSpan Patience = TimeSpan.FromSeconds(10);

    private static readonly TimeSpan AskFor = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan BetweenTries = TimeSpan.FromMilliseconds(200);

    private readonly Mutex? _mutex;
    private readonly string _name;
    private readonly CancellationTokenSource _closing = new();
    private readonly TaskCompletionSource<Func<string, Task<bool>>> _listener = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private SingleInstance(string name, Mutex? mutex)
    {
        _name = name;
        _mutex = mutex;
        // Already before there is a window: a second start then does not have to wait for it
        _ = Task.Run(AnswerAsync);
    }

    /// <summary>False if the one before still hangs and this one runs all the same.</summary>
    public bool HasLock => _mutex is not null;

    /// <summary>
    /// Takes the folder. Null: another one has it and shows its window now, so this process has nothing to do. If the other one is
    /// just closing, or an update is about to replace it, this waits until it is gone.
    /// </summary>
    /// <param name="accepts">See <see cref="RunningApp.Ask"/>.</param>
    /// <param name="waits">Called before it waits for one that closes.</param>
    public static SingleInstance? Claim(string dataFolder, Func<int, bool>? accepts = null, TimeSpan? patience = null, Action? waits = null)
    {
        var name = RunningApp.NameFor(dataFolder);
        Mutex mutex;
        try { mutex = new Mutex(false, RunningApp.LockFor(dataFolder)); }
        catch (UnauthorizedAccessException) { return new SingleInstance(name, null); } // one with administrator rights: out of reach
        var until = Environment.TickCount64 + (long)(patience ?? Patience).TotalMilliseconds;
        while (true)
        {
            if (Take(mutex, TimeSpan.Zero)) return new SingleInstance(name, mutex);
            var left = TimeSpan.FromMilliseconds(Math.Max(0, until - Environment.TickCount64));
            if (RunningApp.Ask(dataFolder, RunningApp.Show, left < AskFor ? left : AskFor, accepts))
            {
                mutex.Dispose();
                return null;
            }
            waits?.Invoke();
            waits = null;
            if (Take(mutex, BetweenTries)) return new SingleInstance(name, mutex);
            if (Environment.TickCount64 < until) continue;
            mutex.Dispose();
            return new SingleInstance(name, null);
        }
    }

    private static bool Take(Mutex mutex, TimeSpan wait)
    {
        try { return mutex.WaitOne(wait); }
        catch (AbandonedMutexException) { return true; } // the one before was killed; the lock is ours now
    }

    /// <summary>
    /// Who does what is asked for (<see cref="RunningApp.Show"/>, <see cref="RunningApp.Quit"/>), on any thread. False means that it is
    /// too late because the app closes. What came in before is passed on now.
    /// </summary>
    public void Listen(Func<string, Task<bool>> listener) => _listener.TrySetResult(listener);

    /// <summary>The app closes: whoever starts it from now on waits for the lock instead of asking for a window that is about to go.</summary>
    public void StopAnswering() => _closing.Cancel();

    private async Task AnswerAsync()
    {
        while (!_closing.IsCancellationRequested)
        {
            try
            {
                using var pipe = new NamedPipeServerStream(_name, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(_closing.Token).ConfigureAwait(false);
                // One that connects and says nothing must not block the next one
                await AnswerAsync(pipe).WaitAsync(AskFor, _closing.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) { return; }
            catch (Exception ex) when (ex is IOException or TimeoutException or UnauthorizedAccessException)
            {
                Log.Error("Could not answer a second start", ex);
                try { await Task.Delay(BetweenTries, _closing.Token).ConfigureAwait(false); }
                catch (OperationCanceledException) { return; }
            }
        }
    }

    private async Task AnswerAsync(NamedPipeServerStream pipe)
    {
        await pipe.WriteAsync(Encoding.ASCII.GetBytes($"{Environment.ProcessId}\n")).ConfigureAwait(false);
        var request = await RunningApp.ReadLineAsync(pipe).ConfigureAwait(false);
        if (request is not (RunningApp.Show or RunningApp.Quit)) return;
        bool done;
        if (_listener.Task.IsCompletedSuccessfully) done = await (await _listener.Task.ConfigureAwait(false))(request).ConfigureAwait(false);
        else
        {
            // Still starting: the window comes anyway
            _ = PassOnAsync(request);
            done = true;
        }
        if (!done) return;
        await pipe.WriteAsync(Encoding.ASCII.GetBytes(RunningApp.Yes + "\n")).ConfigureAwait(false);
        if (OperatingSystem.IsWindows()) pipe.WaitForPipeDrain();
    }

    private async Task PassOnAsync(string request)
    {
        try { await (await _listener.Task.ConfigureAwait(false))(request).ConfigureAwait(false); }
        catch (Exception ex) { Log.Error($"Could not do what a second start asked for ({request})", ex); }
    }

    public void Dispose()
    {
        StopAnswering();
        if (_mutex is null) return;
        _mutex.ReleaseMutex();
        _mutex.Dispose();
    }
}
