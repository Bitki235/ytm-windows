using System.Net.NetworkInformation;
using System.Net.Sockets;
using YtmWindows.Core.Streams;

namespace YtmWindows.Core;

/// <summary>
/// Knows whether YouTube can be reached, once somebody has reported that it cannot, and tells when it is back. Then the page that is
/// open loads again and the song goes on without a click. While everything works it does nothing.
/// </summary>
/// <param name="probe">A small request; true if there was an answer of any kind.</param>
public sealed class ConnectionMonitor(Func<CancellationToken, Task<bool>> probe, TimeProvider? time = null) : IDisposable
{
    private static readonly TimeSpan FirstWait = TimeSpan.FromSeconds(2), LongestWait = TimeSpan.FromSeconds(30);
    /// <summary>Lost again so soon after its return: something is wrong that the probe does not see, so ask less often.</summary>
    internal static readonly TimeSpan Settled = TimeSpan.FromMinutes(1);

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly Lock _gate = new();
    private readonly CancellationTokenSource _stop = new();
    private TaskCompletionSource _hurry = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private TimeSpan _wait = FirstWait;
    private DateTimeOffset _returnedAt = DateTimeOffset.MinValue;

    public bool IsLost { get; private set; }

    /// <summary>Not on the UI thread.</summary>
    public event Action? Returned;

    /// <summary>Takes note of an error if the connection is the reason, and says so.</summary>
    public bool Report(Exception error)
    {
        if (!IsConnectionError(error)) return false;
        Lost();
        return true;
    }

    public void Lost()
    {
        lock (_gate)
        {
            if (IsLost || _stop.IsCancellationRequested) return;
            IsLost = true;
            if (_time.GetUtcNow() - _returnedAt > Settled) _wait = FirstWait;
        }
        Log.Info("No connection");
        NetworkChange.NetworkAddressChanged += OnNetworkChanged;
        _ = Task.Run(WaitAsync);
    }

    /// <summary>Something has happened that makes it worth asking at once, e.g. the user is back in the window.</summary>
    public void Hurry()
    {
        lock (_gate) _hurry.TrySetResult();
    }

    /// <summary>Asks once, for an error that may have another reason (a time limit).</summary>
    public async Task<bool> IsOnlineAsync()
    {
        try { return await probe(_stop.Token).ConfigureAwait(false); }
        catch (Exception) { return false; }
    }

    private void OnNetworkChanged(object? sender, EventArgs e) => Hurry();

    private async Task WaitAsync()
    {
        try
        {
            while (true)
            {
                Task hurry;
                TimeSpan wait;
                lock (_gate)
                {
                    if (_hurry.Task.IsCompleted) _hurry = new(TaskCreationOptions.RunContinuationsAsynchronously);
                    hurry = _hurry.Task;
                    wait = _wait;
                    _wait = _wait * 2 < LongestWait ? _wait * 2 : LongestWait;
                }
                await Task.WhenAny(Task.Delay(wait, _time, _stop.Token), hurry).ConfigureAwait(false);
                if (_stop.IsCancellationRequested) return;
                if (await IsOnlineAsync().ConfigureAwait(false)) break;
            }
        }
        finally { NetworkChange.NetworkAddressChanged -= OnNetworkChanged; }
        lock (_gate)
        {
            IsLost = false;
            _returnedAt = _time.GetUtcNow();
        }
        Log.Info("The connection is back");
        Returned?.Invoke();
    }

    /// <summary>No answer at all. An answer that says no (<see cref="HttpRequestException.StatusCode"/>) is none of these.</summary>
    public static bool IsConnectionError(Exception? error) => error switch
    {
        StreamResolveException song => song.Problem == StreamProblem.NoConnection,
        HttpRequestException { StatusCode: not null } => false,
        HttpRequestException or HttpIOException or SocketException or TimeoutException => true,
        OperationCanceledException or IOException => IsConnectionError(error.InnerException),
        _ => false,
    };

    public void Dispose() => _stop.Cancel();
}
