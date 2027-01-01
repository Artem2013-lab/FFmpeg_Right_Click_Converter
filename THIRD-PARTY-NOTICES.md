# Third-party components

| Component | Included in releases? | License |
|---|---|---|
| .NET 10 runtime and WPF (Microsoft) | Yes, inside the self-contained exe | MIT and others, see `DOTNET-LICENSE.txt` and `DOTNET-THIRD-PARTY-NOTICES.txt` in the release archive |
| FFmpeg / ffprobe | **No.** Installed separately by the user | LGPL or GPL depending on the build (the gyan.dev builds are GPL v3). See https://ffmpeg.org/legal.html |

The project has no NuGet package dependencies. The application icon is original work
covered by the project license.

FFmpeg is started as a separate process. This project does not link to, modify or
redistribute it. If you ever bundle FFmpeg with a release, you take on the obligations
of its license (including providing corresponding source), and this file must be updated.
Codec patent rules differ between countries and are not covered by these licenses.

FFmpeg is a trademark of Fabrice Bellard. This project is not affiliated with or endorsed
by the FFmpeg project or Microsoft.

LibreOffice (MPL 2.0), 7-Zip (LGPL with the unRAR restriction) and Inkscape (GPL) are also
**not** included, linked or redistributed. The program only starts copies the user installed.
