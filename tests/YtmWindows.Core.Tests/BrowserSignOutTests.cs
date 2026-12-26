using YtmWindows.Core.Auth;
using YtmWindows.Core.Settings;

namespace YtmWindows.Core.Tests;

public sealed class BrowserSignOutTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("ytm-signout").FullName;
    private string File => Path.Combine(_dir, "settings.json");

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private SettingsStore Settings()
    {
        var store = new SettingsStore(File);
        store.Load();
        return store;
    }

    [Fact]
    public async Task Without_signing_out_the_browser_is_left_alone()
    {
        var cleared = 0;
        var signOut = new BrowserSignOut(Settings()) { Clear = () => { cleared++; return Task.CompletedTask; } };

        Assert.True(await signOut.RunAsync());

        Assert.Equal(0, cleared);
    }

    [Fact]
    public async Task The_wish_outlives_the_app_until_the_browser_has_forgotten()
    {
        new BrowserSignOut(Settings()).Request(); // and the app is closed

        var failing = new BrowserSignOut(Settings()) { Clear = () => throw new InvalidOperationException("no browser") };
        Assert.True(failing.IsPending);
        Assert.False(await failing.RunAsync());

        var working = new BrowserSignOut(Settings()) { Clear = () => Task.CompletedTask };
        Assert.True(working.IsPending);
        Assert.True(await working.RunAsync());
        Assert.False(working.IsPending);
        Assert.False(new BrowserSignOut(Settings()).IsPending);
    }

    [Fact]
    public async Task Signing_in_waits_for_the_attempt_that_is_going_on()
    {
        var browser = new TaskCompletionSource();
        var cleared = 0;
        var signOut = new BrowserSignOut(Settings()) { Clear = () => { cleared++; return browser.Task; } };
        signOut.Request();

        var first = signOut.RunAsync();
        var second = signOut.RunAsync();
        Assert.False(second.IsCompleted);
        browser.SetResult();

        Assert.True(await first);
        Assert.True(await second);
        Assert.Equal(1, cleared);
    }

    [Fact]
    public async Task A_browser_that_hangs_does_not_block_for_good()
    {
        var signOut = new BrowserSignOut(Settings())
        {
            Limit = TimeSpan.FromMilliseconds(50),
            Clear = () => new TaskCompletionSource().Task,
        };
        signOut.Request();

        Assert.False(await signOut.RunAsync());

        Assert.True(signOut.IsPending);
    }
}
