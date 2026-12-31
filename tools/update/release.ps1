# Runs inside the GitHub build. Builds the program on top of the previous release, and makes the update
# that goes over the phone: build\update\out\update.kfu, and update.wav that a phone line can play.
#   -Speed: modem speed of the recording, 1 (slow, safest) to 4
param([int]$Speed = 1, [int]$Versions = 3)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path))
$work = "$root\build\update"
$out = "$work\out"
New-Item -ItemType Directory -Force "$work\previous", $out | Out-Null

# the last releases that hold FaksKol.exe, newest first. Older releases cannot take update files
$previous = @()
$releases = gh release list --exclude-drafts --exclude-pre-releases --limit 20 --json tagName | ConvertFrom-Json
if ($LASTEXITCODE -ne 0) { throw "cannot list the releases" }
foreach ($r in $releases) {
    if ($previous.Count -ge $Versions) { break }
    if ($r.tagName -notmatch "^v\d") { continue }      # the old build-N releases are not a base
    $assets = (gh release view $r.tagName --json assets | ConvertFrom-Json).assets
    if ($assets.name -notcontains "FaksKol.exe") { continue }
    $file = "$work\previous\$($r.tagName).exe"
    gh release download $r.tagName --pattern FaksKol.exe --output $file --clobber
    if ($LASTEXITCODE -ne 0) { throw "cannot download $($r.tagName)" }
    $previous += $file
}

if ($previous.Count) { & "$root\app\build.ps1" -ReuseFrom $previous[0] } else { & "$root\app\build.ps1" }

if (-not $previous.Count) { "no earlier release: this one is the base, there is nothing to update from"; return }
if (-not $env:UPDATE_KEY) { "::warning::the secret UPDATE_KEY is not set, no update file was made"; return }

$fw = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
& "$fw\csc.exe" /nologo /utf8output /codepage:65001 /platform:x64 "/out:$work\Make.exe" "$root\app\ui\core\Patch.cs" "$root\tools\update\Make.cs"
if ($LASTEXITCODE -ne 0) { throw "build failed: Make" }
$fax = "$root\app\fax"
& "$fw\csc.exe" /nologo /utf8output /codepage:65001 /platform:x64 /optimize+ /r:System.IO.Compression.dll "/resource:$fax\word.bin,word.bin" "/out:$work\Audio.exe" "$fax\Modem.cs" "$fax\Squeeze.cs" "$fax\Link.cs" "$root\tools\update\Audio.cs"
if ($LASTEXITCODE -ne 0) { throw "build failed: Audio" }

$key = "$work\update.key"
try {
    [IO.File]::WriteAllBytes($key, [Convert]::FromBase64String($env:UPDATE_KEY.Trim()))
    # all the paths in one recording; when that is too long, only from the last release
    $counts = @($previous.Count, 1) | Select-Object -Unique
    foreach ($count in $counts) {
        & "$work\Make.exe" make "$root\build\dist\FaksKol.exe" "$out\update.kfu" $key @($previous | Select-Object -First $count)
        if ($LASTEXITCODE -ne 0) { throw "cannot make the update file" }
        & "$work\Audio.exe" "$out\update.kfu" "$out\update.wav" $Speed
        if ($LASTEXITCODE -eq 0) { break }
        if ($LASTEXITCODE -ne 2) { throw "cannot make the recording" }
    }
    if (-not (Test-Path "$out\update.wav")) { "::warning::the update is too big for a recording, send update.kfu in a live call" }
}
finally { Remove-Item $key -Force -ErrorAction SilentlyContinue }
exit 0
