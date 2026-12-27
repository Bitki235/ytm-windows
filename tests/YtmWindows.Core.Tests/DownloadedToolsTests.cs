using System.Diagnostics;
using System.Reflection.PortableExecutable;
using System.Runtime.InteropServices;
using YtmWindows.Core.Streams;

namespace YtmWindows.Core.Tests;

/// <summary>
/// Downloads the real yt-dlp and Deno for this processor and starts them. Over 60 MB, so only with <c>YTM_TEST_DOWNLOADS=1</c>;
/// .github/workflows/systems.yml sets it, on ARM64 as well.
/// </summary>
public sealed class DownloadedToolsTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("ytm-tools").FullName;
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromMinutes(5) };

    /// <summary>Windows or a virus scanner may hold a program that has just ended for a moment.</summary>
    public void Dispose()
    {
        _http.Dispose();
        for (var attempt = 1; Directory.Exists(_dir); attempt++)
        {
            try { Directory.Delete(_dir, recursive: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && attempt < 50) { Thread.Sleep(100); }
        }
    }

    [DownloadFact]
    public async Task Yt_dlp_runs_natively()
    {
        var file = await new YtDlpManager(_http, _dir).EnsureAsync();

        await AssertStartsAsync(file, "20"); // its versions are dates
    }

    [DownloadFact]
    public async Task Deno_runs_natively()
    {
        var deno = new DenoManager(_http, _dir);
        await deno.DownloadAsync();

        await AssertStartsAsync(deno.ExePath, "deno ");
    }

    private static async Task AssertStartsAsync(string file, string version)
    {
        using (var stream = File.OpenRead(file))
        using (var program = new PEReader(stream))
            Assert.Equal(RuntimeInformation.OSArchitecture == Architecture.Arm64 ? Machine.Arm64 : Machine.Amd64, program.PEHeaders.CoffHeader.Machine);

        using var process = Process.Start(new ProcessStartInfo(file, "--version") { RedirectStandardOutput = true, CreateNoWindow = true })!;
        var output = await process.StandardOutput.ReadToEndAsync();
        await process.WaitForExitAsync();
        Assert.Equal(0, process.ExitCode);
        Assert.StartsWith(version, output);
    }

    [AttributeUsage(AttributeTargets.Method)]
    private sealed class DownloadFactAttribute : FactAttribute
    {
        public DownloadFactAttribute()
        {
            if (Environment.GetEnvironmentVariable("YTM_TEST_DOWNLOADS") != "1") Skip = "Only with YTM_TEST_DOWNLOADS=1.";
        }
    }
}
