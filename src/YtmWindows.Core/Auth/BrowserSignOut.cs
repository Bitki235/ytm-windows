using YtmWindows.Core.Settings;

namespace YtmWindows.Core.Auth;

/// <summary>
/// The browser of the sign-in page keeps the Google account, which is what lets the session be renewed silently. After the user
/// has signed out it must be forgotten there too, or the next "Sign in" would need no password. That can fail (the app is closed at
/// once, the browser does not start), so the wish is in the settings file until it is fulfilled, and until then nobody may use
/// the account in the browser.
/// </summary>
public sealed class BrowserSignOut(SettingsStore settings)
{
    /// <summary>Longer than a browser needs to start on a slow computer.</summary>
    public TimeSpan Limit { get; init; } = TimeSpan.FromSeconds(30);

    private readonly Lock _gate = new();
    private Task<bool>? _running;

    /// <summary>Deletes everything the browser has stored and ends a silent sign-in that is going on. Throws if that fails.</summary>
    public Func<Task>? Clear { get; set; }

    public bool IsPending => settings.Current.ForgetBrowser;

    /// <summary>To be called before the session is deleted: if the app ends in between, the next start still knows.</summary>
    public void Request() => settings.Update(s => s with { ForgetBrowser = true });

    /// <summary>True once the browser knows no account any more. Simultaneous callers share one attempt.</summary>
    public Task<bool> RunAsync()
    {
        lock (_gate)
        {
            if (!IsPending) return Task.FromResult(true);
            return _running ??= TryAsync();
        }
    }

    private async Task<bool> TryAsync()
    {
        await Task.Yield(); // _running is set before the attempt ends
        try
        {
            if (Clear is not { } clear) return false;
            await clear().WaitAsync(Limit).ConfigureAwait(false);
            settings.Update(s => s with { ForgetBrowser = false });
            Log.Info("The sign-in browser has forgotten the account");
            return true;
        }
        catch (Exception ex)
        {
            Log.Error("The sign-in browser could not forget the account, trying again before the next sign-in", ex);
            return false;
        }
        finally
        {
            lock (_gate) _running = null;
        }
    }
}
