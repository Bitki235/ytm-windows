using System.Net.Sockets;

namespace YtmWindows.Core.Streams;

public enum RuntimeStep
{
    /// <summary>Nothing to tell: there is a JavaScript runtime, or it is not known yet that there is none.</summary>
    None,
    Downloading,
    Failed,
}

/// <param name="Progress">Null until the first byte has arrived.</param>
public sealed record RuntimeState(RuntimeStep Step, DownloadProgress? Progress = null, Exception? Error = null);

/// <summary>
/// Gets a JavaScript runtime for yt-dlp if the PC has none, and knows what to tell the user about it. Without one only some
/// songs fail, with errors that point elsewhere ("Private video"). It outlives the page that shows it: the shell is built
/// again when the design changes.
/// </summary>
public sealed class RuntimeSetup(YtDlpManager manager, TimeProvider? time = null)
{
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly Lock _gate = new();
    private bool _running;
    private bool _missing;
    /// <summary>Someone waits for the answer; otherwise only a download that really gets going is worth a notice.</summary>
    private bool _visible;
    /// <summary>From when on the app tries it again by itself; null if that would be of no use.</summary>
    private DateTimeOffset? _retryAt;

    /// <summary>Time to find a runtime that the user has just installed, without a notice that flashes up.</summary>
    internal TimeSpan ShowAfter { get; init; } = TimeSpan.FromMilliseconds(300);
    internal static readonly TimeSpan RetryAfter = TimeSpan.FromMinutes(1);
    private int _percent;

    public RuntimeState State { get; private set; } = new(RuntimeStep.None);

    /// <summary>For every percent of the download too; not on the UI thread.</summary>
    public event Action? Changed;

    /// <summary>yt-dlp can use the sign-in from now on, which it could not do before. Not on the UI thread.</summary>
    public event Action? Provided;

    /// <summary>At the start of the app. Later calls do nothing.</summary>
    public Task StartAsync()
    {
        lock (_gate)
            if (_running || _missing) return Task.CompletedTask;
        return RunAsync(visible: true);
    }

    /// <summary>The user wants it to be tried now.</summary>
    public Task RetryAsync() => RunAsync(visible: true);

    /// <summary>
    /// The user is back in the window, perhaps from an installer or online again. Looks for a runtime every time, but
    /// downloads only after a while, and never again by itself what failed for another reason than the connection.
    /// </summary>
    public async Task ReturnAsync()
    {
        lock (_gate)
            if (_running || !_missing) return;
        if (_time.GetUtcNow() >= _retryAt || await Task.Run(() => manager.CheckJsRuntime().IsReady).ConfigureAwait(false))
            await RunAsync(visible: false).ConfigureAwait(false);
    }

    private async Task RunAsync(bool visible)
    {
        bool joins;
        lock (_gate)
        {
            joins = _running;
            _visible = visible || (joins && _visible);
            _running = true;
        }
        if (joins)
        {
            if (visible) ShowDownloading();
            return;
        }

        _percent = -1;
        manager.RuntimeProgress += OnProgress;
        try
        {
            var isReady = await Task.Run(() => manager.JsRuntime.IsReady).ConfigureAwait(false);
            if (isReady && !_missing)
            {
                End(new(RuntimeStep.None));
                return;
            }
            _missing = true;
            var download = Task.Run(manager.ProvideJsRuntimeAsync);
            if (await Task.WhenAny(download, Task.Delay(ShowAfter)).ConfigureAwait(false) != download && _visible) ShowDownloading();
            await download.ConfigureAwait(false);
            _missing = false;
            End(new(RuntimeStep.None));
            Provided?.Invoke();
        }
        catch (Exception ex)
        {
            Log.Error("Could not provide a JavaScript runtime", ex);
            _retryAt = IsConnection(ex) ? _time.GetUtcNow() + RetryAfter : null;
            End(new(RuntimeStep.Failed, Error: ex));
        }
        finally { manager.RuntimeProgress -= OnProgress; }
    }

    private void ShowDownloading()
    {
        lock (_gate)
        {
            if (!_running || State.Step == RuntimeStep.Downloading) return;
            State = new(RuntimeStep.Downloading);
        }
        Changed?.Invoke();
    }

    /// <summary>Comes several times per percent.</summary>
    private void OnProgress(DownloadProgress progress)
    {
        var percent = progress.Total is > 0 ? (int)(100 * progress.Received / progress.Total.Value) : 0;
        if (percent == _percent) return;
        _percent = percent;
        lock (_gate) State = new(RuntimeStep.Downloading, progress);
        Changed?.Invoke();
    }

    private void End(RuntimeState state)
    {
        lock (_gate)
        {
            _running = false;
            // The user knows already, and may have closed the notice
            if (state.Step == RuntimeStep.Failed && State.Step == RuntimeStep.Failed && !_visible) return;
            State = state;
        }
        Changed?.Invoke();
    }

    /// <summary>A wrong checksum, a full disk or a file that Windows blocks stay as they are, and each try costs over 40 MB.</summary>
    private static bool IsConnection(Exception ex) => ex is HttpRequestException or HttpIOException or OperationCanceledException
        or IOException { InnerException: SocketException } or StreamResolveException { Problem: StreamProblem.TimedOut };
}
