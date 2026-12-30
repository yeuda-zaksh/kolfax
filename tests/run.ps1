# Compiles and runs the logic tests of the app core.
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path)
$fw = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$out = "$root\build\tests"
New-Item -ItemType Directory -Force $out | Out-Null
$refs = @("$fw\System.Web.Extensions.dll", "$fw\WPF\WindowsBase.dll", "$fw\System.IO.Compression.dll", "$fw\System.IO.Compression.FileSystem.dll") | ForEach-Object { "/r:$_" }
$core = @(Get-ChildItem "$root\app\ui\core\*.cs" | ForEach-Object { $_.FullName })
foreach ($test in 'Logic', 'DoctorTests') {
    & "$fw\csc.exe" /nologo /utf8output /codepage:65001 /platform:x64 "/out:$out\$test.exe" $refs $core "$root\app\ui\Settings.cs" "$root\tests\$test.cs"
    if ($LASTEXITCODE -ne 0) { throw "build failed: $test" }
    & "$out\$test.exe"
    if ($LASTEXITCODE -ne 0) { throw "failed: $test" }
}
