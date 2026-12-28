$fw="$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319"; $md="$env:WINDIR\System32\WinMetadata"
$r="$fw\System.Runtime.dll","$fw\System.Runtime.WindowsRuntime.dll","$fw\System.Runtime.InteropServices.WindowsRuntime.dll","$fw\System.Threading.Tasks.dll","$md\Windows.Foundation.winmd","$md\Windows.Devices.winmd","$md\Windows.Networking.winmd","$md\Windows.Storage.winmd" | % {"/r:$_"}
& "$fw\csc.exe" /nologo /utf8output /target:winexe /platform:x64 /win32icon:app\bridge\app.ico /out:build\probe\Probe.exe $r tools\contacts_probe\Probe.cs
