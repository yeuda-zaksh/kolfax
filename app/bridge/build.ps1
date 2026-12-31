$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$fw = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"
$md = "$env:WINDIR\System32\WinMetadata"
$refs = @("$fw\System.Runtime.dll","$fw\System.Runtime.WindowsRuntime.dll","$fw\System.Runtime.InteropServices.WindowsRuntime.dll",
          "$fw\System.Threading.Tasks.dll","$md\Windows.Foundation.winmd","$md\Windows.ApplicationModel.winmd",
          "$md\Windows.Devices.winmd","$md\Windows.UI.winmd","$md\Windows.System.winmd","$md\Windows.Storage.winmd","$md\Windows.Security.winmd","$md\Windows.Media.winmd") | ForEach-Object { "/r:$_" }
& "$fw\csc.exe" /nologo /utf8output /target:winexe /platform:x64 /optimize+ "/win32manifest:$here\HfpBridge.exe.manifest" "/win32icon:$here\small.ico" "/out:$here\HfpBridge.exe" $refs "$here\HfpBridge.cs" "$here\SoundMeter.cs" "$here\Obex.cs" "$here\Info.cs"
if ($LASTEXITCODE -ne 0) { throw "build failed" }
& "$fw\csc.exe" /nologo /utf8output /target:winexe /platform:x64 /optimize+ "/win32icon:$here\small.ico" "/out:$here\Voice.exe" $refs "$here\Voice.cs" "$here\Recorder.cs" "$here\Hold.cs" "$here\MicGuard.cs" "$here\Media.cs" "$here\InfoVoice.cs"
if ($LASTEXITCODE -ne 0) { throw "build failed" }
