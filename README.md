# FFmpeg Right-Click Converter

Convert media, documents and archives from the Windows Explorer context menu. A small WPF
application that runs the tools you already have installed: FFmpeg, LibreOffice, 7-Zip and,
optionally, Inkscape.

> The interface is available in **Russian, Polish and English**. It follows the Windows
> language (English if Windows uses another one) and can be changed in Settings.

## Features

- Context menu entries for video, audio, image, document and archive files, in the language
  chosen in Settings.
- **Documents** (LibreOffice): to PDF, between Office and OpenDocument formats, and from PDF
  to DOCX, plain text or Markdown.
- **Markdown**: to HTML, TXT, PDF, DOCX, ODT and back from HTML, TXT, documents and PDF;
  HTML → PDF, DOCX, ODT and TXT → HTML.
- **Archives** (7-Zip): repack into 7Z, ZIP, TAR, TAR.GZ or WIM. The originals stay.
- **SVG** (Inkscape, or FFmpeg with librsvg): to PNG, JPG, WEBP, BMP, ICO, TIFF; to PDF and EPS
  (Inkscape). PNG/JPG to SVG by bitmap tracing (Inkscape 1.4+).
- **File information**: container, codecs, resolution, bitrates and tracks of a file, from the
  context menu.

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
  your own appearance presets (import/export as local files), background transparency
  (text and buttons stay opaque), short menu names (`.md → .html`), confirmation of data-losing actions, notification and click sounds, context menu actions and external tools.
  Nothing changes until you press **Apply settings**.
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
| SVG | SVG (Inkscape, or FFmpeg with librsvg) | PNG, JPG, WEBP, BMP, ICO, TIFF; PDF, EPS with Inkscape |
| Tracing | PNG, JPG (Inkscape 1.4+) | SVG (an approximation, not an exact copy) |
| Documents | DOCX, DOC, ODT, RTF, TXT, XLSX, XLS, ODS, PPTX, PPT, ODP, PDF | see FORMATS.md |
| Markdown | MD, HTML, TXT, DOCX, DOC, ODT, RTF, PDF | MD, HTML, TXT, PDF, DOCX, ODT (see FORMATS.md) |
| Archives | ZIP, 7Z, RAR, TAR, GZ, BZ2, XZ, WIM, ISO | new 7Z, ZIP, TAR, TAR.GZ or WIM |

The full matrix and its limits are in [FORMATS.md](FORMATS.md).

## Requirements

- Windows 11 x64.
- **FFmpeg and ffprobe, installed separately.** Recommended:

  ```
  winget install Gyan.FFmpeg
  ```

  Or choose a build linked from the official page: https://ffmpeg.org/download.html

Optional tools, needed only for their own file types. The program never downloads or
installs them:

| Tool | For | Notes |
|---|---|---|
| [LibreOffice](https://www.libreoffice.org/download/download-libreoffice/) | documents | keep it updated; 26.8 or newer recommended |
| [7-Zip](https://www.7-zip.org/download.html) | archives | **26.02 or newer is required** |
| [Inkscape](https://inkscape.org/release/) | SVG and tracing | tracing needs 1.4 or newer |

**Settings → Tools** shows what was found, its version and path, lets you choose a path by
hand and check again.

The release archive includes the .NET runtime, so .NET does not need to be installed.

## Install

1. Download `FFmpegConverter-<version>-win-x64.zip` from the Releases page of this repository.
2. [Verify it](#verifying-a-download).
3. Extract it and run `FFmpegConverter.exe`.
4. Open **Settings** (gear button) and choose **Install or update**.
   After installing a new external tool, press **Install or update** or **Apply settings**
   so that the Explorer menu picks it up.

To update from an earlier version, do the same with the new `FFmpegConverter.exe`.

On Windows 11 the entry is in the classic menu: right-click a file, then
**Show more options** (or Shift + right-click), then **FFmpeg Converter**.

Releases are **not code-signed**, so Windows SmartScreen may warn about an unknown
publisher, and Smart App Control may block the file entirely. See [SIGNING.md](SIGNING.md).

## Usage

- **From Explorer:** pick an action. You are asked before a lossy re-encode (can be
  turned off) and, unless you turn that off in Settings, before data would be lost (subtitles, transparency and so on).
  Menu items that need settings open the full window.
- **Directly:** start the program, drop files in, adjust settings, press **Convert**.
- **GIF:** use **Create GIF** for the whole video, or **GIF: choose fragment** for a window
  with sliders, time fields (`HH:MM:SS`), frames of both ends and a preview.
- Results are saved next to the source as `name_converted.ext` unless you choose otherwise.

The program looks for FFmpeg in: the folder you chose, `PATH`, WinGet links, then
`ffmpeg\bin` next to the program. It deliberately ignores an `ffmpeg.exe` lying loose
next to the program.

## Uninstall

**Settings → Uninstall**, or Windows Settings → Apps → Installed apps. This removes the
program, the menu entries and the Start menu shortcut. You are asked whether to delete the
program settings too (the default is to keep them). Your files and the external tools are
not touched.

## What it changes on your computer

No administrator rights are needed.

| Location | Contents |
|---|---|
| `%LOCALAPPDATA%\Programs\FFmpegConverter` | program files |
| `%APPDATA%\FFmpegConverter\settings.json` | your settings and appearance presets |
| `%APPDATA%\Microsoft\Windows\Start Menu\Programs\FFmpeg Right-Click Converter.lnk` | Start menu shortcut |
| `HKCU\Software\Classes\FFmpegConverter.Menu.*` | menu entries |
| `HKCU\Software\Classes\SystemFileAssociations\<ext>\shell\FFmpegConverter` | menu per file type |
| `%LOCALAPPDATA%\FFmpegConverter\logs` | local diagnostic log (1 MB, one older copy); contains file paths, never passwords |
| `%TEMP%\ffc-*` or the folder chosen in Settings | temporary work folders, removed after each job |
| `HKCU\Software\Microsoft\Windows\CurrentVersion\Uninstall\FFmpegConverter` | entry in Installed apps |

A single-file build also unpacks native libraries to `%TEMP%\.net` when it runs; this is
standard .NET behaviour.

## Verifying a download

```powershell
Get-FileHash .\FFmpegConverter-2.1.0-win-x64.zip -Algorithm SHA256
```

Compare with `SHA256SUMS.txt` from the same release. This detects a damaged or swapped
file, but not a compromised repository. For public repositories the release workflow also
records a GitHub build provenance attestation:

```
gh attestation verify FFmpegConverter-2.1.0-win-x64.zip --repo Artem2013-lab/FFmpeg_Right_Click_Converter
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
- Archive passwords are passed to 7-Zip on its command line, so other programs running
  under your account could read them while 7-Zip works. They are never saved.
- Repacking needs free space for the unpacked content in the temporary folder.
- PDF to DOCX keeps the page layout as text frames; scans without a text layer give no text.
- If the program is force-closed during a conversion, FFmpeg is stopped, but a
  `~ffc-….partial.*` file can remain in the output folder. It is safe to delete.
- Hardware encoders are offered only if a short test succeeds.
- Windows draw their own title bar so that the background can be transparent.
- The GIF size estimate is extrapolated from a short sample and can differ noticeably
  from the real size.

## More

[CONTRIBUTING.md](CONTRIBUTING.md) (project layout, tests, releasing) ·
[FORMATS.md](FORMATS.md) ·
[SECURITY.md](SECURITY.md) · [CHANGELOG.md](CHANGELOG.md) · [MIT License](LICENSE) ·
[Third-party notices](THIRD-PARTY-NOTICES.md)
