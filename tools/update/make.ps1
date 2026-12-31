# Makes a signed update file to send over the phone.
#   tools\update\make.ps1 -Old v3.exe,v2.exe,v1.exe -New v4.exe -Out update.kfu
# -Old: every earlier version the file should fit. Keep the exe of each version you give out.
# The private key stays on the publisher's computer, outside the repository. Back it up: without it no more updates.
param([Parameter(Mandatory)][string[]]$Old, [Parameter(Mandatory)][string]$New, [Parameter(Mandatory)][string]$Out,
      [string]$Key = "$env:USERPROFILE\.fakskol\update.key")
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent (Split-Path -Parent (Split-Path -Parent $MyInvocation.MyCommand.Path))
$tool = "$root\build\update\Make.exe"
New-Item -ItemType Directory -Force (Split-Path -Parent $tool) | Out-Null
& "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /utf8output /codepage:65001 /platform:x64 "/out:$tool" "$root\app\ui\core\Patch.cs" "$root\tools\update\Make.cs"
if ($LASTEXITCODE -ne 0) { throw "build failed" }
if (-not (Test-Path $Key)) { throw "no key at $Key" }
& $tool make $New $Out $Key @Old
if ($LASTEXITCODE -ne 0) { throw "failed" }
