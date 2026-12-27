using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.Win32;
using Windows.ApplicationModel.DataTransfer;
using Windows.System;
using Windows.UI.ViewManagement;
using YtmWindows.App.ViewModels;
using YtmWindows.Core;
using YtmWindows.Core.Auth;
using YtmWindows.Core.Reports;
using YtmWindows.Core.Settings;
using YtmWindows.Core.Streams;
using YtmWindows.Core.Updates;

namespace YtmWindows.App.Helpers;

/// <summary>
/// "Report a problem": shows what a bug report needs, for the user to read, change and copy. Sending it is up to them, the app
/// only opens the form in the browser and does not even fill it in.
/// </summary>
public static class ReportDialog
{
    private static readonly Uri Form = new($"{VelopackUpdateClient.RepositoryUrl}/issues/new?template=bug_report.yml");

    public static async Task ShowAsync(XamlRoot root)
    {
        var report = await CreateAsync();
        var box = new TextBox
        {
            AcceptsReturn = true, // before the text, or only its first line is taken
            Text = report,
            TextWrapping = TextWrapping.Wrap,
            IsSpellCheckEnabled = false,
            FontFamily = new FontFamily("Consolas"),
            FontSize = 12,
            Height = Math.Clamp(root.Size.Height - 330, 120, 420),
        };
        AutomationProperties.SetName(box, Loc.Get("Report_Text"));
        ScrollViewer.SetVerticalScrollBarVisibility(box, ScrollBarVisibility.Auto);
        var hint = new TextBlock
        {
            Text = Loc.Get("Report_Hint"),
            TextWrapping = TextWrapping.Wrap,
            Style = (Style)Application.Current.Resources["SecondaryTextStyle"],
            MaxLines = 0,
        };
        var dialog = new ContentDialog
        {
            XamlRoot = root,
            Title = Loc.Get("Report_Title"),
            Content = new StackPanel { Spacing = 12, Width = Math.Clamp(root.Size.Width - 120, 320, 640), Children = { hint, box } },
            PrimaryButtonText = Loc.Get("Report_Copy"),
            SecondaryButtonText = Loc.Get("Report_Form"),
            CloseButtonText = Loc.Get("Dialog.Close"),
            DefaultButton = ContentDialogButton.Primary,
        };
        dialog.Resources["ContentDialogMaxWidth"] = 760.0;
        // Both stay in the dialog: first copy, then open the form
        dialog.PrimaryButtonClick += (_, e) =>
        {
            e.Cancel = true;
            var data = new DataPackage();
            data.SetText(box.Text.ReplaceLineEndings());
            Clipboard.SetContent(data);
            dialog.PrimaryButtonText = Loc.Get("Notice_Copied");
        };
        box.TextChanged += (sender, e) => dialog.PrimaryButtonText = Loc.Get("Report_Copy");
        dialog.SecondaryButtonClick += (sender, e) =>
        {
            e.Cancel = true;
            _ = Launcher.LaunchUriAsync(Form);
        };
        await PlaylistDialogs.ShowAsync(dialog);
    }

    private static async Task<string> CreateAsync()
    {
        var services = App.Services;
        var settings = services.GetRequiredService<SettingsStore>().Current;
        var ytDlp = services.GetRequiredService<YtDlpManager>();
        var isInstalled = services.GetRequiredService<UpdateService>().IsInstalled;
        var isSignedIn = services.GetRequiredService<SessionService>().Current is not null;
        var account = services.GetRequiredService<ShellViewModel>().Account;
        var scaling = $"{Percent(App.MainWindow.Scale)}, screens {string.Join(" and ", Screens())}, text {Percent(new UISettings().TextScaleFactor)}";
        // The log can have two megabytes
        return await Task.Run(() => new ProblemReport
        {
            AppVersion = App.Version,
            // Arrays: WinRT wants a concrete type (CsWinRT1032)
            Facts = new (string, string)[]
            {
                ("App", $"{(isInstalled ? "installed" : "portable or own build")}, {RuntimeInformation.ProcessArchitecture}"),
                ("Windows", WindowsVersion()),
                ("yt-dlp", FileVersion(ytDlp.ExePath)),
                ("JavaScript runtime", ytDlp.JsRuntime.ToString()),
                ("Design", settings.Design.ToString()),
                ("Scaling", scaling),
                ("Language", settings.UiLanguage ?? Loc.ResolveSystem()),
                ("Signed in", isSignedIn ? "yes" : "no"),
            },
            Log = Log.Read(),
            PrivateWords = new[] { Environment.UserName, Environment.MachineName, Environment.UserDomainName,
                account?.Name ?? "", settings.PhoneName ?? "" },
        }.ToString());
    }

    private static string Percent(double factor) => string.Create(CultureInfo.InvariantCulture, $"{factor * 100:0} %");

    /// <summary>"2560 × 1440 at 125 %" for each one: some faults only show when they differ.</summary>
    private static List<string> Screens()
    {
        var found = new List<string>();
        var areas = DisplayArea.FindAll(); // no foreach: its enumerator throws
        for (var i = 0; i < areas.Count; i++)
        {
            var size = areas[i].OuterBounds;
            var scale = GetDpiForMonitor(Win32Interop.GetMonitorFromDisplayId(areas[i].DisplayId), 0, out var dpi, out _) == 0 ? dpi / 96.0 : 1;
            found.Add($"{size.Width} × {size.Height} at {Percent(scale)}");
        }
        return found;
    }

    /// <summary>"11 25H2 (26200.7462), X64"; Windows 11 still calls itself 10 in most places.</summary>
    private static string WindowsVersion()
    {
        using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
        var build = Environment.OSVersion.Version.Build;
        return $"{(build >= 22000 ? 11 : 10)} {key?.GetValue("DisplayVersion")} ({build}.{key?.GetValue("UBR")}), {RuntimeInformation.OSArchitecture}";
    }

    private static string FileVersion(string path) =>
        File.Exists(path) ? FileVersionInfo.GetVersionInfo(path).FileVersion ?? "unknown" : "not there yet";

    [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(nint monitor, int type, out uint dpiX, out uint dpiY);
}
