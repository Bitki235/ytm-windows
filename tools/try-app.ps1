# Starts the app in demo mode, once per design at the same time, plays a song and keeps a picture of each. Fails if a copy ends, writes an
# error to its log or shows an empty window. Nothing appears on the screen and no sound is played (docs/architecture.md, "Demo mode").
#
#   ./tools/try-app.ps1 -App <path of YtmWindows.exe>
#
# For systems that nobody has at hand: .github/workflows/systems.yml runs it on ARM64.
param(
    [Parameter(Mandatory)][string]$App,
    # Pictures and logs; artifacts/try-app if left out
    [string]$Output,
    # The demo data (make_demo.py); made if there is none
    [string]$Demo
)
$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot
if (-not $Output) { $Output = "$root/artifacts/try-app" }
if (-not $Demo) { $Demo = "$root/artifacts/try-app-demo" }
New-Item $Output -ItemType Directory -Force | Out-Null
$Output = (Resolve-Path $Output).Path
$App = (Resolve-Path $App).Path
if (-not (Test-Path "$Demo/home.json")) {
    python "$root/tools/Demo/make_demo.py" $Demo | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "make_demo.py failed" }
}
$Demo = (Resolve-Path $Demo).Path

Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing
Add-Type @"
using System; using System.Collections.Generic; using System.Runtime.InteropServices; using System.Text;
public static class TryApp {
    delegate bool Found(IntPtr window, IntPtr unused);
    [DllImport("user32.dll")] static extern bool EnumWindows(Found found, IntPtr unused);
    [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr parent, Found found, IntPtr unused);
    [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr window, out int process);
    [DllImport("user32.dll")] static extern int GetClassName(IntPtr window, StringBuilder name, int length);
    // The windows are cloaked and hidden from UI Automation, the XAML content inside them is not
    public static IntPtr[] Contents(int process) {
        var list = new List<IntPtr>();
        EnumWindows((window, _) => {
            int owner; GetWindowThreadProcessId(window, out owner);
            if (owner == process) EnumChildWindows(window, (child, __) => {
                var name = new StringBuilder(99); GetClassName(child, name, 99);
                if (name.ToString().Contains("SiteBridge")) list.Add(child);
                return true;
            }, IntPtr.Zero);
            return true;
        }, IntPtr.Zero);
        return list.ToArray();
    }
}
"@

function Find-Button([int]$process, [string]$name) {
    $condition = [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::NameProperty, $name)
    foreach ($window in [TryApp]::Contents($process)) {
        try {
            foreach ($element in [System.Windows.Automation.AutomationElement]::FromHandle($window).FindAll("Descendants", $condition)) {
                $pattern = $null
                if ($element.TryGetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern, [ref]$pattern)) { return $pattern }
            }
        }
        catch { } # the page has just changed
    }
}

# The position of the song moves
function Test-Plays([int]$process) {
    $slider = [System.Windows.Automation.PropertyCondition]::new([System.Windows.Automation.AutomationElement]::AutomationIdProperty, "SeekSlider")
    foreach ($window in [TryApp]::Contents($process)) {
        try {
            $element = [System.Windows.Automation.AutomationElement]::FromHandle($window).FindFirst("Descendants", $slider)
            $pattern = $null
            if ($element -and $element.TryGetCurrentPattern([System.Windows.Automation.RangeValuePattern]::Pattern, [ref]$pattern) -and
                $pattern.Current.Value -gt 0) { return $true }
        }
        catch { } # the page has just changed
    }
    return $false
}

function Wait-Until([int]$seconds, [scriptblock]$condition) {
    $clock = [System.Diagnostics.Stopwatch]::StartNew()
    while ($clock.Elapsed.TotalSeconds -lt $seconds) {
        if (& $condition) { return $true }
        Start-Sleep -Milliseconds 300
    }
    return $false
}

