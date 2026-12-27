# Changelog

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