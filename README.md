# FFmpeg Right-Click Converter

Convert video, audio and images from the Windows Explorer context menu. A small WPF
application that runs the FFmpeg you already have installed.

> The user interface is currently in **Russian**. This README is in English.

## Features

- Context menu entries for video, audio and image files.

  <img width="430" height="407" alt="Windows Explorer context menu with image file" src="https://github.com/user-attachments/assets/eb586cb8-773d-4813-a093-3ace96216317" />

  <img width="430" height="701" alt="Windows Explorer context menu with video file" src="https://github.com/user-attachments/assets/a0c3ee99-c395-45b1-a4b3-9df6b8bbc02b" />


- One-click actions open only a small progress window: file name, stage, progress,
  time estimate, technical log and Cancel. It closes itself on success and stays open
  on errors.

  <img width="430" height="380" alt="Conversion progress window for file format change" src="https://github.com/user-attachments/assets/f10a89a2-59f9-4310-8692-9bba8e932737" />

  <img width="430" height="623" alt="Conversion progress window for file codec change" src="https://github.com/user-attachments/assets/3020c1cd-0d55-4677-bc44-2f4fb9ee1db3" />


- Full window for settings: container, video and audio codec, resolution, frame rate,
  quality presets, CRF and bitrate, output folder and name, batch queue, drag and drop.

  <img width="1918" height="1024" alt="Full window view" src="https://github.com/user-attachments/assets/930fe976-2253-4edb-9485-5e6174696873" />

- Compatibility profiles: TVs and set-top boxes (H.264 1080p), older devices (H.264
  720p), newer phones and 4K TVs (H.265), web (VP9/Opus), messengers (small 720p).
  Profiles use widely supported settings but **cannot guarantee** that a particular
  device will play the file. Check its manual.
- Codecs missing from your FFmpeg build are marked, and invalid combinations are
  explained before anything starts.
- Source files are never modified and existing files are never overwritten.
- No network access, telemetry, ads, auto-update, services or autostart.

## Requirements

- Windows 11 x64.
- **FFmpeg and ffprobe, installed separately.** Recommended:

  ```
  winget install Gyan.FFmpeg
  ```

  Or choose a build linked from the official page: https://ffmpeg.org/download.html

The release archive includes the .NET runtime, so .NET does not need to be installed.

## Install

1. Download `FFmpegConverter-<version>-win-x64.zip` from the Releases page of this repository.
2. [Verify it](#verifying-a-download).
3. Extract it and run `FFmpegConverter.exe`.
4. Choose **Программа → Установить контекстное меню** (Program → Install context menu).

On Windows 11 the entry is in the classic menu: right-click a file, then
**Show more options** (or Shift + right-click), then **FFmpeg Converter**.

Releases are **not code-signed**, so Windows SmartScreen may warn about an unknown
publisher, and Smart App Control may block the file entirely. See [docs/SIGNING.md](docs/SIGNING.md).

## Usage

- **From Explorer:** pick an action. You are asked before a lossy re-encode (can be
  turned off) and always before data would be lost (subtitles, transparency and so on).
  Menu items that need settings open the full window.
- **Directly:** start the program, drop files in, adjust settings, press **Конвертировать**.
- Results are saved next to the source as `name_converted.ext` unless you choose otherwise.

The program looks for FFmpeg in: the folder you chose, `PATH`, WinGet links, then
`ffmpeg\bin` next to the program. It deliberately ignores an `ffmpeg.exe` lying loose
next to the program.

## Uninstall

**Программа → Удалить программу и меню**, or Windows Settings → Apps → Installed apps.
Your media files and results are not touched.

## What it changes on your computer

No administrator rights are needed.

| Location | Contents |
|---|---|
| `%LOCALAPPDATA%\Programs\FFmpegConverter` | program files |
| `%LOCALAPPDATA%\FFmpegConverter\settings.json` | FFmpeg folder and one preference |
| `HKCU\Software\Classes\FFmpegConverter.Menu.*` | menu entries |
| `HKCU\Software\Classes\SystemFileAssociations\<ext>\shell\FFmpegConverter` | menu per file type |
| `HKCU\Software\Microsoft\Windows\CurrentVersion\Uninstall\FFmpegConverter` | entry in Installed apps |

A single-file build also unpacks native libraries to `%TEMP%\.net` when it runs; this is
standard .NET behaviour.

## Verifying a download

```powershell
Get-FileHash .\FFmpegConverter-1.1.0-win-x64.zip -Algorithm SHA256
```

Compare with `SHA256SUMS.txt` from the same release. This detects a damaged or swapped
file, but not a compromised repository. For public repositories the release workflow also
records a GitHub build provenance attestation:

```
gh attestation verify FFmpegConverter-1.1.0-win-x64.zip --repo Artem2013-lab/FFmpeg_Right_Click_Converter
```

Neither is a code signature or an independent security audit.

## Build from source

Install the .NET 10 SDK from https://dotnet.microsoft.com/download (or
`winget install Microsoft.DotNet.SDK.10`), then run `build.cmd`, or:

```powershell
dotnet publish src\App\App.csproj -c Release -r win-x64 --self-contained `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o dist
```

The first build downloads Microsoft's runtime packs from nuget.org.

## Limitations

- Only the classic context menu (no entry in the new Windows 11 top-level menu).
- If the program is force-closed during a conversion, FFmpeg is stopped, but a
  `~ffc-….partial.*` file can remain in the output folder. It is safe to delete.
- Hardware encoders are offered only if a short test succeeds.

## More

[CONTRIBUTING.md](CONTRIBUTING.md) (project layout, tests, releasing) ·
[SECURITY.md](SECURITY.md) · [CHANGELOG.md](CHANGELOG.md) · [MIT License](LICENSE) ·
[Third-party notices](THIRD-PARTY-NOTICES.md)
