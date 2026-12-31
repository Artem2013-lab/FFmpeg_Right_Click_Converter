# Changelog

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