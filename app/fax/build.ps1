$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$bridge = Join-Path (Split-Path -Parent $here) 'bridge'
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /utf8output /codepage:65001 /target:winexe /platform:x64 /optimize+ "/win32icon:$bridge\small.ico" /r:System.IO.Compression.dll "/resource:$here\word.bin,word.bin" "/out:$bridge\Fax.exe" "$here\Modem.cs" "$here\Squeeze.cs" "$here\Link.cs" "$here\Sound.cs" "$here\Fax.cs"
if ($LASTEXITCODE -ne 0) { throw "build failed" }