function Get-ColorCount([string]$picture) {
    $bitmap = [System.Drawing.Bitmap]::new($picture)
    try {
        $colors = @{}
        for ($y = 5; $y -lt $bitmap.Height; $y += 24) { for ($x = 5; $x -lt $bitmap.Width; $x += 24) { $colors[$bitmap.GetPixel($x, $y).ToArgb()] = 1 } }
        return $colors.Count
    }
    finally { $bitmap.Dispose() }
}

$copies = foreach ($design in "YouTube", "Islands", "Apple") {
    $data = Join-Path $Output "data-$design"
    if (Test-Path $data) { Remove-Item $data -Recurse -Force }
    New-Item $data -ItemType Directory | Out-Null
    [System.IO.File]::WriteAllText("$data/settings.json", "{`"Design`":`"$design`",`"UiLanguage`":`"en-US`",`"Volume`":0,`"AutoUpdate`":false}")
    $picture = Join-Path $Output "$design.png"
    if (Test-Path $picture) { Remove-Item $picture }
    $start = [System.Diagnostics.ProcessStartInfo]::new($App)
    $start.UseShellExecute = $false
    $values = @{ YTM_DEMO = $Demo; YTM_DATA_DIR = $data; YTM_SNAPSHOT = $picture; YTM_DEMO_PAGE = "album" }
    foreach ($name in $values.Keys) { $start.EnvironmentVariables[$name] = $values[$name] }
    @{ Design = $design; Picture = $picture; Log = "$data/log.txt"; Process = [System.Diagnostics.Process]::Start($start) }
}

$failed = $false
try {
    # Every step for all copies before the next one, so that they wait at the same time
    [void](Wait-Until 45 {
        foreach ($copy in $copies) {
            if (-not $copy.Play -and -not $copy.Process.HasExited -and (Test-Path $copy.Picture)) { $copy.Play = Find-Button $copy.Process.Id "Play" }
        }
        -not ($copies | Where-Object { -not $_.Play -and -not $_.Process.HasExited })
    })
    foreach ($copy in $copies) { if ($copy.Play) { $copy.Play.Invoke() } }
    [void](Wait-Until 12 {
        foreach ($copy in $copies) { if (-not $copy.Plays) { $copy.Plays = Test-Plays $copy.Process.Id } }
        -not ($copies | Where-Object { -not $_.Plays })
    })
    $clicked = Get-Date
    [void](Wait-Until 12 { -not ($copies | Where-Object { $_.Play -and (Get-Item $_.Picture).LastWriteTime -lt $clicked.AddSeconds(1) }) })

    foreach ($copy in $copies) {
        $colors = if (Test-Path $copy.Picture) { Get-ColorCount $copy.Picture } else { 0 }
        $problems = @()
        if ($copy.Process.HasExited) { $problems += "the app has ended with {0:X8}" -f $copy.Process.ExitCode }
        elseif (-not $copy.Play) { $problems += "no page with songs" }
        if ($colors -lt 40) { $problems += "the window is almost empty" }
        # A server may have no sound device (MF_E_NO_AUDIO_PLAYBACK_DEVICE), so silence is worth a note but no failure
        $problems += Get-Content $copy.Log -ErrorAction SilentlyContinue |
            Where-Object { $_ -match " ERROR " -and $_ -notmatch "Playback error .* C00D36FA" } | Select-Object -First 5
        Write-Host ("{0}: {1}, {2} colours, plays: {3}" -f $copy.Design, $(if ($problems) { "FAILED" } else { "ok" }), $colors, [bool]$copy.Plays)
        foreach ($problem in $problems) { Write-Host $(if ($env:GITHUB_ACTIONS) { "::error::$($copy.Design): $problem" } else { "  $problem" }) }
        if ($problems) { $failed = $true }
    }
}
finally {
    foreach ($copy in $copies) { if (-not $copy.Process.HasExited) { $copy.Process.Kill(); $copy.Process.WaitForExit() } }
}
if ($failed) { exit 1 }
