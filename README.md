# FFmpeg Right-Click Converter

Convert video, audio and images, and make GIFs, from the Windows Explorer context menu. A small WPF
application that runs the FFmpeg you already have installed.

> The interface is available in **Russian, Polish and English**. It follows the Windows
> language (English if Windows uses another one) and can be changed in Settings.

## Features

- Context menu entries for video, audio and image files.

  <img alt="Windows Explorer context menu with image file" src="https://github.com/user-attachments/assets/eb586cb8-773d-4813-a093-3ace96216317" />

  <img alt="Windows Explorer context menu with video file" src="https://github.com/user-attachments/assets/16cd3918-f6d0-47cf-ab03-706cf262b161" />


- One-click actions open only a small progress window: file name, stage, progress,
  time estimate, technical log and Cancel. It closes itself on success and stays open
  on errors.

  <img width="480" height="297" alt="Conversion progress window for file format change" src="https://github.com/user-attachments/assets/f10a89a2-59f9-4310-8692-9bba8e932737" />

  <img width="480" height="560" alt="Conversion progress window for file codec change" src="https://github.com/user-attachments/assets/3020c1cd-0d55-4677-bc44-2f4fb9ee1db3" />


- Full window for settings: container, video and audio codec, resolution, frame rate,
  quality presets, CRF and bitrate, output folder and name, batch queue, drag and drop.

  <img width="1918" height="1024" alt="Full window view" src="https://github.com/user-attachments/assets/930fe976-2253-4edb-9485-5e6174696873" />

- **GIF from video**: choose start, end, frame rate, width and quality. The program warns
  about long or large results, estimates the size and shows a preview. There is no fixed
  length limit.
- **Settings** (gear button): language, light/dark theme, two extra themes, accent colour,
  your own appearance presets (import/export as local files), Mica background,
  notification and click sounds, and which actions appear in the context menu.
- A Start menu shortcut, so the program can be found with Windows search.
- Compatibility profiles: TVs and set-top boxes (H.264 1080p), older devices (H.264
  720p), newer phones and 4K TVs (H.265), web (VP9/Opus), messengers (small 720p).
  Profiles use widely supported settings but **cannot guarantee** that a particular
  device will play the file. Check its manual.
- Codecs missing from your FFmpeg build are marked, and invalid combinations are
  explained before anything starts.
- Source files are never modified and existing files are never overwritten.
- No network access, telemetry, ads, auto-update, services or autostart.

## Formats

| Type | Input | Output |
|---|---|---|
| Video | MP4, MKV, MOV, AVI, WebM and other common containers | MP4, MKV, MOV, AVI, WebM, GIF, audio only |
| Audio | MP3, WAV, FLAC, AAC, M4A, OGG, Opus and others | MP3, WAV, FLAC, AAC (.m4a), Opus, OGG |
| Images | PNG, JPG, WebP, BMP, TIFF, GIF | JPG, PNG, WebP, BMP, GIF |
| SVG | SVG (needs an FFmpeg build with librsvg) | PNG |

What exactly works depends on your FFmpeg build. Documents and archives are **not**
supported; [FORMATS.md](FORMATS.md) explains why.

## Requirements

- Windows 11 x64.
- **FFmpeg and ffprobe, installed separately.** Recommended:

  ```
  winget install Gyan.FFmpeg
  ```

  Or choose a build linked from the official page: https://ffmpeg.org/download.html

- **For SVG only:** the gyan.dev builds (including the one above) do not include librsvg.
  The [BtbN builds](https://github.com/BtbN/FFmpeg-Builds/releases) do. To use one, unpack
  it and choose its `bin` folder in **Settings → FFmpeg folder**. Without it, everything
  except SVG works.

The release archive includes the .NET runtime, so .NET does not need to be installed.

## Install

1. Download `FFmpegConverter-<version>-win-x64.zip` from the Releases page of this repository.
2. [Verify it](#verifying-a-download).
3. Extract it and run `FFmpegConverter.exe`.
4. Open **Settings** (gear button) and choose **Install or update**.

To update from an earlier version, do the same with the new `FFmpegConverter.exe`.

On Windows 11 the entry is in the classic menu: right-click a file, then
**Show more options** (or Shift + right-click), then **FFmpeg Converter**.

Releases are **not code-signed**, so Windows SmartScreen may warn about an unknown
publisher, and Smart App Control may block the file entirely. See [SIGNING.md](SIGNING.md).

## Usage

- **From Explorer:** pick an action. You are asked before a lossy re-encode (can be
  turned off) and always before data would be lost (subtitles, transparency and so on).
  Menu items that need settings open the full window.
- **Directly:** start the program, drop files in, adjust settings, press **Convert**.
- **GIF:** use **Create GIF** for the whole video, or **GIF: choose fragment** to set the
  start, end, frame rate and width first. Times are written like `0:05` or `1:02.5`.
- Results are saved next to the source as `name_converted.ext` unless you choose otherwise.

The program looks for FFmpeg in: the folder you chose, `PATH`, WinGet links, then
`ffmpeg\bin` next to the program. It deliberately ignores an `ffmpeg.exe` lying loose
next to the program.

## Uninstall

**Settings → Uninstall**, or Windows Settings → Apps → Installed apps. This removes the
program, the menu entries, the Start menu shortcut and the program settings. Your media
files and results are not touched.

## What it changes on your computer

No administrator rights are needed.

| Location | Contents |
|---|---|
| `%LOCALAPPDATA%\Programs\FFmpegConverter` | program files |
| `%APPDATA%\FFmpegConverter\settings.json` | your settings and appearance presets |
| `%APPDATA%\Microsoft\Windows\Start Menu\Programs\FFmpeg Right-Click Converter.lnk` | Start menu shortcut |
| `HKCU\Software\Classes\FFmpegConverter.Menu.*` | menu entries |
| `HKCU\Software\Classes\SystemFileAssociations\<ext>\shell\FFmpegConverter` | menu per file type |
| `HKCU\Software\Microsoft\Windows\CurrentVersion\Uninstall\FFmpegConverter` | entry in Installed apps |

A single-file build also unpacks native libraries to `%TEMP%\.net` when it runs; this is
standard .NET behaviour.

## Verifying a download

```powershell
Get-FileHash .\FFmpegConverter-1.2.1-win-x64.zip -Algorithm SHA256
```

Compare with `SHA256SUMS.txt` from the same release. This detects a damaged or swapped
file, but not a compromised repository. For public repositories the release workflow also
records a GitHub build provenance attestation:

```
gh attestation verify FFmpegConverter-1.2.1-win-x64.zip --repo Artem2013-lab/FFmpeg_Right_Click_Converter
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
- A change of the Mica background takes effect after restarting the program.
- The GIF size estimate is extrapolated from a short sample and can differ noticeably
  from the real size.

## More

[CONTRIBUTING.md](CONTRIBUTING.md) (project layout, tests, releasing) ·
[FORMATS.md](FORMATS.md) ·
[SECURITY.md](SECURITY.md) · [CHANGELOG.md](CHANGELOG.md) · [MIT License](LICENSE) ·
[Third-party notices](THIRD-PARTY-NOTICES.md)
