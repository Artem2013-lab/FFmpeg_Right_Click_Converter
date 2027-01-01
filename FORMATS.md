# Formats, tools and limits

## Media — FFmpeg (required for media)

Video, audio, raster images and GIF, as listed in [README.md](README.md). The result depends on
your FFmpeg build. Install: `winget install Gyan.FFmpeg`, or see https://ffmpeg.org/download.html

## Images — Inkscape

Install from https://inkscape.org/release/

- **SVG → PNG**: Inkscape when found (width can be chosen in the program), otherwise FFmpeg
  if it includes librsvg (BtbN builds do, gyan.dev builds do not).
- **PNG/JPG → SVG**: bitmap tracing with Inkscape **1.4 or newer**. Options: number of colours,
  speckle removal, smoothing, background removal. The result is an approximation built from
  outlines; it suits logos and drawings, not photographs.

## Documents — LibreOffice

Install from https://www.libreoffice.org/download/download-libreoffice/

| Input | Output |
|---|---|
| DOCX, DOC, ODT, RTF, TXT | PDF, DOCX, ODT, RTF, TXT (except the input's own format) |
| PDF | DOCX (layout kept as text frames), TXT (text layer only) |
| XLSX, XLS, ODS | PDF, XLSX, ODS (except the input's own format) |
| PPTX, PPT, ODP | PDF, PPTX, ODP (except the input's own format) |

Limits:

- **From PDF, formatting is lost or changed.** DOCX consists of positioned text frames; TXT is
  read line by line by position, so columns and tables are flattened. No text recognition (OCR).
- Old formats (DOC, XLS, PPT) are read but not written.
- Layout can differ from Microsoft Office, especially with missing fonts.
- Converting a spreadsheet to PDF follows its print settings, so wide sheets span several pages.
- Password-protected documents are not supported.
- TXT may be UTF-8, UTF-16 with a byte order mark, Windows-1251 or the system ANSI code page.
  The encoding is guessed; files up to 20 MB.

## Archives — 7-Zip

Install from https://www.7-zip.org/download.html (**26.02 or newer**).

The only operation is **repacking**: ZIP, 7Z, RAR, TAR, GZ, BZ2, XZ, WIM, ISO, TGZ, TBZ2, TXZ
into 7Z, ZIP or TAR. The archive is unpacked into a temporary folder, packed again, tested, and
the temporary files are removed. The original is only read.

Limits:

- **RAR cannot be created.**
- A password-protected archive keeps the same password in the new one (7Z: contents and names;
  ZIP: AES-256, Latin characters only). TAR cannot hold a password.
- Archives containing symbolic or hard links are refused (this includes many Linux software
  archives), as are unsafe or clashing names, including names differing only in case.
- `.tar.gz`, `.tar.bz2`, `.tar.xz` are unpacked in one action.
- Timestamps are kept where the formats allow; Unix permissions and NTFS streams are not.
- Multi-volume archives: open the first volume. This is not covered by automated tests.
