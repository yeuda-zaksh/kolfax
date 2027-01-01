# Records "what is new" for extension 1 of the phone line, in the voice of ethan.
#   record.ps1            news.txt (Hebrew with niqqud) -> news.ipa -> news.wav, and plays it
#   record.ps1 -KeepIpa   records again from news.ipa, after fixing a word there by hand
#   record.ps1 -Approve   after listening: marks news.wav as the recording of the present app\whatsnew.txt
# A release uploads news.wav only when it is approved for the whatsnew.txt of that release (news.for).
param([switch]$KeepIpa, [switch]$Approve, [switch]$NoPlay, [string]$Voice = "ethan")
$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$root = Split-Path -Parent (Split-Path -Parent $here)

if ($Approve) {
    if (-not (Test-Path "$here\news.wav")) { throw "there is no news.wav, record it first" }
    # same as in build.yml: without the BOM and without CR, so the line endings of git do not matter
    $text = [IO.File]::ReadAllText("$root\app\whatsnew.txt").TrimStart([char]0xFEFF).Replace("`r", "")
    $sha = [Security.Cryptography.SHA256]::Create()
    $hash = -join ($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($text)) | ForEach-Object { $_.ToString("x2") })
    [IO.File]::WriteAllText("$here\news.for", "$hash`n")
    "approved. commit tools\line before the release"
    return
}

$blue = if ($env:BLUETTS) { $env:BLUETTS } else { "$HOME\bluetts" }
$python = "$blue\venv\Scripts\python.exe"
if (-not (Test-Path $python)) { throw "BlueTTS is not installed in $blue" }
$env:PYTHONUTF8 = '1'
Remove-Item "$here\news.for" -ErrorAction SilentlyContinue      # a new recording has to be heard first
if (-not $KeepIpa) {
    & $python "$here\make.py" ipa "$here\news.txt" "$here\news.ipa"
    if ($LASTEXITCODE -ne 0) { throw "cannot work out the pronunciation" }
}
& $python "$here\make.py" say $Voice "$here\news.ipa" "$here\news.wav"
if ($LASTEXITCODE -ne 0) { throw "cannot record" }
if (-not $NoPlay) { Invoke-Item "$here\news.wav" }
"listen to news.wav, then: record.ps1 -Approve"