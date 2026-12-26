# Writes the winget manifest of a published release and checks it. It submits nothing.
#
#   ./tools/winget.ps1 -Version 1.0.0
#
# The texts are in tools/winget; version, date and checksums come from the release on GitHub.
param(
    [Parameter(Mandatory)][string]$Version,
    # artifacts/winget if left out
    [string]$Output
)
$ErrorActionPreference = "Stop"
$ProgressPreference = "SilentlyContinue" # makes downloads slow in Windows PowerShell
[Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
$root = Split-Path $PSScriptRoot
if (-not $Output) { $Output = "$root/artifacts/winget" }
$id = "thiomains.YTMforWindows"

$release = Invoke-RestMethod "https://api.github.com/repos/thiomains/ytm-windows/releases/tags/v$Version"
if ($release.draft -or $release.prerelease) { throw "v$Version is not a final release" }
$values = @{ id = $id; version = $Version; date = ([DateTime]$release.published_at).ToUniversalTime().ToString("yyyy-MM-dd") }
foreach ($architecture in "x64", "arm64") {
    $setup = "ytm-windows-win-$architecture-Setup.exe"
    $asset = $release.assets | Where-Object name -eq $setup
    # GitHub works this one out itself; the other one comes from the build
    $sums = (New-Object Net.WebClient).DownloadString("https://github.com/thiomains/ytm-windows/releases/download/v$Version/SHA256SUMS-win-$architecture.txt")
    if ($sums -notmatch "(?m)^([0-9a-f]{64})  $([regex]::Escape($setup))\s*$") { throw "No checksum for $setup" }
    if ($asset.digest -and $asset.digest -ne "sha256:$($Matches[1])") { throw "$setup is not the file that the release workflow built" }
    $values[$architecture] = $Matches[1].ToUpper()
}

# The folders of github.com/microsoft/winget-pkgs
$folder = "$Output/manifests/t/thiomains/YTMforWindows/$Version"
if (Test-Path $folder) { Remove-Item $folder -Recurse -Force }
New-Item -ItemType Directory $folder | Out-Null
foreach ($template in Get-ChildItem "$PSScriptRoot/winget" -Filter *.yaml) {
    $text = [IO.File]::ReadAllText($template.FullName)
    foreach ($name in $values.Keys) { $text = $text.Replace("{$name}", $values[$name]) }
    $name = if ($template.BaseName -eq "version") { "$id.yaml" } else { "$id.$($template.Name)" }
    [IO.File]::WriteAllText((Join-Path (Resolve-Path $folder) $name), $text) # UTF-8 without a mark at the start
}
winget validate --manifest (Resolve-Path $folder).Path --disable-interactivity
if ($LASTEXITCODE -ne 0) { throw "winget does not accept the manifest" }
Write-Host "Manifest: $folder"
