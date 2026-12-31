param([switch]$Demo)    # -Demo: the live app against the fake phone, instead of screenshots
# Renders the app screens against a fake phone into build\shots (no Bluetooth, nothing registered).
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)
$fw = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$out = "$root\build\shots"
New-Item -ItemType Directory -Force $out | Out-Null
$refs = @("$fw\WPF\PresentationFramework.dll", "$fw\WPF\PresentationCore.dll", "$fw\WPF\WindowsBase.dll", "$fw\System.Xaml.dll", "$fw\System.Drawing.dll",
          "$fw\System.Web.Extensions.dll", "$fw\System.IO.Compression.dll", "$fw\System.IO.Compression.FileSystem.dll", "$fw\System.Windows.Forms.dll") | ForEach-Object { "/r:$_" }
$bridge = "$root\app\bridge"
if (-not (Test-Path "$bridge\Voice.exe")) { & "$bridge\build.ps1" }        # על מחשב נקי רכיבי העזר עוד לא נבנו
if (-not (Test-Path "$bridge\Fax.exe")) { & "$root\app\fax\build.ps1" }
$resources = @("$bridge\Voice.exe", "$bridge\Fax.exe", "$bridge\app.ico", "$root\app\whatsnew.txt", "$root\app\ui\Theme.xaml") | ForEach-Object { "/resource:$_,$(Split-Path -Leaf $_)" }
$sources = @(Get-ChildItem "$root\app\ui\*.cs", "$root\app\ui\core\*.cs" | ForEach-Object { $_.FullName })
$target = if ($Demo) { 'winexe' } else { 'exe' }
& "$fw\csc.exe" /nologo /utf8output /codepage:65001 /platform:x64 /optimize+ "/target:$target" /main:Shots "/out:$out\FaksKol.exe" $refs $resources $sources "$root\tests\Shots.cs"
if ($LASTEXITCODE -ne 0) { throw "build failed" }
if ($Demo) { Start-Process "$out\FaksKol.exe" "`"$out`"", '--demo' } else { & "$out\FaksKol.exe" $out }
