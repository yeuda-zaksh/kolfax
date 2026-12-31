# Builds build\dist\Setup.exe and build\dist\Portable.exe with the compiler that ships with Windows.
$ErrorActionPreference = 'Stop'
$app = Split-Path -Parent $MyInvocation.MyCommand.Path
$root = Split-Path -Parent $app
$fw = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$bridge = "$app\bridge"

& "$bridge\build.ps1"
& "$app\fax\build.ps1"

$dist = "$root\build\dist"
New-Item -ItemType Directory -Force $dist | Out-Null

$refs = @("$fw\WPF\PresentationFramework.dll", "$fw\WPF\PresentationCore.dll", "$fw\WPF\WindowsBase.dll", "$fw\System.Xaml.dll",
          "$fw\System.Web.Extensions.dll", "$fw\System.IO.Compression.dll", "$fw\System.IO.Compression.FileSystem.dll", "$fw\System.Windows.Forms.dll") | ForEach-Object { "/r:$_" }
$resources = @("$bridge\HfpBridge.exe", "$bridge\Voice.exe", "$bridge\Fax.exe", "$bridge\AppxManifest.xml", "$bridge\logo.png", "$bridge\app.ico",
               "$app\whatsnew.txt", "$app\ui\Theme.xaml") | ForEach-Object { "/resource:$_,$(Split-Path -Leaf $_)" }
# the CI run number; a local build has none and does not check for updates by itself
if ($env:KD_BUILD) {
    Set-Content "$root\build\build.txt" $env:KD_BUILD -Encoding ascii
    $resources += "/resource:$root\build\build.txt,build.txt"
}
$sources = @(Get-ChildItem "$app\ui\*.cs", "$app\ui\core\*.cs" | ForEach-Object { $_.FullName })

foreach ($name in 'Setup', 'Portable') {
    $extra = @()
    if ($name -eq 'Portable') { $extra = @("/resource:$bridge\portable.txt,portable.txt") }
    # the XAML refers to the assembly by name, so compile as KolFax.exe and rename
    $out = "$root\build\$name"
    New-Item -ItemType Directory -Force $out | Out-Null
    & "$fw\csc.exe" /nologo /utf8output /codepage:65001 /target:winexe /platform:x64 /optimize+ /warn:4 `
        "/win32icon:$bridge\app.ico" "/win32manifest:$app\ui\app.manifest" "/out:$out\KolFax.exe" $refs $resources $extra $sources
    if ($LASTEXITCODE -ne 0) { throw "build failed" }
    Copy-Item "$out\KolFax.exe" "$dist\$name.exe" -Force
}
Get-ChildItem $dist\*.exe | ForEach-Object { "{0}  {1:N0} KB" -f $_.Name, ($_.Length / 1KB) }
