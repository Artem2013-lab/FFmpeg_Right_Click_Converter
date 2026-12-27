# Security

Please report vulnerabilities privately through GitHub: **Security → Report a vulnerability**.

## Security Design & Limitations
- **Minimal privileges:** Runs without administrator rights and modifies per-user registry keys only.
- **Offline & local:** Contains no network code, and FFmpeg input is strictly limited to local files.
- **Dependencies:** FFmpeg is not bundled with this project. Because media files are parsed by your
local FFmpeg installation, please keep it updated and exercise
caution when opening files from untrusted sources.
- **Audits & Signing:** This project has not undergone an independent security audit,
and its releases are not code-signed.

> **Warning:** This project is AI-generated and was created using [Claude](https://claude.ai/).
Because AI-generated code may contain unexpected bugs or vulnerabilities,
please review and use it with caution.
