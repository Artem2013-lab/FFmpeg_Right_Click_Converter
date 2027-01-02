# Formats, tools and limits

## Media — FFmpeg (required for media)

Video, audio, raster images and GIF, as listed in [README.md](README.md). The result depends on
your FFmpeg build. Install: `winget install Gyan.FFmpeg`, or see https://ffmpeg.org/download.html

## SVG and tracing — Inkscape

Install from https://inkscape.org/release/

- **SVG → PNG, JPG, WEBP, BMP, ICO, TIFF**: rendered by Inkscape when found, otherwise by
  FFmpeg with librsvg (BtbN builds have it, gyan.dev builds do not). FFmpeg is needed for
  everything except PNG with Inkscape. Width can be chosen in the program. JPG and BMP get a
  white background. ICO holds sizes 16–256.
- **SVG → PDF, EPS**: Inkscape only, no rasterisation. EPS has no partial transparency.
- Scripts and animation are not rendered; external files referenced by an SVG are not loaded.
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

## Markdown

HTML, TXT and Markdown conversions are done by the program itself. PDF, DOCX and ODT, and
reading DOCX, DOC, ODT, RTF or PDF, need LibreOffice.

| Input | Output |
|---|---|
| MD | HTML, TXT, PDF, DOCX, ODT |
| HTML | MD, TXT, PDF, DOCX, ODT |
| TXT | HTML |
| TXT, DOCX, DOC, ODT, RTF, PDF | MD |

Limits:

- A common subset of Markdown is supported (headings, emphasis, links, images, lists, task
  lists, quotes, code, tables). Footnotes, maths and front matter are not interpreted; raw HTML
  inside Markdown is shown as text.
- MD → PDF/DOCX/ODT include only pictures stored next to the file or below it (up to 10 MB).
- TXT → MD does not guess headings or tables.
- DOCX → MD drops pictures, fonts, colours and page layout.
- PDF → MD is approximate: headings are guessed from font size; tables and pictures are lost.
  Scans have no text and are not recognised.

## Archives — 7-Zip

Install from https://www.7-zip.org/download.html (**26.02 or newer**).

- **Repack**: ZIP, 7Z, RAR, TAR, GZ, BZ2, XZ, WIM, ISO, TGZ, TBZ2, TXZ into 7Z, ZIP, TAR,
  TAR.GZ or WIM. The archive is unpacked into a temporary folder, packed again and tested.

Originals are only read.

Limits:

- **RAR cannot be created.**
- A password-protected archive keeps the same password in the new one (7Z: contents and names;
  ZIP: AES-256, Latin characters only). TAR and WIM cannot hold a password.
- WIM is written without compression (7-Zip cannot compress it), so it is usually larger.
- Archives containing symbolic or hard links are refused (this includes many Linux software
  archives), as are unsafe or clashing names, including names differing only in case.
- `.tar.gz`, `.tar.bz2`, `.tar.xz` are unpacked in one action.
- Timestamps are kept where the formats allow; Unix permissions and NTFS streams are not.
- Multi-volume archives: open the first volume. This is not covered by automated tests.
