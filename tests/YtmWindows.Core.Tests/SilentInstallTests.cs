using YtmWindows.Setup;

namespace YtmWindows.Core.Tests;

/// <summary>Installing without a window: nobody is there to say that a folder is the wrong one.</summary>
public class SilentInstallTests : IDisposable
{
    private const string Id = "ytm-windows";
    private readonly string _dir = Directory.CreateTempSubdirectory("ytm-silent-").FullName;

    public void Dispose() => Directory.Delete(_dir, true);

    private string Installation(string name)
    {
        var folder = Path.Combine(_dir, name);
        Directory.CreateDirectory(Path.Combine(folder, "current"));
        File.WriteAllText(Path.Combine(folder, "Update.exe"), "x");
        File.WriteAllText(Path.Combine(folder, "current", "sq.version"), $"<package><metadata><id>{Id}</id><version>0.8.0</version></metadata></package>");
        return folder;
    }

    private InstallTarget Target(InstallTarget usual, params string[] args) => SilentInstall.Parse(["--silent", .. args])!.Target(usual, Id);

    [Theory]
    [InlineData("--installto", @"C:\My Apps\YTM", "--log", @"C:\Logs\a.log")]
    [InlineData("-t", @"C:\My Apps\YTM", "-l", @"C:\Logs\a.log")]
    [InlineData(@"--installto=C:\My Apps\YTM", @"--log=C:\Logs\a.log", "--verbose", "-v")]
    public void Folder_and_log_are_read_in_every_spelling(params string[] args)
    {
        var run = SilentInstall.Parse(["-s", .. args]);
        Assert.Equal(@"C:\My Apps\YTM", run?.Folder);
        Assert.Equal(@"C:\Logs\a.log", run?.Log);
    }

    [Fact]
    public void A_folder_with_a_backslash_at_the_end_is_understood() => // the shell makes "C:\Apps\" into this
        Assert.Equal(@"C:\Apps", SilentInstall.Parse(["--silent", "--installto", "C:\\Apps\""])!.Folder);

    [Theory]
    [InlineData("--installto")]
    [InlineData("--installto", "")]
    [InlineData("--installto", "--log")]
    [InlineData("--installto", "C:\\Apps\" --log C:\\a.log")]
    [InlineData("--installdir", @"C:\Apps")]
    [InlineData("--silent=yes")]
    [InlineData(@"C:\Apps")]
    public void Anything_unclear_stops_the_installation(params string[] args) =>
        Assert.Null(SilentInstall.Parse(["--silent", .. args]));

    [Fact]
    public void Without_a_folder_an_update_goes_to_the_installation_that_is_there()
    {
        var existing = InstallTarget.Inspect(Installation("Music"), Id);
        Assert.Same(existing, Target(existing));
    }

    [Fact]
    public void A_folder_with_other_files_is_refused()
    {
        var games = Directory.CreateDirectory(Path.Combine(_dir, "Games")).FullName;
        File.WriteAllText(Path.Combine(games, "save.dat"), "x");
        Assert.False(Target(InstallTarget.Default(_dir, Id), "--installto", games).CanInstall);
    }

    [Fact]
    public void Remains_in_the_default_folder_do_not_stop_the_installation_if_it_is_named()
    {
        var folder = Directory.CreateDirectory(Path.Combine(_dir, Id)).FullName;
        File.WriteAllText(Path.Combine(folder, "left.txt"), "x");
        Assert.True(Target(InstallTarget.Default(_dir, Id), "--installto", folder.ToUpperInvariant() + @"\").CanInstall);
    }
}
