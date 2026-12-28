# Development

## Layout

```
src/Core/     no UI: find FFmpeg, probe files, presets and profiles, build arguments, convert
src/App/      WPF: ConversionQueue, ProgressWindow, MainWindow, context menu (Shell.cs)
tests/Checks/ console test runner that generates its own test media
tools/        packaging and test-FFmpeg download scripts
.github/      CI (pull requests and main) and Release (version tags)
docs/         signing notes
```

How it works: Explorer starts `FFmpegConverter.exe --op <id> "<file>"` once per file. The
first instance takes a mutex; later ones pass their arguments through a named pipe limited
to the current user. `ConversionQueue` probes each file with ffprobe, `ArgumentBuilder`
creates an argument list, and `Converter` runs FFmpeg into a temporary file, verifies the
result and renames it without overwriting.

Rules: pass process arguments only through `ProcessStartInfo.ArgumentList`; never write to
a source or existing file; delete only the program's own files by exact name; no network
code; no new dependencies without a clear reason.

## Test

With FFmpeg on `PATH`:

```
dotnet run --project tests/Checks -c Release
```

The checks cover the core library. Windows, the menu and dialogs need a manual pass:

1. Install the menu; check video, audio and image files under "Show more options".
2. Select several files and run one action: one progress window, "Файл i из N".
3. Success closes the window; a broken file leaves the error visible.
4. Cancel a long conversion: no partial file remains.
5. Try Cyrillic names, spaces, `%` and `&`.
6. Light and dark theme, 150% scaling.
7. Uninstall: menu and program folder are gone, your files remain.

## Releasing

Once: create a GitHub repository, then in the project folder

```
git init -b main
git add .
git commit -m "Version 1.1.0"
git remote add origin https://github.com/OWNER/REPO.git
git push -u origin main
```

Wait for the **CI** workflow to pass. For every release:

1. Add a section to `CHANGELOG.md`, update `<Version>` in `Directory.Build.props`, commit, push.
2. Tag and push:

```
git tag v1.1.0
git push origin v1.1.0
```

The **Release** workflow tests, builds, packages and publishes the Release. The tag must
have the form `vX.Y.Z`. If it fails before publishing, fix the problem and use the next
version number. If the publish step is refused, check that repository or organization
settings allow workflows to create releases.

Protect `main` and `v*` tags in repository settings so only you can create releases.
Actions are pinned to commit SHAs; review changes before updating them.

## Local packaging

In a Git repository with a commit: `pwsh tools/package.ps1 -Version 1.1.0`.
