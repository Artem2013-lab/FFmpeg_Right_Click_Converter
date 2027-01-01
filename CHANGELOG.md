# Changelog

## 2.0.0

### Added
- Documents through LibreOffice, including PDF → DOCX/TXT.
- Archive repacking through 7-Zip (into 7Z, ZIP or TAR) with a configurable temporary folder.
- SVG → PNG and PNG/JPG → SVG tracing through Inkscape.
- “File information” in the context menu: container, codecs and tracks.
- GIF fragment window with sliders, time fields, frames and preview.
- Local diagnostic log; one place to detect external tools.
- **Apply settings** button and a Yes / No / Cancel prompt for unapplied changes.
- Window transparency (0–90%, default 30%).
- Russian as a regular translation file (`Lang/ru.json`); localization completeness checks.

### Changed
- External tools run at below-normal priority; hardware encoders are tested one at a time.
- Long file operations no longer run on the interface thread.
- Times are shown as HH:MM:SS.
- The automatic language follows the Windows display language, not the installation language.

### Fixed
- TXT files in Windows-1251/1250 are no longer garbled.

## 1.2.1

### Fixed
- The 1.2.0 source tree was missing the new files in `src/App`, so it could not be built:
  the `app/` rule in `.gitignore` also matched `src/App` on Windows. The release workflow
  for v1.2.0 failed, so it produced no packages.

## 1.2.0

### Added
- GIF from video with start, end, frame rate, width, quality, size estimate, preview and
  warnings for long or large results.
- SVG to PNG (needs an FFmpeg build with librsvg).
- Menu actions: convert to MOV, create GIF, GIF fragment, OGG, image to GIF.
- Settings window: language, theme, accent colour, appearance presets, Mica, sounds,
  context menu actions, FFmpeg folder, install and uninstall.
- Russian, Polish and English interface.
- Start menu shortcut.
- File handler interface for adding other file types later (FORMATS.md).

### Changed
- The "Program" menu was replaced by the Settings button.
- Notes about the selected conversion are shown directly under the format settings.

## 1.1.0

### Added
- Small progress window for context menu actions, with stage, log and Cancel.
- Compatibility profiles.
- Tooltips, grouped settings, empty-state hint, application icon.
- Codecs missing from the FFmpeg build are labelled.
- English documentation, license, CI and release workflows.

### Fixed
- Image names containing `%` could make FFmpeg read a different file.
- An `ffmpeg.exe` next to the program (for example in Downloads) was picked first.
- Uninstall cleanup called `ping` without a full path from the Temp folder.
- FFmpeg kept running if the program crashed or was killed.
- A relative output folder resolved to an unexpected place.
- Very long file names failed to convert.
- A failure while deleting a temporary file could hide the original error.
- WebP custom quality was limited to 63 instead of 100.
- Settings are written atomically; copying and deleting program files uses exact names.

## 1.0.0
- First version(isn't available in Git).