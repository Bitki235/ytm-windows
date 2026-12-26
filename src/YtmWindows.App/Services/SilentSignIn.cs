using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;
using YtmWindows.Core;
using YtmWindows.Core.Auth;

namespace YtmWindows.App.Services;

/// <summary>
/// Works in the browser of the sign-in page without showing it. Renews the session without a sign-in screen: an invisible sign-in browser (same profile folder as the
/// sign-in page) goes through the Google sign-in; if the Google account is still signed in there, it delivers fresh cookies.
/// </summary>
public static class SilentSignIn
{
    // Same way as the sign-in button on music.youtube.com (see LoginPage)
    public const string LoginUrl =
        "https://accounts.google.com/ServiceLogin?ltmpl=music&service=youtube&passive=true" +
        "&continue=https%3A%2F%2Fwww.youtube.com%2Fsignin%3Faction_handle_signin%3Dtrue%26app%3Ddesktop" +
        "%26next%3Dhttps%253A%252F%252Fmusic.youtube.com%252F";

    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

    public static CookieSession ToSession(IEnumerable<CoreWebView2Cookie> cookies) => new()
    {
        Cookies = cookies.Select(c => new SessionCookie(
            c.Name, c.Value, c.Domain, c.Path,
            c.IsSession ? null : DateTimeOffset.FromUnixTimeMilliseconds((long)(c.Expires * 1000)),
            c.IsSecure, c.IsHttpOnly)).ToList(),
    };

    /// <summary>The attempt that is going on; null as its result ends it.</summary>
    private static TaskCompletionSource<CookieSession?>? _attempt;

    /// <summary>Runs on the UI thread; null if the Google account is no longer signed in in the browser.</summary>
    /// <param name="host">Where the browser goes; null once the window is closed.</param>
    public static Task<CookieSession?> RunAsync(DispatcherQueue ui, Func<Panel?> host) => OnUiAsync(ui, async () =>
    {
        // Never with an account the user has signed out of
        if (App.Services.GetRequiredService<BrowserSignOut>().IsPending) return null;
        var done = _attempt = new TaskCompletionSource<CookieSession?>();
        return await WithBrowserAsync(host, async browser =>
        {
            if (done.Task.IsCompleted) return null; // signed out meanwhile
            browser.NavigationCompleted += async (sender, _) =>
            {
                if (!Uri.TryCreate(sender.Source, UriKind.Absolute, out var uri)
                    || !uri.Host.Equals("music.youtube.com", StringComparison.OrdinalIgnoreCase)) return;
                var session = ToSession(await sender.CookieManager.GetCookiesAsync("https://music.youtube.com"));
                if (session.HasAuthCookies) done.TrySetResult(session);
            };
            browser.Navigate(LoginUrl);
            var finished = await Task.WhenAny(done.Task, Task.Delay(Timeout));
            return finished == done.Task ? done.Task.Result : null;
        });
    });

    /// <summary>Deletes cookies, cache and everything else the browser has stored, see <see cref="BrowserSignOut"/>.</summary>
    public static Task ForgetAsync(DispatcherQueue ui, Func<Panel?> host) => OnUiAsync(ui, async () =>
    {
        _attempt?.TrySetResult(null);
        return await WithBrowserAsync(host, async browser =>
        {
            await browser.Profile.ClearBrowsingDataAsync();
            return true;
        });
    });

    private static Task<T> OnUiAsync<T>(DispatcherQueue ui, Func<Task<T>> work)
    {
        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!ui.TryEnqueue(async () =>
        {
            try { tcs.SetResult(await work()); }
            catch (Exception ex) { tcs.SetException(ex); }
        })) tcs.SetException(new InvalidOperationException("The app is closing."));
        return tcs.Task;
    }

    private static async Task<T> WithBrowserAsync<T>(Func<Panel?> host, Func<CoreWebView2, Task<T>> work)
    {
        var panel = host() ?? throw new InvalidOperationException("The app is closing.");
        var web = new WebView2 { Width = 2, Height = 2, Opacity = 0, IsHitTestVisible = false, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
        panel.Children.Add(web);
        try
        {
            await web.EnsureCoreWebView2Async();
            // Null instead of an exception if the browser does not start or the window has been closed meanwhile
            return await work(web.CoreWebView2 ?? throw new InvalidOperationException("The browser did not start."));
        }
        finally
        {
            if (host() is not null) // once the window is closed, touching a control ends the app
            {
                panel.Children.Remove(web);
                web.Close();
            }
        }
    }
}
