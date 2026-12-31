# Builds build\dist\FaksKol.exe with the compiler that ships with Windows.
param([string]$ReuseFrom)    # the previous release's exe, see below
$ErrorActionPreference = 'Stop'
$app = Split-Path -Parent $MyInvocation.MyCommand.Path
$root = Split-Path -Parent $app
$fw = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$bridge = "$app\bridge"

& "$bridge\build.ps1"
& "$app\fax\build.ps1"

# The compiler gives a different file every time. A helper whose sources did not change is taken from the
# previous release (-ReuseFrom), so that an update file holds only what really changed.
$sha = [Security.Cryptography.SHA256]::Create()
$parts = [ordered]@{
    "HfpBridge.exe" = @("HfpBridge.cs", "SoundMeter.cs", "Obex.cs", "Info.cs", "HfpBridge.exe.manifest", "build.ps1", "small.ico" | ForEach-Object { "$bridge\$_" })
    "Voice.exe"     = @("Voice.cs", "Recorder.cs", "Hold.cs", "MicGuard.cs", "Media.cs", "InfoVoice.cs", "build.ps1", "small.ico" | ForEach-Object { "$bridge\$_" })
    "Fax.exe"       = @("Modem.cs", "Squeeze.cs", "Link.cs", "Sound.cs", "Fax.cs", "word.bin", "build.ps1" | ForEach-Object { "$app\fax\$_" }) + "$bridge\small.ico"
}
$hashes = @($parts.Keys | ForEach-Object {
    $all = New-Object IO.MemoryStream
    foreach ($f in $parts[$_]) { $data = [IO.File]::ReadAllBytes($f); $all.Write($data, 0, $data.Length) }
    "$_ " + [BitConverter]::ToString($sha.ComputeHash($all.ToArray()))
})
if ($ReuseFrom) {
    $previous = [Reflection.Assembly]::Load([IO.File]::ReadAllBytes((Resolve-Path $ReuseFrom)))
    function Read-Resource($name) {
        $in = $previous.GetManifestResourceStream($name)
        if (-not $in) { return $null }
        $out = New-Object IO.MemoryStream
        $in.CopyTo($out)
        return , $out.ToArray()
    }
    $before = Read-Resource "helpers.txt"
    if ($before) {
        $before = [Text.Encoding]::ASCII.GetString($before) -split "`r?`n"
        $i = 0
        foreach ($helper in $parts.Keys) {
            if ($before -contains $hashes[$i++]) {
                [IO.File]::WriteAllBytes("$bridge\$helper", (Read-Resource $helper))
                "$helper unchanged, taken from the previous release"
            }
        }
    }
}
New-Item -ItemType Directory -Force "$root\build" | Out-Null
Set-Content "$root\build\helpers.txt" $hashes -Encoding ascii

$dist = "$root\build\dist"
New-Item -ItemType Directory -Force $dist | Out-Null

$refs = @("$fw\WPF\PresentationFramework.dll", "$fw\WPF\PresentationCore.dll", "$fw\WPF\WindowsBase.dll", "$fw\System.Xaml.dll",
          "$fw\System.Web.Extensions.dll", "$fw\System.IO.Compression.dll", "$fw\System.IO.Compression.FileSystem.dll", "$fw\System.Windows.Forms.dll") | ForEach-Object { "/r:$_" }
# not compressed: a small change in one of these then stays small in an update file (tools\update)
$resources = @("$bridge\HfpBridge.exe", "$bridge\Voice.exe", "$bridge\Fax.exe", "$bridge\AppxManifest.xml", "$bridge\logo.png", "$bridge\app.ico",
               "$app\whatsnew.txt", "$app\ui\Theme.xaml") | ForEach-Object { "/resource:$_,$(Split-Path -Leaf $_)" }
$resources += "/resource:$root\build\helpers.txt,helpers.txt"
# the public half of the key that signs update files (tools\update); without it they are ignored
if (Test-Path "$app\update.pub") { $resources += "/resource:$app\update.pub,update.pub" }
# the CI run number; a local build has none and does not check for updates by itself
if ($env:KD_BUILD) {
    Set-Content "$root\build\build.txt" $env:KD_BUILD -Encoding ascii
    $resources += "/resource:$root\build\build.txt,build.txt"
}
$sources = @(Get-ChildItem "$app\ui\*.cs", "$app\ui\core\*.cs" | ForEach-Object { $_.FullName })

# the XAML refers to the assembly by name, so the file must be compiled as FaksKol.exe
& "$fw\csc.exe" /nologo /utf8output /codepage:65001 /target:winexe /platform:x64 /optimize+ /warn:4 `
    "/win32icon:$bridge\app.ico" "/win32manifest:$app\ui\app.manifest" "/out:$dist\FaksKol.exe" $refs $resources $sources
if ($LASTEXITCODE -ne 0) { throw "build failed" }
Get-ChildItem $dist\*.exe | ForEach-Object { "{0}  {1:N0} KB" -f $_.Name, ($_.Length / 1KB) }
