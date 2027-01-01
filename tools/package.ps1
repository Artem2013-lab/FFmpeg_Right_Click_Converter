# Builds the release files into .\artifacts:
#   FFmpegConverter-<version>-win-x64.zip, FFmpegConverter-<version>-source.zip, SHA256SUMS.txt
param([Parameter(Mandatory)][ValidatePattern('^\d+\.\d+\.\d+$')][string]$Version)
$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$out = Join-Path $root 'artifacts'
$app = Join-Path $out 'app'
if (Test-Path $out) { Remove-Item $out -Recurse -Force }
New-Item -ItemType Directory $app | Out-Null

dotnet publish (Join-Path $root 'src/App/App.csproj') -c Release -r win-x64 --self-contained `
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=embedded `
    "-p:Version=$Version" -o $app
if ($LASTEXITCODE -ne 0) { throw 'dotnet publish failed' }
if (-not (Test-Path (Join-Path $app 'FFmpegConverter.exe'))) { throw 'FFmpegConverter.exe was not produced' }

foreach ($name in 'LICENSE', 'THIRD-PARTY-NOTICES.md', 'README.md', 'FORMATS.md', 'CHANGELOG.md') {
    Copy-Item (Join-Path $root $name) $app
}
# The self-contained exe includes the .NET runtime, so ship its license texts too.
$dotnet = Split-Path (Get-Command dotnet).Source -Parent
foreach ($pair in @(@('LICENSE.txt', 'DOTNET-LICENSE.txt'), @('ThirdPartyNotices.txt', 'DOTNET-THIRD-PARTY-NOTICES.txt'))) {
    Copy-Item (Join-Path $dotnet $pair[0]) (Join-Path $app $pair[1])
}

$binary = "FFmpegConverter-$Version-win-x64.zip"
$source = "FFmpegConverter-$Version-source.zip"
Compress-Archive -Path (Join-Path $app '*') -DestinationPath (Join-Path $out $binary)
git -C $root archive --format=zip "--prefix=FFmpegConverter-$Version/" -o (Join-Path $out $source) HEAD
if ($LASTEXITCODE -ne 0) { throw 'git archive failed (the project must be a Git repository)' }

$lines = foreach ($name in $binary, $source) {
    '{0}  {1}' -f (Get-FileHash (Join-Path $out $name) -Algorithm SHA256).Hash.ToLower(), $name
}
Set-Content (Join-Path $out 'SHA256SUMS.txt') $lines -Encoding ascii
Write-Host ($lines -join "`n")
