# Downloads the FFmpeg build used by CI tests and verifies its SHA-256.
# FFmpeg is used only to run the tests. It is never added to the release archive.
param([Parameter(Mandatory)][string]$Destination)
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

# gyan.dev is one of the Windows build providers linked from https://ffmpeg.org/download.html
$url = 'https://github.com/GyanD/codexffmpeg/releases/download/9.1/ffmpeg-9.1-essentials_build.zip'
$expected = 'b9bbbb3acece000cbeec994f856649354e52c773807841e78908374b24d658fd'

New-Item -ItemType Directory -Force $Destination | Out-Null
$zip = Join-Path $Destination 'ffmpeg.zip'
Invoke-WebRequest -Uri $url -OutFile $zip
$actual = (Get-FileHash $zip -Algorithm SHA256).Hash
if ($actual -ne $expected) { throw "FFmpeg checksum mismatch: $actual" }
Expand-Archive $zip -DestinationPath $Destination -Force
$bin = (Get-ChildItem $Destination -Recurse -Filter ffmpeg.exe | Select-Object -First 1).DirectoryName
if (-not $bin) { throw 'ffmpeg.exe not found in the archive' }
if ($env:GITHUB_PATH) { $bin | Out-File $env:GITHUB_PATH -Append -Encoding utf8 }
Write-Host "FFmpeg: $bin"
