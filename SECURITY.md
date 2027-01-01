# Security

Please report vulnerabilities privately through GitHub: **Security → Report a vulnerability**.

## Security Design & Limitations
- **Minimal privileges:** Runs without administrator rights and modifies per-user registry keys only.
- **Offline & local:** Contains no network code, and FFmpeg input is strictly limited to local files.
- **Dependencies:** FFmpeg is not bundled with this project. Because media files are parsed by your
local FFmpeg installation, please keep it updated and exercise
caution when opening files from untrusted sources.
- **Archives:** repacking only; the file list is checked before extraction (no `..`, absolute paths, drive or
  stream names, reserved names, links or clashing names); files are unpacked into a new temporary
  folder, repacked, verified and removed. 7-Zip 26.02 or newer is required. Nothing extracted
  is run.
- **Documents:** each conversion works on a copy with a fresh LibreOffice profile that disables
  macros and untrusted links and points web proxies to a closed port. This is hardening, not a
  sandbox: a malicious document can still exploit LibreOffice itself, so keep it updated.
- **SVG:** Inkscape runs on a copy in an empty folder. References by absolute path inside an SVG
  are not filtered.
- **Audits & Signing:** This project has not undergone an independent security audit,
and its releases are not code-signed.

> **Warning:** This project is AI-generated and was created using [Claude](https://claude.ai/).
Because AI-generated code may contain unexpected bugs or vulnerabilities,
please review and use it with caution.
