# Formats: what is supported and what is not

## Supported through FFmpeg

Video, audio, raster images, GIF and SVG input (see the table in [README.md](README.md)).
The result depends on the FFmpeg build. SVG needs librsvg: the BtbN builds include it, the
gyan.dev builds 9.1 (essentials and full) do not. SVG files are only converted to PNG.
ImageMagick is not needed for any of this.

## Not supported: documents and archives

FFmpeg cannot convert them. `FileHandlers.cs` recognises these extensions and explains
this to the user. No LibreOffice or 7-Zip code is included.

### Documents (PDF, DOCX, XLSX, PPTX, ODT, ODS, TXT) with LibreOffice

- Possible: run a user-installed LibreOffice without a window (`soffice --headless
  --convert-to`). It would stay optional and would not be shipped with this program.
- License: mainly MPL 2.0 (new contributions also LGPLv3+). Starting a separately
  installed program does not change the license of this project.
- Realistic direction: office documents and text **to PDF**. Layout can differ from
  Microsoft Office, especially with missing fonts.
- Not realistic: PDF to an editable DOCX/XLSX with preserved layout.
- Risks: a document is untrusted input to a very large parser. LibreOffice publishes
  security advisories regularly, including macro execution and file creation through
  crafted documents. A safe integration needs a separate clean profile with macros and
  external links disabled, a time limit, output to a temporary folder, a minimum
  version check and real tests with hostile files.
- Decision: **postponed**. It is a feature of its own, not a small addition.

### Archives (ZIP, 7Z, TAR, RAR) with 7-Zip

- Possible: run a user-installed `7z.exe` to repack archives.
- License: GNU LGPL, parts BSD, and the unRAR restriction: RAR code may not be used to
  recreate the RAR compression algorithm. RAR could only be **extracted**, not created.
- Risks: path traversal and symbolic links during extraction (7-Zip had such
  vulnerabilities in 2025, fixed in 25.00 and 25.01), archive bombs that fill the disk,
  passwords, name collisions.
- ZIP and TAR could be done with the .NET libraries without any new dependency, but still
  need the same checks of every entry path, size and link.
- Decision: **postponed**. "Converting" an archive means extracting all of it, and doing
  that safely is more work than the feature is worth here.

## If this is added later

Add an `IFileHandler` for the file type with its own tool detection and conversion, keep
the tool optional, pass arguments only through `ProcessStartInfo.ArgumentList`, never
overwrite existing files and add tests with hostile input.
